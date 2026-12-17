using System.Security.Cryptography;
using System.Text;
using FluentValidation;
using IIPL.Application.Abstractions;
using IIPL.Application.Authorization;
using IIPL.Application.Common;
using IIPL.Application.Field;
using IIPL.Domain.Attendance;
using IIPL.Domain.Common;
using IIPL.Domain.Organization;
using IIPL.Domain.Privacy;
using IIPL.Domain.Scheduling;
using IIPL.Shared.Results;
using IIPL.Shared.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace IIPL.Application.Attendance;

public interface IAttendanceService
{
    Task<Result<AttendanceActionResult>> CheckInAsync(CheckInRequest request, CancellationToken cancellationToken = default);
    Task<Result<AttendanceActionResult>> CheckOutAsync(CheckOutRequest request, CancellationToken cancellationToken = default);
    Task<Result<TodayAttendanceDto>> GetTodayAsync(CancellationToken cancellationToken = default);
    Task<Result<IReadOnlyList<AttendanceDayDto>>> GetMyHistoryAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken = default);
    Task<Result<MonthSummaryDto>> GetMyMonthAsync(int year, int month, CancellationToken cancellationToken = default);
    Task<Result<EmployeeAttendanceDto>> GetEmployeeAttendanceAsync(int employeeId, DateOnly from, DateOnly to, CancellationToken cancellationToken = default);
    Task<Result> AcknowledgeLocationNoticeAsync(CancellationToken cancellationToken = default);
}

/// <summary>Office attendance use cases (SRS 3.6 – 3.7).</summary>
public sealed class AttendanceService(
    IApplicationDbContext db,
    ICurrentUser currentUser,
    TimeProvider clock,
    IValidator<CheckInRequest> checkInValidator,
    IValidator<CheckOutRequest> checkOutValidator,
    IRealtimePublisher realtime,
    IAuditService audit,
    IPermissionService permissions,
    IDataScopeService dataScope,
    ILogger<AttendanceService> logger) : IAttendanceService
{
    private const int MaxHistoryDays = 370;

    public async Task<Result<AttendanceActionResult>> CheckInAsync(CheckInRequest request, CancellationToken cancellationToken = default)
    {
        if (await checkInValidator.ValidateToErrorAsync(request, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        if (currentUser.EmployeeId is not { } employeeId)
        {
            return CommonErrors.NoEmployeeProfile;
        }

        if (await FindReplayAsync(employeeId, request.IdempotencyKey, AttendanceEventType.CheckIn, cancellationToken) is { } replay)
        {
            return replay;
        }

        var context = await LoadEmployeeContextAsync(employeeId, cancellationToken);
        if (context.IsFailure)
        {
            return context.Error;
        }

        var (employee, shift, policy) = context.Value;
        if (!employee.CanMarkAttendance)
        {
            return AttendanceErrors.EmployeeInactive;
        }

        if (!await HasCurrentConsentAsync(employeeId, cancellationToken))
        {
            return AttendanceErrors.ConsentRequired;
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var date = IndiaTime.DateOf(now);
        var isWeeklyOff = shift.IsWeeklyOff(date);
        if (isWeeklyOff && !policy.AllowCheckInOnOffDays)
        {
            return AttendanceErrors.OffDayNotAllowed;
        }

        await ResetMissedPunchOutAsync(employeeId, date, cancellationToken);
        var openRecord = await AttendanceRecorder.FindOpenSessionAsync(db, employeeId, cancellationToken);
        if (openRecord is not null)
        {
            return AttendanceErrors.AlreadyCheckedIn;
        }

        var position = ToPoint(request.Latitude, request.Longitude);
        GeofenceAssessment assessment;
        int? officeId = null;

        switch (request.Method)
        {
            case AttendanceMethod.OfficeGps:
                if (!policy.AllowOfficeGps)
                {
                    return AttendanceErrors.MethodNotAllowed;
                }

                if (employee.OfficeLocation is not { IsActive: true } office)
                {
                    return AttendanceErrors.NoOfficeAssigned;
                }

                officeId = office.Id;
                assessment = GeofenceEvaluator.Evaluate(position, request.AccuracyMeters, office.Centre, office.RadiusMeters, office.MaxAccuracyMeters);

                if (assessment.Status == GeofenceStatus.Unknown)
                {
                    await audit.WriteAsync("Attendance.CheckInRejected", nameof(Employee), employeeId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        newValues: new { Reason = "NoLocation" }, cancellationToken: cancellationToken);
                    return AttendanceErrors.LocationRequired;
                }

                if (assessment.Status == GeofenceStatus.Outside && policy.OutsideGeofenceAction == OutsideGeofenceAction.Reject)
                {
                    await audit.WriteAsync("Attendance.CheckInRejected", nameof(Employee), employeeId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        newValues: new { Reason = "OutsideGeofence", assessment.DistanceMeters, office.RadiusMeters, request.AccuracyMeters },
                        cancellationToken: cancellationToken);
                    return AttendanceErrors.OutsideGeofence(assessment.DistanceMeters ?? 0, office.RadiusMeters);
                }

                break;

            case AttendanceMethod.Remote:
                if (!policy.AllowRemote)
                {
                    return AttendanceErrors.MethodNotAllowed;
                }

                assessment = position is null
                    ? new GeofenceAssessment(GeofenceStatus.NotApplicable, null, VerificationStatus.Unverified, RiskFlags.NoLocation)
                    : GeofenceAssessment.NotApplicable;
                break;

            case AttendanceMethod.Field:
                return AttendanceErrors.UseFieldWorkflow;

            default:
                return AttendanceErrors.MethodNotAllowed;
        }

        var deviceHash = HashDeviceRef(request.DeviceRef);
        var flags = await EvaluateExtraRiskAsync(employeeId, now, request.ClientTimeUtc, position, deviceHash, cancellationToken);
        var evt = AttendanceEvent.Create(employeeId, date, AttendanceEventType.CheckIn, request.Method, now, request.ClientTimeUtc, position,
            request.AccuracyMeters, assessment.WithFlags(flags), officeId, Device(deviceHash), NormalizeKey(request.IdempotencyKey), currentUser.UserName);

        db.AttendanceEvents.Add(evt);
        var record = await RecalculateAsync(employeeId, date, ShiftRule.From(shift), isWeeklyOff, evt, cancellationToken);

        var saved = await SaveAsync(employeeId, request.IdempotencyKey, AttendanceEventType.CheckIn, cancellationToken);
        if (saved is not null)
        {
            return saved;
        }

        logger.LogInformation("Employee {EmployeeId} checked in at {OccurredAtUtc} ({GeofenceStatus}, {Distance} m, flags {Flags})",
            employeeId, now, evt.GeofenceStatus, evt.DistanceMeters, evt.RiskFlags);
        await PublishAsync(employee, "CheckIn", record.Status, now, cancellationToken);

        var message = evt.VerificationStatus switch
        {
            VerificationStatus.Verified => "Checked in at the office.",
            VerificationStatus.LowAccuracy => "Checked in. Your GPS accuracy was low, so this check-in is marked for review.",
            _ => "Checked in. This check-in could not be verified and is marked for review.",
        };
        return ToResult(evt, record.Status, message, replayed: false);
    }

    public async Task<Result<AttendanceActionResult>> CheckOutAsync(CheckOutRequest request, CancellationToken cancellationToken = default)
    {
        if (await checkOutValidator.ValidateToErrorAsync(request, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        if (currentUser.EmployeeId is not { } employeeId)
        {
            return CommonErrors.NoEmployeeProfile;
        }

        if (await FindReplayAsync(employeeId, request.IdempotencyKey, AttendanceEventType.CheckOut, cancellationToken) is { } replay)
        {
            return replay;
        }

        var context = await LoadEmployeeContextAsync(employeeId, cancellationToken);
        if (context.IsFailure)
        {
            return context.Error;
        }

        var (employee, shift, policy) = context.Value;
        var now = clock.GetUtcNow().UtcDateTime;
        await ResetMissedPunchOutAsync(employeeId, IndiaTime.DateOf(now), cancellationToken);
        var record = await AttendanceRecorder.FindOpenSessionAsync(db, employeeId, cancellationToken);
        if (record is null)
        {
            return AttendanceErrors.NotCheckedIn;
        }

        if ((now - record.OpenSessionStartUtc!.Value).TotalMinutes < policy.MinMinutesBetweenCheckInAndOut)
        {
            return AttendanceErrors.TooSoon(policy.MinMinutesBetweenCheckInAndOut);
        }

        var lastCheckIn = await db.AttendanceEvents
            .Where(e => e.EmployeeId == employeeId && e.AttendanceDate == record.AttendanceDate && e.EventType == AttendanceEventType.CheckIn)
            .OrderByDescending(e => e.OccurredAtUtc)
            .FirstAsync(cancellationToken);

        var position = ToPoint(request.Latitude, request.Longitude);

        // While the field visit that opened this session is still in progress, punching out follows the field visit
        // rule: only within 150 m of the visit location.
        if (lastCheckIn is { Method: AttendanceMethod.Field, FieldVisitId: { } visitId })
        {
            var openVisitAssignment = await db.FieldVisits.AsNoTracking()
                .Where(v => v.Id == visitId && v.CheckOutUtc == null)
                .Join(db.FieldAssignments.AsNoTracking(), v => v.FieldAssignmentId, a => a.Id, (_, a) => a)
                .FirstOrDefaultAsync(cancellationToken);
            if (openVisitAssignment is not null && FieldPunchRule.Check(openVisitAssignment, position) is { } fieldError)
            {
                await audit.WriteAsync("Attendance.CheckOutRejected", nameof(Employee), employeeId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    newValues: new { Reason = position is null ? "NoLocation" : "OutsideVisitLocation", FieldAssignmentId = openVisitAssignment.Id,
                        DistanceMeters = position is { } p ? openVisitAssignment.DistanceFromDestination(p) : null, request.AccuracyMeters },
                    cancellationToken: cancellationToken);
                return fieldError;
            }
        }

        GeofenceAssessment assessment;
        int? officeId = null;
        if (lastCheckIn.Method == AttendanceMethod.OfficeGps && employee.OfficeLocation is { } office)
        {
            officeId = office.Id;
            // Check-out outside the office is allowed and simply recorded (FR-111).
            assessment = GeofenceEvaluator.Evaluate(position, request.AccuracyMeters, office.Centre, office.RadiusMeters, office.MaxAccuracyMeters);
        }
        else
        {
            assessment = position is null
                ? new GeofenceAssessment(GeofenceStatus.Unknown, null, VerificationStatus.Unverified, RiskFlags.NoLocation)
                : GeofenceAssessment.NotApplicable;
        }

        var deviceHash = HashDeviceRef(request.DeviceRef);
        var flags = await EvaluateExtraRiskAsync(employeeId, now, request.ClientTimeUtc, position, deviceHash, cancellationToken);
        var evt = AttendanceEvent.Create(employeeId, record.AttendanceDate, AttendanceEventType.CheckOut, lastCheckIn.Method, now, request.ClientTimeUtc,
            position, request.AccuracyMeters, assessment.WithFlags(flags), officeId, Device(deviceHash), NormalizeKey(request.IdempotencyKey), currentUser.UserName);

        db.AttendanceEvents.Add(evt);
        record = await RecalculateAsync(employeeId, record.AttendanceDate, ShiftRule.From(shift), shift.IsWeeklyOff(record.AttendanceDate), evt, cancellationToken);

        var saved = await SaveAsync(employeeId, request.IdempotencyKey, AttendanceEventType.CheckOut, cancellationToken);
        if (saved is not null)
        {
            return saved;
        }

        logger.LogInformation("Employee {EmployeeId} checked out at {OccurredAtUtc}", employeeId, now);
        await PublishAsync(employee, "CheckOut", record.Status, now, cancellationToken);
        return ToResult(evt, record.Status, $"Checked out. Worked {record.WorkedMinutes / 60}h {record.WorkedMinutes % 60}m today.", replayed: false);
    }

    public async Task<Result<TodayAttendanceDto>> GetTodayAsync(CancellationToken cancellationToken = default)
    {
        if (currentUser.EmployeeId is not { } employeeId)
        {
            return CommonErrors.NoEmployeeProfile;
        }

        var context = await LoadEmployeeContextAsync(employeeId, cancellationToken);
        if (context.IsFailure)
        {
            return context.Error;
        }

        var (employee, shift, _) = context.Value;
        var now = clock.GetUtcNow().UtcDateTime;
        var today = IndiaTime.DateOf(now);

        // A session left open from an earlier day is closed at midnight (IST), so today starts clean.
        await ResetMissedPunchOutAsync(employeeId, today, cancellationToken);
        var record = await db.AttendanceRecords.AsNoTracking()
            .Where(r => r.EmployeeId == employeeId && (r.AttendanceDate == today || (r.OpenSessionStartUtc != null && !r.IsClosed)))
            .OrderByDescending(r => r.OpenSessionStartUtc != null)
            .ThenByDescending(r => r.AttendanceDate)
            .FirstOrDefaultAsync(cancellationToken);

        var date = record?.AttendanceDate ?? today;
        var events = await db.AttendanceEvents.AsNoTracking()
            .Where(e => e.EmployeeId == employeeId && e.AttendanceDate == date)
            .OrderBy(e => e.OccurredAtUtc)
            .ToListAsync(cancellationToken);

        var office = employee.OfficeLocation is { IsActive: true } o
            ? new OfficeInfoDto(o.Id, o.Name, o.Latitude, o.Longitude, o.RadiusMeters, o.MaxAccuracyMeters)
            : null;

        return new TodayAttendanceDto(
            date,
            record?.Status,
            record?.IsCheckedIn ?? false,
            record?.FirstCheckInUtc,
            record?.LastCheckOutUtc,
            record?.OpenSessionStartUtc,
            record?.WorkedMinutes ?? 0,
            record?.LateMinutes ?? 0,
            shift.Name,
            shift.StartTime,
            shift.EndTime,
            shift.IsWeeklyOff(today),
            office,
            !await HasCurrentConsentAsync(employeeId, cancellationToken),
            LocationConsent.CurrentNoticeVersion,
            events.Select(e => ToDto(e, includeLocation: true)).ToList(),
            TotalInOutMinutes(events));
    }

    public async Task<Result<IReadOnlyList<AttendanceDayDto>>> GetMyHistoryAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
    {
        if (currentUser.EmployeeId is not { } employeeId)
        {
            return CommonErrors.NoEmployeeProfile;
        }

        if (RangeError(from, to) is { } rangeError)
        {
            return rangeError;
        }

        return Result.Success(await LoadDaysAsync(employeeId, from, to, cancellationToken));
    }

    public async Task<Result<MonthSummaryDto>> GetMyMonthAsync(int year, int month, CancellationToken cancellationToken = default)
    {
        if (currentUser.EmployeeId is not { } employeeId)
        {
            return CommonErrors.NoEmployeeProfile;
        }

        if (year is < 2000 or > 2100 || month is < 1 or > 12)
        {
            return Error.Validation("Attendance.InvalidMonth", "Invalid year or month.");
        }

        var context = await LoadEmployeeContextAsync(employeeId, cancellationToken);
        if (context.IsFailure)
        {
            return context.Error;
        }

        var shift = context.Value.Shift;
        var first = new DateOnly(year, month, 1);
        var last = first.AddMonths(1).AddDays(-1);
        var today = IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime);
        var records = (await LoadDaysAsync(employeeId, first, last, cancellationToken)).ToDictionary(d => d.Date);

        var days = new List<CalendarDayDto>();
        for (var d = first; d <= last; d = d.AddDays(1))
        {
            var isOff = shift.IsWeeklyOff(d);
            records.TryGetValue(d, out var rec);
            days.Add(new CalendarDayDto(d, rec?.Status ?? (d < today && isOff ? AttendanceStatus.WeeklyOff : null), rec?.WorkedMinutes ?? 0, isOff, d > today));
        }

        int Count(AttendanceStatus s) => days.Count(x => x.Status == s);
        return new MonthSummaryDto(year, month, Count(AttendanceStatus.Present), Count(AttendanceStatus.Late), Count(AttendanceStatus.HalfDay),
            Count(AttendanceStatus.Absent), Count(AttendanceStatus.FieldDuty), Count(AttendanceStatus.Incomplete), Count(AttendanceStatus.WeeklyOff),
            days.Sum(x => x.WorkedMinutes), days);
    }

    public async Task<Result<EmployeeAttendanceDto>> GetEmployeeAttendanceAsync(int employeeId, DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not { } userId)
        {
            return CommonErrors.NotAuthenticated;
        }

        if (RangeError(from, to) is { } rangeError)
        {
            return rangeError;
        }

        var isSelf = currentUser.EmployeeId == employeeId;
        if (!isSelf && !await dataScope.CanAccessEmployeeAsync(employeeId, cancellationToken))
        {
            logger.LogWarning("User {UserId} denied access to attendance of employee {EmployeeId}", userId, employeeId);
            await audit.WriteAsync("Attendance.AccessDenied", nameof(Employee), employeeId.ToString(System.Globalization.CultureInfo.InvariantCulture), cancellationToken: cancellationToken);
            return CommonErrors.OutOfScope;
        }

        var employee = await db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == employeeId, cancellationToken);
        if (employee is null)
        {
            return CommonErrors.NotFound(nameof(Employee), employeeId);
        }

        var showLocations = isSelf || await permissions.HasPermissionAsync(userId, Permissions.Attendance.ViewOthersLocation, cancellationToken);
        var days = await LoadDaysAsync(employeeId, from, to, cancellationToken);
        var events = await db.AttendanceEvents.AsNoTracking()
            .Where(e => e.EmployeeId == employeeId && e.AttendanceDate >= from && e.AttendanceDate <= to)
            .OrderByDescending(e => e.OccurredAtUtc)
            .Take(500)
            .ToListAsync(cancellationToken);

        if (showLocations && !isSelf && events.Any(e => e.Latitude.HasValue))
        {
            // Every view of another employee's location history is audited (PRV-006).
            await audit.WriteAsync("Location.Viewed", nameof(Employee), employeeId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                newValues: new { From = from, To = to, Events = events.Count }, cancellationToken: cancellationToken);
        }

        return new EmployeeAttendanceDto(employee.Id, employee.FullName, employee.EmployeeCode, showLocations, days,
            events.Select(e => ToDto(e, showLocations)).ToList());
    }

    public async Task<Result> AcknowledgeLocationNoticeAsync(CancellationToken cancellationToken = default)
    {
        if (currentUser.EmployeeId is not { } employeeId)
        {
            return CommonErrors.NoEmployeeProfile;
        }

        if (!await HasCurrentConsentAsync(employeeId, cancellationToken))
        {
            db.LocationConsents.Add(new LocationConsent(employeeId, LocationConsent.CurrentNoticeVersion, clock.GetUtcNow().UtcDateTime, currentUser.IpAddress));
            audit.Add("Privacy.LocationNoticeAcknowledged", nameof(Employee), employeeId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                newValues: new { LocationConsent.CurrentNoticeVersion });
            await db.SaveChangesAsync(cancellationToken);
        }

        return Result.Success();
    }

    // ---------------------------------------------------------------- helpers

    private sealed record EmployeeContext(Employee Employee, Shift Shift, AttendancePolicy Policy);

    private async Task<Result<EmployeeContext>> LoadEmployeeContextAsync(int employeeId, CancellationToken cancellationToken)
    {
        var employee = await db.Employees.Include(e => e.OfficeLocation).FirstOrDefaultAsync(e => e.Id == employeeId, cancellationToken);
        if (employee is null)
        {
            return CommonErrors.NoEmployeeProfile;
        }

        var shift = await db.Shifts.AsNoTracking().FirstOrDefaultAsync(s => s.Id == employee.ShiftId, cancellationToken);
        var policy = await db.AttendancePolicies.AsNoTracking().FirstOrDefaultAsync(p => p.Id == employee.AttendancePolicyId, cancellationToken);
        if (shift is null || policy is null)
        {
            return Error.Validation("Attendance.ConfigurationMissing", "Your shift or attendance policy is not configured. Contact HR.");
        }

        return new EmployeeContext(employee, shift, policy);
    }

    /// <summary>Closes a session left open from an earlier day (midnight reset) and saves it.</summary>
    private async Task ResetMissedPunchOutAsync(int employeeId, DateOnly today, CancellationToken cancellationToken)
    {
        if (await AttendanceRecorder.CloseStaleSessionAsync(db, employeeId, today, cancellationToken))
        {
            await db.SaveChangesAsync(cancellationToken);
            logger.LogInformation("Closed a session left open from an earlier day for employee {EmployeeId} (midnight reset)", employeeId);
        }
    }

    /// <summary>Sum of every completed punch-in to punch-out pair of the day, in whole minutes (no break rule applied).</summary>
    internal static int TotalInOutMinutes(IEnumerable<AttendanceEvent> events)
    {
        var total = TimeSpan.Zero;
        DateTime? openStart = null;
        foreach (var e in events.OrderBy(x => x.OccurredAtUtc))
        {
            if (e.EventType == AttendanceEventType.CheckIn)
            {
                openStart ??= e.OccurredAtUtc;
            }
            else if (e.EventType == AttendanceEventType.CheckOut && openStart is { } start)
            {
                total += e.OccurredAtUtc - start;
                openStart = null;
            }
        }

        return (int)Math.Floor(total.TotalMinutes);
    }

    private Task<bool> HasCurrentConsentAsync(int employeeId, CancellationToken cancellationToken) =>
        db.LocationConsents.AnyAsync(c => c.EmployeeId == employeeId && c.NoticeVersion == LocationConsent.CurrentNoticeVersion, cancellationToken);

    private Task<AttendanceRecord> RecalculateAsync(int employeeId, DateOnly date, ShiftRule rule, bool isWeeklyOff, AttendanceEvent newEvent, CancellationToken cancellationToken) =>
        AttendanceRecorder.RecalculateAsync(db, employeeId, date, rule, isWeeklyOff, newEvent, cancellationToken);

    private async Task<RiskFlags> EvaluateExtraRiskAsync(int employeeId, DateTime now, DateTime? clientTime, GeoPoint? position, string? deviceHash, CancellationToken cancellationToken)
    {
        var previous = await db.AttendanceEvents.AsNoTracking()
            .Where(e => e.EmployeeId == employeeId)
            .OrderByDescending(e => e.OccurredAtUtc)
            .Select(e => new { e.OccurredAtUtc, e.Latitude, e.Longitude, e.DeviceRefHash })
            .FirstOrDefaultAsync(cancellationToken);

        return RiskEvaluator.Evaluate(new RiskContext(
            now,
            clientTime,
            position,
            deviceHash,
            previous?.OccurredAtUtc,
            previous?.Latitude is { } lat && previous.Longitude is { } lng ? new GeoPoint(lat, lng) : null,
            previous?.DeviceRefHash));
    }

    /// <summary>Saves; on a duplicate idempotency key (concurrent retry) returns the original result instead.</summary>
    private async Task<Result<AttendanceActionResult>?> SaveAsync(int employeeId, string? idempotencyKey, AttendanceEventType type, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateConcurrencyException)
        {
            return CommonErrors.ConcurrencyConflict;
        }
        catch (DbUpdateException ex) when (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            logger.LogInformation(ex, "Duplicate attendance submission for employee {EmployeeId}", employeeId);
            if (db is DbContext ctx)
            {
                ctx.ChangeTracker.Clear();
            }

            return await FindReplayAsync(employeeId, idempotencyKey, type, cancellationToken)
                ?? (type == AttendanceEventType.CheckIn ? AttendanceErrors.AlreadyCheckedIn : AttendanceErrors.NotCheckedIn);
        }
    }

    private async Task<Result<AttendanceActionResult>?> FindReplayAsync(int employeeId, string? idempotencyKey, AttendanceEventType type, CancellationToken cancellationToken)
    {
        var key = NormalizeKey(idempotencyKey);
        if (key is null)
        {
            return null;
        }

        var existing = await db.AttendanceEvents.AsNoTracking()
            .FirstOrDefaultAsync(e => e.EmployeeId == employeeId && e.IdempotencyKey == key, cancellationToken);
        if (existing is null)
        {
            return null;
        }

        if (existing.EventType != type)
        {
            return Error.Conflict("Attendance.IdempotencyKeyReused", "This request key was already used for a different action.");
        }

        var status = await db.AttendanceRecords.AsNoTracking()
            .Where(r => r.EmployeeId == employeeId && r.AttendanceDate == existing.AttendanceDate)
            .Select(r => r.Status)
            .FirstOrDefaultAsync(cancellationToken);
        return ToResult(existing, status, "This request was already processed.", replayed: true);
    }

    private async Task<IReadOnlyList<AttendanceDayDto>> LoadDaysAsync(int employeeId, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        await db.AttendanceRecords.AsNoTracking()
            .Where(r => r.EmployeeId == employeeId && r.AttendanceDate >= from && r.AttendanceDate <= to)
            .OrderByDescending(r => r.AttendanceDate)
            .Select(r => new AttendanceDayDto(r.AttendanceDate, r.Status, r.FirstCheckInUtc, r.LastCheckOutUtc, r.WorkedMinutes, r.BreakMinutes,
                r.LateMinutes, r.EarlyLeaveMinutes, r.OvertimeMinutes, r.PrimaryMethod, r.HasRiskFlags, r.OpenSessionStartUtc != null))
            .ToListAsync(cancellationToken);

    private async Task PublishAsync(Employee employee, string action, AttendanceStatus status, DateTime now, CancellationToken cancellationToken)
    {
        try
        {
            await realtime.PublishAttendanceChangedAsync(new AttendanceChangedMessage(employee.Id, employee.FullName, employee.EmployeeCode,
                employee.DepartmentId, employee.ManagerId, action, status.ToString(), now), cancellationToken);
        }
#pragma warning disable CA1031 // Live updates are best-effort; the attendance is already saved.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            logger.LogWarning(ex, "Real-time publish failed for employee {EmployeeId}", employee.Id);
        }
    }

    private static Error? RangeError(DateOnly from, DateOnly to)
    {
        if (to < from)
        {
            return Error.Validation("Attendance.InvalidRange", "The end date must be on or after the start date.");
        }

        return to.DayNumber - from.DayNumber > MaxHistoryDays
            ? Error.Validation("Attendance.RangeTooLarge", $"Choose a range of at most {MaxHistoryDays} days.")
            : null;
    }

    private DeviceContext Device(string? deviceHash) => new(deviceHash, currentUser.IpAddress, currentUser.UserAgent);

    private static GeoPoint? ToPoint(decimal? lat, decimal? lng) => lat.HasValue && lng.HasValue ? new GeoPoint(lat.Value, lng.Value) : null;

    private static string? NormalizeKey(string? key) => string.IsNullOrWhiteSpace(key) ? null : key.Trim();

    internal static string? HashDeviceRef(string? deviceRef)
    {
        if (string.IsNullOrWhiteSpace(deviceRef))
        {
            return null;
        }

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes("iipl-device:" + deviceRef.Trim()));
        return Convert.ToHexString(bytes);
    }

    internal static AttendanceEventDto ToDto(AttendanceEvent e, bool includeLocation) => new(
        e.Id, e.EventType, e.Method, e.OccurredAtUtc, e.GeofenceStatus, e.DistanceMeters, e.AccuracyMeters, e.VerificationStatus, e.RiskFlags,
        includeLocation ? e.Latitude : null, includeLocation ? e.Longitude : null);

    private static AttendanceActionResult ToResult(AttendanceEvent e, AttendanceStatus status, string message, bool replayed) => new(
        e.Id,
        e.EventType == AttendanceEventType.CheckIn ? "CheckIn" : "CheckOut",
        e.OccurredAtUtc,
        IndiaTime.Format(e.OccurredAtUtc, "hh:mm tt"),
        e.GeofenceStatus,
        e.DistanceMeters,
        e.VerificationStatus,
        e.RiskFlags,
        status,
        message,
        replayed);
}
