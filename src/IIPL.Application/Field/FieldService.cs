using System.Globalization;
using FluentValidation;
using IIPL.Application.Abstractions;
using IIPL.Application.Attendance;
using IIPL.Application.Authorization;
using IIPL.Application.Common;
using IIPL.Domain.Attendance;
using IIPL.Domain.Common;
using IIPL.Domain.Field;
using IIPL.Domain.Organization;
using IIPL.Domain.Privacy;
using IIPL.Domain.Scheduling;
using IIPL.Shared.Results;
using IIPL.Shared.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace IIPL.Application.Field;

public sealed record FieldAssignmentInput(int AssigneeEmployeeId, string DestinationName, string? DestinationAddress, decimal? DestinationLatitude,
    decimal? DestinationLongitude, int RadiusMeters, string Purpose, DateOnly ExpectedDate, TimeOnly? ExpectedStartTime, TimeOnly? ExpectedEndTime);

public sealed record FieldPositionInput(decimal? Latitude, decimal? Longitude, decimal? AccuracyMeters, DateTime? ClientTimeUtc, string? DeviceRef, string? Notes = null);

public sealed record FieldVisitDto(long Id, DateTime CheckInUtc, DateTime? CheckOutUtc, int? DurationMinutes, decimal? CheckInDistanceMeters, RiskFlags CheckInRiskFlags,
    decimal? CheckInLatitude, decimal? CheckInLongitude, decimal? CheckOutLatitude, decimal? CheckOutLongitude, string? Notes,
    VisitReviewStatus ReviewStatus, string? ReviewComment, string? ReviewedBy, DateTime? ReviewedAtUtc);

public sealed record FieldAssignmentDto(int Id, int AssigneeEmployeeId, string AssigneeName, string AssigneeCode, string AssignedByName,
    string DestinationName, string? DestinationAddress, decimal? DestinationLatitude, decimal? DestinationLongitude, int RadiusMeters, string Purpose,
    DateOnly ExpectedDate, TimeOnly? ExpectedStartTime, TimeOnly? ExpectedEndTime, FieldAssignmentStatus Status, string? ResponseReason, FieldVisitDto? Visit);

public sealed record FieldAssignmentFilter(DateOnly? From, DateOnly? To, FieldAssignmentStatus? Status, int? EmployeeId);

public sealed class FieldAssignmentInputValidator : AbstractValidator<FieldAssignmentInput>
{
    public FieldAssignmentInputValidator()
    {
        RuleFor(x => x.AssigneeEmployeeId).GreaterThan(0).WithMessage("Select an employee.");
        RuleFor(x => x.DestinationName).NotEmpty().MaximumLength(150);
        RuleFor(x => x.DestinationAddress).MaximumLength(300);
        RuleFor(x => x.Purpose).NotEmpty().MaximumLength(500);
        RuleFor(x => x.DestinationLatitude).InclusiveBetween(-90m, 90m);
        RuleFor(x => x.DestinationLongitude).InclusiveBetween(-180m, 180m);
        RuleFor(x => x).Must(x => x.DestinationLatitude.HasValue == x.DestinationLongitude.HasValue)
            .WithName("Destination").WithMessage("Destination latitude and longitude must be supplied together.");
        RuleFor(x => x.RadiusMeters).InclusiveBetween(20, 5000);
        RuleFor(x => x.ExpectedEndTime).GreaterThan(x => x.ExpectedStartTime)
            .When(x => x.ExpectedStartTime.HasValue && x.ExpectedEndTime.HasValue).WithMessage("End time must be after start time.");
    }
}

public sealed class FieldPositionInputValidator : AbstractValidator<FieldPositionInput>
{
    public FieldPositionInputValidator()
    {
        RuleFor(x => x.Latitude).InclusiveBetween(-90m, 90m);
        RuleFor(x => x.Longitude).InclusiveBetween(-180m, 180m);
        RuleFor(x => x.AccuracyMeters).GreaterThanOrEqualTo(0m);
        RuleFor(x => x).Must(x => x.Latitude.HasValue == x.Longitude.HasValue).WithName("Location").WithMessage("Latitude and longitude must be supplied together.");
        RuleFor(x => x.DeviceRef).MaximumLength(64);
        RuleFor(x => x.Notes).MaximumLength(1000);
    }
}

public interface IFieldService
{
    Task<Result<IReadOnlyList<FieldAssignmentDto>>> ListMineAsync(bool includeHistory, CancellationToken cancellationToken = default);
    Task<Result<IReadOnlyList<FieldAssignmentDto>>> ListManagedAsync(FieldAssignmentFilter filter, CancellationToken cancellationToken = default);
    Task<Result<FieldAssignmentDto>> GetAsync(int id, CancellationToken cancellationToken = default);
    Task<Result<int>> CreateAsync(FieldAssignmentInput input, CancellationToken cancellationToken = default);
    Task<Result> AcceptAsync(int id, CancellationToken cancellationToken = default);
    Task<Result> DeclineAsync(int id, string reason, CancellationToken cancellationToken = default);
    Task<Result> CancelAsync(int id, string? reason, CancellationToken cancellationToken = default);
    Task<Result<FieldAssignmentDto>> CheckInAsync(int id, FieldPositionInput position, CancellationToken cancellationToken = default);
    Task<Result<FieldAssignmentDto>> CheckOutAsync(int id, FieldPositionInput position, CancellationToken cancellationToken = default);
    Task<Result> ReviewAsync(int id, bool approved, string? comment, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<LookupAssignee>> GetAssignableEmployeesAsync(CancellationToken cancellationToken = default);
}

public sealed record LookupAssignee(int Id, string Name, string Code, string Department);

/// <summary>Field assignments and visits (SRS 3.8).</summary>
public sealed class FieldService(
    IApplicationDbContext db,
    ICurrentUser currentUser,
    TimeProvider clock,
    IDataScopeService dataScope,
    IPermissionService permissions,
    IAuditService audit,
    IRealtimePublisher realtime,
    IValidator<FieldAssignmentInput> assignmentValidator,
    IValidator<FieldPositionInput> positionValidator,
    ILogger<FieldService> logger) : IFieldService
{
    /// <summary>GPS accuracy threshold for field check-ins (metres).</summary>
    private const int FieldMaxAccuracyMeters = 100;

    public async Task<Result<IReadOnlyList<FieldAssignmentDto>>> ListMineAsync(bool includeHistory, CancellationToken cancellationToken = default)
    {
        if (currentUser.EmployeeId is not { } me)
        {
            return CommonErrors.NoEmployeeProfile;
        }

        var today = Today();
        var query = db.FieldAssignments.AsNoTracking().Where(a => a.AssigneeEmployeeId == me);
        query = includeHistory
            ? query.Where(a => a.ExpectedDate >= today.AddDays(-90))
            : query.Where(a => a.ExpectedDate >= today || a.Status == FieldAssignmentStatus.InProgress);
        return Result.Success(await ProjectAsync(query.OrderBy(a => a.ExpectedDate).ThenBy(a => a.ExpectedStartTime), includeLocations: true, cancellationToken));
    }

    public async Task<Result<IReadOnlyList<FieldAssignmentDto>>> ListManagedAsync(FieldAssignmentFilter filter, CancellationToken cancellationToken = default)
    {
        var scope = await dataScope.GetAttendanceScopeAsync(cancellationToken);
        if (scope.Level is DataScopeLevel.None or DataScopeLevel.Self)
        {
            return CommonErrors.OutOfScope;
        }

        var employeeIds = dataScope.Apply(db.Employees.AsNoTracking(), scope).Select(e => e.Id);
        var query = db.FieldAssignments.AsNoTracking().Where(a => employeeIds.Contains(a.AssigneeEmployeeId));
        var from = filter.From ?? Today().AddDays(-30);
        var to = filter.To ?? Today().AddDays(60);
        query = query.Where(a => a.ExpectedDate >= from && a.ExpectedDate <= to);
        if (filter.Status is { } status)
        {
            query = query.Where(a => a.Status == status);
        }

        if (filter.EmployeeId is { } employeeId)
        {
            query = query.Where(a => a.AssigneeEmployeeId == employeeId);
        }

        var showLocations = await CanSeeLocationsAsync(cancellationToken);
        return Result.Success(await ProjectAsync(query.OrderByDescending(a => a.ExpectedDate).ThenBy(a => a.ExpectedStartTime), showLocations, cancellationToken));
    }

    public async Task<Result<FieldAssignmentDto>> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        var assignment = await db.FieldAssignments.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (assignment is null)
        {
            return CommonErrors.NotFound(nameof(FieldAssignment), id);
        }

        var isSelf = assignment.AssigneeEmployeeId == currentUser.EmployeeId;
        if (!isSelf && !await dataScope.CanAccessEmployeeAsync(assignment.AssigneeEmployeeId, cancellationToken))
        {
            return CommonErrors.OutOfScope;
        }

        var showLocations = isSelf || await CanSeeLocationsAsync(cancellationToken);
        var dto = (await ProjectAsync(db.FieldAssignments.AsNoTracking().Where(a => a.Id == id), showLocations, cancellationToken))[0];
        if (!isSelf && showLocations && dto.Visit?.CheckInLatitude is not null)
        {
            await audit.WriteAsync("Location.Viewed", nameof(FieldAssignment), id.ToString(CultureInfo.InvariantCulture),
                newValues: new { dto.AssigneeEmployeeId }, cancellationToken: cancellationToken);
        }

        return dto;
    }

    public async Task<Result<int>> CreateAsync(FieldAssignmentInput input, CancellationToken cancellationToken = default)
    {
        if (await assignmentValidator.ValidateToErrorAsync(input, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        if (currentUser.EmployeeId is not { } me)
        {
            return CommonErrors.NoEmployeeProfile;
        }

        if (input.ExpectedDate < Today())
        {
            return Error.Validation("Field.PastDate", "The expected date cannot be in the past.");
        }

        if (!await dataScope.CanAccessEmployeeAsync(input.AssigneeEmployeeId, cancellationToken))
        {
            return CommonErrors.OutOfScope;
        }

        var assignee = await db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == input.AssigneeEmployeeId, cancellationToken);
        if (assignee is null || !assignee.CanMarkAttendance)
        {
            return Error.Validation("Field.InvalidAssignee", "The selected employee is not active.");
        }

        var allowsField = await db.AttendancePolicies.AsNoTracking().AnyAsync(p => p.Id == assignee.AttendancePolicyId && p.AllowField, cancellationToken);
        if (!allowsField)
        {
            return Error.Validation("Field.PolicyDisallows", "This employee's attendance policy does not allow field attendance. Update the policy first.");
        }

        GeoPoint? destination = input.DestinationLatitude.HasValue && input.DestinationLongitude.HasValue
            ? new GeoPoint(input.DestinationLatitude.Value, input.DestinationLongitude.Value)
            : null;
        var assignment = new FieldAssignment(input.AssigneeEmployeeId, me, input.DestinationName, input.DestinationAddress, destination, input.RadiusMeters,
            input.Purpose, input.ExpectedDate, input.ExpectedStartTime, input.ExpectedEndTime);
        db.FieldAssignments.Add(assignment);
        await db.SaveChangesAsync(cancellationToken);
        audit.Add("Field.AssignmentCreated", nameof(FieldAssignment), Id(assignment.Id), newValues: input);
        await db.SaveChangesAsync(cancellationToken);
        return assignment.Id;
    }

    public Task<Result> AcceptAsync(int id, CancellationToken cancellationToken = default) =>
        MutateOwnAsync(id, (a, now) => a.Accept(now), "Field.AssignmentAccepted", cancellationToken);

    public Task<Result> DeclineAsync(int id, string reason, CancellationToken cancellationToken = default) =>
        string.IsNullOrWhiteSpace(reason)
            ? Task.FromResult(Result.Failure(Error.Validation("Field.ReasonRequired", "Please give a reason for declining.")))
            : MutateOwnAsync(id, (a, now) => a.Decline(reason, now), "Field.AssignmentDeclined", cancellationToken);

    public async Task<Result> CancelAsync(int id, string? reason, CancellationToken cancellationToken = default)
    {
        var assignment = await db.FieldAssignments.FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (assignment is null)
        {
            return CommonErrors.NotFound(nameof(FieldAssignment), id);
        }

        if (assignment.AssignedByEmployeeId != currentUser.EmployeeId && !await dataScope.CanAccessEmployeeAsync(assignment.AssigneeEmployeeId, cancellationToken))
        {
            return CommonErrors.OutOfScope;
        }

        try
        {
            assignment.Cancel(reason);
        }
        catch (DomainException ex)
        {
            return Error.Conflict("Field.InvalidState", ex.Message);
        }

        audit.Add("Field.AssignmentCancelled", nameof(FieldAssignment), Id(id), newValues: new { reason });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result<FieldAssignmentDto>> CheckInAsync(int id, FieldPositionInput position, CancellationToken cancellationToken = default)
    {
        if (await positionValidator.ValidateToErrorAsync(position, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        if (currentUser.EmployeeId is not { } me)
        {
            return CommonErrors.NoEmployeeProfile;
        }

        var assignment = await db.FieldAssignments.FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (assignment is null || assignment.AssigneeEmployeeId != me)
        {
            return CommonErrors.NotFound(nameof(FieldAssignment), id);
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var today = IndiaTime.DateOf(now);
        if (assignment.Status != FieldAssignmentStatus.Accepted)
        {
            return Error.Conflict("Field.NotAccepted", "Accept the assignment before checking in.");
        }

        if (assignment.ExpectedDate != today)
        {
            return Error.Validation("Field.WrongDate", $"This visit is planned for {assignment.ExpectedDate:dd-MM-yyyy}. Check in on that date.");
        }

        if (!await db.LocationConsents.AnyAsync(c => c.EmployeeId == me && c.NoticeVersion == LocationConsent.CurrentNoticeVersion, cancellationToken))
        {
            return AttendanceErrors.ConsentRequired;
        }

        // Only a visit opened today blocks a new one: an unclosed visit from an earlier day is left as it was and does not
        // carry over past midnight (IST), so each day starts clean.
        var startOfTodayUtc = IndiaTime.ToUtc(today, TimeOnly.MinValue);
        if (await db.FieldVisits.AnyAsync(v => v.EmployeeId == me && v.CheckOutUtc == null && v.CheckInUtc >= startOfTodayUtc, cancellationToken))
        {
            return Error.Conflict("Field.VisitOpen", "Check out of your current visit before starting another.");
        }

        var employee = await db.Employees.AsNoTracking().FirstAsync(e => e.Id == me, cancellationToken);
        if (!employee.CanMarkAttendance)
        {
            return AttendanceErrors.EmployeeInactive;
        }

        var shift = await db.Shifts.AsNoTracking().FirstAsync(s => s.Id == employee.ShiftId, cancellationToken);
        GeoPoint? point = position.Latitude.HasValue && position.Longitude.HasValue ? new GeoPoint(position.Latitude.Value, position.Longitude.Value) : null;
        if (await RejectOutsideVisitLocationAsync(assignment, point, position.AccuracyMeters, "CheckIn", cancellationToken) is { } outside)
        {
            return outside;
        }

        var assessment = assignment.AssessPosition(point, position.AccuracyMeters, FieldMaxAccuracyMeters);
        var device = new DeviceContext(AttendanceService.HashDeviceRef(position.DeviceRef), currentUser.IpAddress, currentUser.UserAgent);

        var status = await db.ExecuteInTransactionAsync(async ct =>
        {
            // Midnight reset: a punch-out forgotten on an earlier day does not keep that day's session open.
            await AttendanceRecorder.CloseStaleSessionAsync(db, me, today, ct);
            var visit = new FieldVisit(assignment.Id, me, now, point, position.AccuracyMeters, assessment.DistanceMeters, assessment.Flags);
            db.FieldVisits.Add(visit);
            assignment.Start();
            await db.SaveChangesAsync(ct);

            // A field check-in also opens the attendance day if the employee has not checked in yet (FR-165).
            if (await AttendanceRecorder.FindOpenSessionAsync(db, me, ct) is null)
            {
                var evt = AttendanceEvent.Create(me, today, AttendanceEventType.CheckIn, AttendanceMethod.Field, now, position.ClientTimeUtc, point,
                    position.AccuracyMeters, assessment, null, device, null, currentUser.UserName, visit.Id, $"Field visit: {assignment.DestinationName}");
                db.AttendanceEvents.Add(evt);
                var record = await AttendanceRecorder.RecalculateAsync(db, me, today, ShiftRule.From(shift), shift.IsWeeklyOff(today), evt, ct);
                await db.SaveChangesAsync(ct);
                return record.Status;
            }

            return (AttendanceStatus?)null;
        }, cancellationToken);

        logger.LogInformation("Employee {EmployeeId} checked in to field assignment {AssignmentId} ({Distance} m, flags {Flags})",
            me, id, assessment.DistanceMeters, assessment.Flags);
        await PublishAsync(employee, "FieldCheckIn", status?.ToString() ?? AttendanceStatus.FieldDuty.ToString(), now, cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    public async Task<Result<FieldAssignmentDto>> CheckOutAsync(int id, FieldPositionInput position, CancellationToken cancellationToken = default)
    {
        if (await positionValidator.ValidateToErrorAsync(position, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        if (currentUser.EmployeeId is not { } me)
        {
            return CommonErrors.NoEmployeeProfile;
        }

        var assignment = await db.FieldAssignments.FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (assignment is null || assignment.AssigneeEmployeeId != me)
        {
            return CommonErrors.NotFound(nameof(FieldAssignment), id);
        }

        var visit = await db.FieldVisits.FirstOrDefaultAsync(v => v.FieldAssignmentId == id && v.CheckOutUtc == null, cancellationToken);
        if (visit is null)
        {
            return Error.Conflict("Field.NoOpenVisit", "You have not checked in to this visit.");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        GeoPoint? point = position.Latitude.HasValue && position.Longitude.HasValue ? new GeoPoint(position.Latitude.Value, position.Longitude.Value) : null;
        if (await RejectOutsideVisitLocationAsync(assignment, point, position.AccuracyMeters, "CheckOut", cancellationToken) is { } outside)
        {
            return outside;
        }

        visit.CheckOut(now, point, position.AccuracyMeters, position.Notes);
        assignment.Complete();
        await db.SaveChangesAsync(cancellationToken);

        var employee = await db.Employees.AsNoTracking().FirstAsync(e => e.Id == me, cancellationToken);
        await PublishAsync(employee, "FieldCheckOut", AttendanceStatus.FieldDuty.ToString(), now, cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    public async Task<Result> ReviewAsync(int id, bool approved, string? comment, CancellationToken cancellationToken = default)
    {
        if (currentUser.EmployeeId is not { } me)
        {
            return CommonErrors.NoEmployeeProfile;
        }

        var assignment = await db.FieldAssignments.FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (assignment is null)
        {
            return CommonErrors.NotFound(nameof(FieldAssignment), id);
        }

        if (assignment.AssigneeEmployeeId == me)
        {
            return Error.Forbidden("Field.SelfReview", "You cannot review your own visit.");
        }

        if (!await dataScope.CanAccessEmployeeAsync(assignment.AssigneeEmployeeId, cancellationToken))
        {
            return CommonErrors.OutOfScope;
        }

        if (!approved && string.IsNullOrWhiteSpace(comment))
        {
            return Error.Validation("Field.CommentRequired", "Add a comment explaining why the visit is rejected.");
        }

        var visit = await db.FieldVisits.FirstOrDefaultAsync(v => v.FieldAssignmentId == id, cancellationToken);
        if (visit is null)
        {
            return Error.Conflict("Field.NoVisit", "There is no visit to review yet.");
        }

        try
        {
            visit.Review(approved, comment, me, clock.GetUtcNow().UtcDateTime);
            assignment.Review(approved);
        }
        catch (DomainException ex)
        {
            return Error.Conflict("Field.InvalidState", ex.Message);
        }

        audit.Add(approved ? "Field.VisitApproved" : "Field.VisitRejected", nameof(FieldAssignment), Id(id), newValues: new { comment });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<IReadOnlyList<LookupAssignee>> GetAssignableEmployeesAsync(CancellationToken cancellationToken = default)
    {
        var scope = await dataScope.GetAttendanceScopeAsync(cancellationToken);
        var fieldPolicies = db.AttendancePolicies.Where(p => p.AllowField).Select(p => p.Id);
        return await dataScope.Apply(db.Employees.AsNoTracking(), scope)
            .Where(e => e.Status != EmploymentStatus.Exited && e.Status != EmploymentStatus.Suspended && fieldPolicies.Contains(e.AttendancePolicyId))
            .OrderBy(e => e.FirstName)
            .Select(e => new LookupAssignee(e.Id, (e.FirstName + " " + e.LastName).Trim(), e.EmployeeCode, e.Department!.Name))
            .ToListAsync(cancellationToken);
    }

    // ---------------------------------------------------------------- helpers

    private async Task<Result> MutateOwnAsync(int id, Action<FieldAssignment, DateTime> action, string auditAction, CancellationToken cancellationToken)
    {
        var assignment = await db.FieldAssignments.FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (assignment is null || assignment.AssigneeEmployeeId != currentUser.EmployeeId)
        {
            return CommonErrors.NotFound(nameof(FieldAssignment), id);
        }

        try
        {
            action(assignment, clock.GetUtcNow().UtcDateTime);
        }
        catch (DomainException ex)
        {
            return Error.Conflict("Field.InvalidState", ex.Message);
        }

        audit.Add(auditAction, nameof(FieldAssignment), Id(id));
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    /// <summary>Applies the 150 m field punch rule; a refused punch is audited and nothing else is recorded.</summary>
    private async Task<Error?> RejectOutsideVisitLocationAsync(FieldAssignment assignment, GeoPoint? point, decimal? accuracyMeters, string action,
        CancellationToken cancellationToken)
    {
        if (FieldPunchRule.Check(assignment, point) is not { } error)
        {
            return null;
        }

        await audit.WriteAsync("Field.PunchRejected", nameof(FieldAssignment), Id(assignment.Id),
            newValues: new { Action = action, Reason = point is null ? "NoLocation" : "OutsideVisitLocation",
                DistanceMeters = point is { } p ? assignment.DistanceFromDestination(p) : null, FieldAssignment.PunchRadiusMeters, accuracyMeters },
            cancellationToken: cancellationToken);
        logger.LogInformation("Field punch refused for assignment {AssignmentId}: {Code}", assignment.Id, error.Code);
        return error;
    }

    private async Task<bool> CanSeeLocationsAsync(CancellationToken cancellationToken) =>
        currentUser.UserId is { } uid && await permissions.HasPermissionAsync(uid, Permissions.Attendance.ViewOthersLocation, cancellationToken);

    private async Task<IReadOnlyList<FieldAssignmentDto>> ProjectAsync(IQueryable<FieldAssignment> query, bool includeLocations, CancellationToken cancellationToken)
    {
        var rows = await query
            .Select(a => new
            {
                Assignment = a,
                Assignee = db.Employees.Where(e => e.Id == a.AssigneeEmployeeId).Select(e => new { Name = (e.FirstName + " " + e.LastName).Trim(), e.EmployeeCode }).First(),
                AssignedBy = db.Employees.Where(e => e.Id == a.AssignedByEmployeeId).Select(e => (e.FirstName + " " + e.LastName).Trim()).First(),
                Visit = db.FieldVisits.Where(v => v.FieldAssignmentId == a.Id).OrderByDescending(v => v.CheckInUtc).FirstOrDefault(),
            })
            .Take(500)
            .ToListAsync(cancellationToken);

        var reviewerIds = rows.Where(r => r.Visit?.ReviewedByEmployeeId != null).Select(r => r.Visit!.ReviewedByEmployeeId!.Value).Distinct().ToList();
        var reviewers = await db.Employees.AsNoTracking().Where(e => reviewerIds.Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, e => (e.FirstName + " " + e.LastName).Trim(), cancellationToken);

        return rows.Select(r =>
        {
            var a = r.Assignment;
            var v = r.Visit;
            FieldVisitDto? visit = v is null ? null : new FieldVisitDto(v.Id, v.CheckInUtc, v.CheckOutUtc, v.DurationMinutes, v.CheckInDistanceMeters, v.CheckInRiskFlags,
                includeLocations ? v.CheckInLatitude : null, includeLocations ? v.CheckInLongitude : null,
                includeLocations ? v.CheckOutLatitude : null, includeLocations ? v.CheckOutLongitude : null,
                v.Notes, v.ReviewStatus, v.ReviewComment, v.ReviewedByEmployeeId is { } rid ? reviewers.GetValueOrDefault(rid) : null, v.ReviewedAtUtc);
            return new FieldAssignmentDto(a.Id, a.AssigneeEmployeeId, r.Assignee.Name, r.Assignee.EmployeeCode, r.AssignedBy, a.DestinationName, a.DestinationAddress,
                a.DestinationLatitude, a.DestinationLongitude, a.RadiusMeters, a.Purpose, a.ExpectedDate, a.ExpectedStartTime, a.ExpectedEndTime, a.Status,
                a.ResponseReason, visit);
        }).ToList();
    }

    private async Task PublishAsync(Employee employee, string action, string status, DateTime now, CancellationToken cancellationToken)
    {
        try
        {
            await realtime.PublishAttendanceChangedAsync(new AttendanceChangedMessage(employee.Id, employee.FullName, employee.EmployeeCode,
                employee.DepartmentId, employee.ManagerId, action, status, now), cancellationToken);
        }
#pragma warning disable CA1031 // Live updates are best-effort.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            logger.LogWarning(ex, "Real-time publish failed for employee {EmployeeId}", employee.Id);
        }
    }

    private DateOnly Today() => IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime);

    private static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);
}
