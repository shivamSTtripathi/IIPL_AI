using System.Globalization;
using FluentValidation;
using IIPL.Application.Abstractions;
using IIPL.Application.Common;
using IIPL.Application.Notifications;
using IIPL.Domain.Common;
using IIPL.Domain.Leave;
using IIPL.Domain.Notifications;
using IIPL.Domain.Organization;
using IIPL.Shared.Paging;
using IIPL.Shared.Results;
using Microsoft.EntityFrameworkCore;
using P = IIPL.Application.Authorization.Permissions;

namespace IIPL.Application.Leave;

public interface ILeaveApplicationService
{
    /// <summary>Calculates days, balance effect and routing for a request without saving anything (live preview while selecting dates).</summary>
    Task<Result<LeavePreviewDto>> PreviewAsync(LeaveRequestInput input, int? employeeId = null, CancellationToken cancellationToken = default);

    /// <summary>The signed-in employee applies for leave, optionally with one supporting document.</summary>
    Task<Result<LeaveSubmissionResult>> SubmitAsync(LeaveRequestInput input, LeaveFileUpload? attachment = null, CancellationToken cancellationToken = default);

    /// <summary>HR records leave for an employee (Leave.RecordOnBehalf). Backdating and notice limits do not apply; approval still does.</summary>
    Task<Result<LeaveSubmissionResult>> SubmitOnBehalfAsync(int employeeId, LeaveRequestInput input, LeaveFileUpload? attachment = null,
        CancellationToken cancellationToken = default);

    /// <summary>The applicant withdraws their own pending application.</summary>
    Task<Result> CancelOwnAsync(LeaveDecisionInput input, CancellationToken cancellationToken = default);

    Task<Result<PagedResult<LeaveApplicationListItem>>> ListMineAsync(LeaveStatus? status, int? year, int page = 1, int pageSize = 20,
        CancellationToken cancellationToken = default);

    Task<Result<LeaveApplicationDetailDto>> GetAsync(int id, CancellationToken cancellationToken = default);

    /// <summary>The signed-in employee's own name, code and department, for the read-only part of the application form.</summary>
    Task<Result<LeaveApplicantDto>> GetApplicantAsync(CancellationToken cancellationToken = default);
}

/// <summary>Employee side of the workflow: preview, submit, cancel, history. Approval is in <see cref="LeaveApprovalService"/>.</summary>
public sealed class LeaveApplicationService(
    IApplicationDbContext db,
    LeaveAccess access,
    LeaveLedger ledger,
    ILeaveDirectory directory,
    INotificationService notifications,
    IAuditService audit,
    LeaveAttachmentStore attachments,
    IValidator<LeaveRequestInput> validator) : ILeaveApplicationService
{
    public async Task<Result<LeavePreviewDto>> PreviewAsync(LeaveRequestInput input, int? employeeId = null, CancellationToken cancellationToken = default)
    {
        var who = await ResolveApplicantAsync(employeeId, cancellationToken);
        if (who.IsFailure)
        {
            return who.Error;
        }

        if (await validator.ValidateToErrorAsync(input, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var (employee, onBehalf) = who.Value;
        var checkedRequest = await CheckAsync(employee, input, onBehalf, cancellationToken);
        if (checkedRequest.IsFailure)
        {
            return checkedRequest.Error;
        }

        var (type, plan, tier) = checkedRequest.Value;
        decimal? remaining = null;
        if (type.TracksBalance)
        {
            var existing = await db.LeaveBalances.AsNoTracking()
                .FirstOrDefaultAsync(b => b.EmployeeId == employee.Id && b.LeaveTypeId == type.Id && b.Year == input.StartDate.Year, cancellationToken);
            remaining = existing?.Remaining ?? 0m;
            if (existing is null)
            {
                // Show what the balance will be once created, without saving it.
                var balance = await ledger.GetOrCreateAsync(employee, type, input.StartDate.Year, cancellationToken);
                remaining = balance.Remaining;
                if (db is DbContext ctx)
                {
                    ctx.ChangeTracker.Clear();
                }
            }
        }

        return new LeavePreviewDto(plan.CalendarDays, plan.ChargeableDays, plan.Slots, type.TracksBalance, remaining,
            remaining - (type.TracksBalance ? plan.ChargeableDays : null), type.NeedsAttachment(plan.ChargeableDays), tier);
    }

    public Task<Result<LeaveSubmissionResult>> SubmitAsync(LeaveRequestInput input, LeaveFileUpload? attachment = null,
        CancellationToken cancellationToken = default) =>
        SubmitCoreAsync(null, input, attachment, cancellationToken);

    public Task<Result<LeaveSubmissionResult>> SubmitOnBehalfAsync(int employeeId, LeaveRequestInput input, LeaveFileUpload? attachment = null,
        CancellationToken cancellationToken = default) =>
        SubmitCoreAsync(employeeId, input, attachment, cancellationToken);

    private async Task<Result<LeaveSubmissionResult>> SubmitCoreAsync(int? employeeId, LeaveRequestInput input, LeaveFileUpload? attachment,
        CancellationToken cancellationToken)
    {
        var who = await ResolveApplicantAsync(employeeId, cancellationToken);
        if (who.IsFailure)
        {
            return who.Error;
        }

        if (await validator.ValidateToErrorAsync(input, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var (employee, onBehalf) = who.Value;
        var checkedRequest = await CheckAsync(employee, input, onBehalf, cancellationToken);
        if (checkedRequest.IsFailure)
        {
            return checkedRequest.Error;
        }

        var (type, plan, tier) = checkedRequest.Value;
        if (attachment is null && type.NeedsAttachment(plan.ChargeableDays))
        {
            return LeaveErrors.AttachmentRequired;
        }

        PreparedLeaveFile? file = null;
        if (attachment is not null)
        {
            var prepared = await attachments.ValidateAndStoreAsync(attachment, cancellationToken);
            if (prepared.IsFailure)
            {
                return prepared.Error;
            }

            file = prepared.Value;
        }

        Result<LeaveSubmissionResult> result;
        try
        {
            result = await SaveApplicationAsync(employee, onBehalf, input, type, plan, tier, file, cancellationToken);
        }
        catch when (file is not null)
        {
            await attachments.DeleteAsync(file, CancellationToken.None);
            throw;
        }

        if (result.IsFailure && file is not null)
        {
            // Nothing was saved, so the stored document must not be left behind.
            await attachments.DeleteAsync(file, CancellationToken.None);
        }

        return result;
    }

    private async Task<Result<LeaveSubmissionResult>> SaveApplicationAsync(Employee employee, bool onBehalf, LeaveRequestInput input, LeaveType type,
        LeaveDayPlan plan, LeaveRouteTier tier, PreparedLeaveFile? file, CancellationToken cancellationToken)
    {
        var settings = await access.SettingsAsync(cancellationToken);
        try
        {
            var result = await db.ExecuteInTransactionAsync<Result<LeaveSubmissionResult>>(async ct =>
            {
                LeaveBalance? balance = null;
                if (type.TracksBalance)
                {
                    balance = await ledger.GetOrCreateAsync(employee, type, input.StartDate.Year, ct);
                    if (!type.AllowNegativeBalance && balance.Remaining < plan.ChargeableDays)
                    {
                        return LeaveErrors.InsufficientBalance(balance.Remaining, plan.ChargeableDays);
                    }
                }

                var number = settings.FormatApplicationNumber(input.StartDate.Year, await directory.NextApplicationSequenceAsync(ct));
                var application = new LeaveApplication(number, employee.Id, employee.UserId, type.Id, input.StartDate, input.StartSession, input.EndDate,
                    input.EndSession, plan, input.Reason, input.EmergencyContact, input.AdditionalRemarks, tier, access.UserId, access.NowUtc);
                db.LeaveApplications.Add(application);
                await db.SaveChangesAsync(ct);

                if (balance is not null && settings.PendingReservesBalance)
                {
                    db.LeaveBalanceTransactions.Add(balance.Record(LeaveBalanceTransactionType.Reserve, plan.ChargeableDays, application.Id,
                        "Reserved by " + number, access.UserId, access.NowUtc));
                }

                db.LeaveApprovalActions.Add(new LeaveApprovalAction(application.Id, LeaveApprovalActionType.Submitted, null, LeaveStatus.Pending,
                    access.UserId, access.EmployeeId, access.UserName, onBehalf ? "Recorded on the employee's behalf" : null, access.NowUtc, access.IpAddress));
                if (file is not null)
                {
                    db.LeaveAttachments.Add(new LeaveAttachment(application.Id, file.FileName, file.Stored.StorageKey, file.ContentType, file.Stored.SizeBytes,
                        file.Stored.Sha256Hash, file.ScanStatus, access.UserId));
                }

                audit.Add(onBehalf ? "Leave.RecordedOnBehalf" : "Leave.Submitted", nameof(LeaveApplication), Id(application.Id), newValues: new
                {
                    application.ApplicationNumber, application.EmployeeId, application.LeaveTypeId, application.StartDate, application.StartSession,
                    application.EndDate, application.EndSession, application.ChargeableDays, application.RouteTier,
                });
                await NotifySubmittedAsync(application, employee, type, ct);
                await db.SaveChangesAsync(ct);
                return new LeaveSubmissionResult(application.Id, number, application.Status, application.RouteTier, application.ChargeableDays);
            }, cancellationToken);
            if (result.IsFailure)
            {
                ClearTracker();
            }

            return result;
        }
        catch (DomainException ex)
        {
            ClearTracker();
            return LeaveErrors.Rule(ex.Message);
        }
        catch (DbUpdateException ex)
        {
            ClearTracker();
            return IsSlotConflict(ex) ? LeaveErrors.Overlap : LeaveErrors.BalanceExists;
        }
    }

    public async Task<Result> CancelOwnAsync(LeaveDecisionInput input, CancellationToken cancellationToken = default)
    {
        if (access.UserId is not { } me)
        {
            return CommonErrors.NotAuthenticated;
        }

        var application = await db.LeaveApplications.Include(a => a.Days).FirstOrDefaultAsync(a => a.Id == input.ApplicationId, cancellationToken);
        if (application is null)
        {
            return CommonErrors.NotFound(nameof(LeaveApplication), input.ApplicationId);
        }

        if (application.EmployeeId != access.EmployeeId)
        {
            return LeaveErrors.NotOwnApplication;
        }

        SetOriginalRowVersion(application, input.RowVersion);
        try
        {
            return await db.ExecuteInTransactionAsync<Result>(async ct =>
            {
                var from = application.Status;
                application.CancelPending(me, input.Remarks, access.NowUtc);
                await ReleaseReservationAsync(application, ct);
                db.LeaveApprovalActions.Add(new LeaveApprovalAction(application.Id, LeaveApprovalActionType.Cancelled, from, LeaveStatus.Cancelled,
                    me, access.EmployeeId, access.UserName, input.Remarks, access.NowUtc, access.IpAddress));
                audit.Add("Leave.CancelledByApplicant", nameof(LeaveApplication), Id(application.Id), new { Status = from }, new { application.Status });
                await NotifyApproversAsync(application, "Leave application withdrawn",
                    $"{application.ApplicationNumber} was withdrawn by the applicant.", "cancelled", ct);
                await db.SaveChangesAsync(ct);
                return Result.Success();
            }, cancellationToken);
        }
        catch (DomainException ex)
        {
            ClearTracker();
            return LeaveErrors.Rule(ex.Message);
        }
        catch (DbUpdateException)
        {
            ClearTracker();
            return LeaveErrors.AlreadyDecided;
        }
    }

    public async Task<Result<PagedResult<LeaveApplicationListItem>>> ListMineAsync(LeaveStatus? status, int? year, int page = 1, int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        if (access.EmployeeId is not { } me)
        {
            return CommonErrors.NoEmployeeProfile;
        }

        if (!await access.HasAsync(P.Leave.Apply, cancellationToken))
        {
            return LeaveErrors.Forbidden;
        }

        var query = db.LeaveApplications.AsNoTracking().Where(a => a.EmployeeId == me);
        if (status is { } s)
        {
            query = query.Where(a => a.Status == s);
        }

        if (year is { } y)
        {
            query = query.Where(a => a.StartDate.Year == y);
        }

        var paging = new PageRequest(page, pageSize);
        var total = await query.CountAsync(cancellationToken);
        var page1 = await LeaveQueries.Project(db, query.OrderByDescending(a => a.StartDate).ThenByDescending(a => a.Id).Skip(paging.Skip).Take(paging.SafePageSize))
            .ToListAsync(cancellationToken);
        var items = page1.OrderByDescending(a => a.StartDate).ThenByDescending(a => a.Id).ToList();
        return new PagedResult<LeaveApplicationListItem>(items, paging.SafePage, paging.SafePageSize, total);
    }

    public async Task<Result<LeaveApplicationDetailDto>> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        var application = await db.LeaveApplications.AsNoTracking().Include(a => a.Days).FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (application is null)
        {
            return CommonErrors.NotFound(nameof(LeaveApplication), id);
        }

        var perms = await access.PermissionsAsync(cancellationToken);
        var isOwn = application.EmployeeId == access.EmployeeId;
        var canDecideTier = LeaveRouting.CanDecide(application.RouteTier, perms);
        if (!isOwn && !perms.Contains(P.Leave.ViewAll) && !canDecideTier)
        {
            return LeaveErrors.NotVisible;
        }

        var summary = await LeaveQueries.Project(db, db.LeaveApplications.AsNoTracking().Where(a => a.Id == id)).FirstAsync(cancellationToken);
        var history = await db.LeaveApprovalActions.AsNoTracking().Where(h => h.LeaveApplicationId == id).OrderBy(h => h.OccurredAtUtc).ThenBy(h => h.Id)
            .Select(h => new LeaveApprovalActionDto(h.Action, h.FromStatus, h.ToStatus, h.ActorName, h.Remarks, h.OccurredAtUtc))
            .ToListAsync(cancellationToken);
        var canDecide = !isOwn && application.Status == LeaveStatus.Pending && canDecideTier
            && (application.ApplicantUserId is null || application.ApplicantUserId != access.UserId);

        return new LeaveApplicationDetailDto(summary, application.Reason, application.EmergencyContact, application.AdditionalRemarks,
            application.DecidedByUserId, application.DecidedAtUtc, application.DecisionRemarks, application.CancelledAtUtc, application.CancellationReason,
            [.. application.Days.OrderBy(d => d.Date).ThenBy(d => d.Half).Select(d => new LeaveDayDto(d.Date, d.Half, d.IsChargeable, d.NonChargeableReason))],
            history, canDecide, isOwn && application.Status == LeaveStatus.Pending, application.RowVersion);
    }

    public async Task<Result<LeaveApplicantDto>> GetApplicantAsync(CancellationToken cancellationToken = default)
    {
        if (access.EmployeeId is not { } me)
        {
            return CommonErrors.NoEmployeeProfile;
        }

        if (!await access.HasAsync(P.Leave.Apply, cancellationToken))
        {
            return LeaveErrors.Forbidden;
        }

        var applicant = await (from e in db.Employees.AsNoTracking()
                               join d in db.Departments.IgnoreQueryFilters() on e.DepartmentId equals d.Id
                               where e.Id == me
                               select new LeaveApplicantDto(e.Id, e.EmployeeCode, (e.FirstName + " " + e.LastName).Trim(), d.Name, e.DateOfJoining))
            .FirstOrDefaultAsync(cancellationToken);
        return applicant is null ? CommonErrors.NotFound(nameof(Employee), me) : applicant;
    }

    // ------------------------------------------------------------------ helpers

    private async Task<Result<(Employee Employee, bool OnBehalf)>> ResolveApplicantAsync(int? employeeId, CancellationToken cancellationToken)
    {
        if (access.UserId is null)
        {
            return CommonErrors.NotAuthenticated;
        }

        var onBehalf = employeeId.HasValue && employeeId != access.EmployeeId;
        if (onBehalf)
        {
            if (!await access.HasAsync(P.Leave.RecordOnBehalf, cancellationToken))
            {
                return LeaveErrors.Forbidden;
            }
        }
        else if (!await access.HasAsync(P.Leave.Apply, cancellationToken))
        {
            return LeaveErrors.Forbidden;
        }

        var target = employeeId ?? access.EmployeeId;
        if (target is null)
        {
            return CommonErrors.NoEmployeeProfile;
        }

        var employee = await db.Employees.FirstOrDefaultAsync(e => e.Id == target, cancellationToken);
        return employee is null ? CommonErrors.NotFound(nameof(Employee), target) : (employee, onBehalf);
    }

    /// <summary>All business rules of a request. Returns the leave type, the day plan and the approval tier.</summary>
    private async Task<Result<(LeaveType Type, LeaveDayPlan Plan, LeaveRouteTier Tier)>> CheckAsync(Employee employee, LeaveRequestInput input, bool onBehalf,
        CancellationToken cancellationToken)
    {
        if (employee.Status is EmploymentStatus.Suspended or EmploymentStatus.Exited)
        {
            return LeaveErrors.EmployeeInactive;
        }

        var type = await db.LeaveTypes.FirstOrDefaultAsync(t => t.Id == input.LeaveTypeId, cancellationToken);
        if (type is null || !type.IsActive)
        {
            return LeaveErrors.LeaveTypeInactive;
        }

        var today = access.Today;
        if (input.StartDate.Year != input.EndDate.Year)
        {
            return LeaveErrors.CrossesYear;
        }

        if (input.StartDate < employee.DateOfJoining)
        {
            return LeaveErrors.BeforeJoining;
        }

        if (input.StartDate.Year > today.Year + 1)
        {
            return LeaveErrors.TooFarAhead;
        }

        if (!type.AllowHalfDay && (input.StartSession != LeaveSession.FullDay || input.EndSession != LeaveSession.FullDay))
        {
            return LeaveErrors.HalfDayNotAllowed;
        }

        if (!onBehalf)
        {
            var daysBack = today.DayNumber - input.StartDate.DayNumber;
            if (daysBack > type.MaxBackdatedDays)
            {
                return LeaveErrors.Backdated(type.MaxBackdatedDays);
            }

            if (type.MinNoticeDays > 0 && input.StartDate.DayNumber - today.DayNumber < type.MinNoticeDays)
            {
                return LeaveErrors.Notice(type.MinNoticeDays);
            }
        }

        var weeklyOff = await db.Shifts.AsNoTracking().Where(s => s.Id == employee.ShiftId).Select(s => (Domain.Scheduling.WeekDays?)s.WeeklyOffDays)
            .FirstOrDefaultAsync(cancellationToken) ?? (await access.SettingsAsync(cancellationToken)).OrganizationWeeklyOffDays;
        var holidays = await access.HolidayDatesAsync(input.StartDate, input.EndDate, employee.BranchId, employee.DepartmentId, cancellationToken);

        LeaveDayPlan plan;
        try
        {
            plan = LeaveDayCalculator.Build(input.StartDate, input.StartSession, input.EndDate, input.EndSession, weeklyOff, holidays,
                type.ExcludeWeeklyOffs, type.ExcludeHolidays);
        }
        catch (DomainException ex)
        {
            return LeaveErrors.Rule(ex.Message);
        }

        if (plan.ChargeableDays <= 0)
        {
            return LeaveErrors.NoChargeableDays;
        }

        if (type.MaxConsecutiveDays is { } max && plan.CalendarDays > max)
        {
            return LeaveErrors.TooLong(max);
        }

        var slots = plan.Slots.Select(s => new { s.Date, s.Half }).ToList();
        var taken = await db.LeaveApplicationDays.AsNoTracking()
            .Where(d => d.EmployeeId == employee.Id && d.IsActive && d.Date >= input.StartDate && d.Date <= input.EndDate)
            .Select(d => new { d.Date, d.Half }).ToListAsync(cancellationToken);
        if (taken.Any(slots.Contains))
        {
            return LeaveErrors.Overlap;
        }

        var applicantPermissions = employee.UserId is { } uid ? await access.PermissionsOfAsync(uid, cancellationToken) : new HashSet<string>();
        return (type, plan, LeaveRouting.TierFor(applicantPermissions));
    }

    private async Task ReleaseReservationAsync(LeaveApplication application, CancellationToken cancellationToken)
    {
        if (!await ledger.HasOpenReservationAsync(application.Id, cancellationToken))
        {
            return;
        }

        var balance = await db.LeaveBalances.FirstAsync(b => b.EmployeeId == application.EmployeeId && b.LeaveTypeId == application.LeaveTypeId
            && b.Year == application.Year, cancellationToken);
        db.LeaveBalanceTransactions.Add(balance.Record(LeaveBalanceTransactionType.ReleaseReserve, application.ChargeableDays, application.Id,
            "Released: " + application.ApplicationNumber + " cancelled", access.UserId, access.NowUtc));
    }

    private async Task NotifySubmittedAsync(LeaveApplication a, Employee employee, LeaveType type, CancellationToken cancellationToken)
    {
        var range = LeaveQueries.Range(a);
        await NotifyApproversAsync(a, "Leave application awaiting approval",
            $"{a.ApplicationNumber} from {employee.FullName}: {type.Name}, {range} ({a.ChargeableDays:0.#} day(s)).", "submitted", cancellationToken);
        if (a.ApplicantUserId is { } applicant)
        {
            await notifications.EnqueueAsync([new NotificationRequest(applicant, NotificationCategory.Leave, "Leave application submitted",
                $"{a.ApplicationNumber} for {range} is pending approval.", "/Leave/History", $"leave:{a.ApplicationNumber}:submitted")], cancellationToken);
        }
    }

    private async Task NotifyApproversAsync(LeaveApplication a, string title, string body, string eventName, CancellationToken cancellationToken)
    {
        var approvers = await directory.GetActiveUserIdsWithPermissionAsync(LeaveRouting.PermissionFor(a.RouteTier), cancellationToken);
        var requests = approvers.Where(u => u != a.ApplicantUserId)
            .Select(u => new NotificationRequest(u, NotificationCategory.Leave, title, body, "/LeaveApprovals",
                string.Create(CultureInfo.InvariantCulture, $"leave:{a.ApplicationNumber}:{eventName}:{u}")))
            .ToList();
        await notifications.EnqueueAsync(requests, cancellationToken);
    }

    private void SetOriginalRowVersion(LeaveApplication application, byte[]? rowVersion)
    {
        if (rowVersion is { Length: > 0 } && db is DbContext ctx)
        {
            ctx.Entry(application).Property(x => x.RowVersion).OriginalValue = rowVersion;
        }
    }

    private void ClearTracker()
    {
        if (db is DbContext ctx)
        {
            ctx.ChangeTracker.Clear();
        }
    }

    internal static bool IsSlotConflict(DbUpdateException ex) =>
        (ex.InnerException?.Message ?? ex.Message).Contains("UX_LeaveApplicationDays_ActiveSlot", StringComparison.OrdinalIgnoreCase);

    private static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Shared projections.</summary>
internal static class LeaveQueries
{
    public static IQueryable<LeaveApplicationListItem> Project(IApplicationDbContext db, IQueryable<LeaveApplication> query) =>
        from a in query
        join e in db.Employees.IgnoreQueryFilters() on a.EmployeeId equals e.Id
        join d in db.Departments.IgnoreQueryFilters() on e.DepartmentId equals d.Id
        join t in db.LeaveTypes.IgnoreQueryFilters() on a.LeaveTypeId equals t.Id
        select new LeaveApplicationListItem(a.Id, a.ApplicationNumber, e.Id, e.EmployeeCode, e.FirstName + " " + e.LastName, d.Id, d.Name,
            t.Id, t.Name, t.ColorHex, a.StartDate, a.StartSession, a.EndDate, a.EndSession, a.CalendarDays, a.ChargeableDays, a.SubmittedAtUtc,
            a.Status, a.RouteTier, db.LeaveAttachments.Count(x => x.LeaveApplicationId == a.Id));

    public static string Range(LeaveApplication a) => a.StartDate == a.EndDate
        ? a.StartDate.ToString("dd MMM yyyy", CultureInfo.InvariantCulture)
        : $"{a.StartDate.ToString("dd MMM", CultureInfo.InvariantCulture)} – {a.EndDate.ToString("dd MMM yyyy", CultureInfo.InvariantCulture)}";
}
