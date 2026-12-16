using System.Globalization;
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

public interface ILeaveApprovalService
{
    /// <summary>
    /// Applications the caller may see: everything with Leave.ViewAll, otherwise the tiers they can decide. The applicant's own
    /// applications never appear as decidable.
    /// </summary>
    Task<Result<PagedResult<LeaveApplicationListItem>>> SearchAsync(LeaveApplicationFilter filter, CancellationToken cancellationToken = default);

    Task<Result<LeaveApprovalSummaryDto>> GetSummaryAsync(CancellationToken cancellationToken = default);

    Task<Result> ApproveAsync(LeaveDecisionInput input, CancellationToken cancellationToken = default);
    Task<Result> RejectAsync(LeaveDecisionInput input, CancellationToken cancellationToken = default);

    /// <summary>HR / Super Admin cancel approved leave (Leave.CancelApproved); the balance is restored.</summary>
    Task<Result> CancelApprovedAsync(LeaveDecisionInput input, CancellationToken cancellationToken = default);

    /// <summary>Super Admin override (Leave.Override): a rejected application becomes approved.</summary>
    Task<Result> OverrideRejectedAsync(LeaveDecisionInput input, CancellationToken cancellationToken = default);

    /// <summary>Super Admin override (Leave.Override): move a pending application to another approval tier.</summary>
    Task<Result> RerouteAsync(LeaveDecisionInput input, LeaveRouteTier tier, CancellationToken cancellationToken = default);
}

/// <summary>
/// Approval workflow. Every decision runs in one transaction (status, ledger, day rows, history, audit, notification) and uses the
/// application's RowVersion, so concurrent or repeated decisions fail instead of applying twice.
/// </summary>
public sealed class LeaveApprovalService(
    IApplicationDbContext db,
    LeaveAccess access,
    LeaveLedger ledger,
    INotificationService notifications,
    IAuditService audit) : ILeaveApprovalService
{
    public async Task<Result<PagedResult<LeaveApplicationListItem>>> SearchAsync(LeaveApplicationFilter filter, CancellationToken cancellationToken = default)
    {
        var perms = await access.PermissionsAsync(cancellationToken);
        var tiers = LeaveRouting.DecidableTiers(perms);
        var viewAll = perms.Contains(P.Leave.ViewAll);
        if (!viewAll && tiers.Count == 0)
        {
            return LeaveErrors.Forbidden;
        }

        var query = db.LeaveApplications.AsNoTracking();
        if (!viewAll || filter.PendingForMeOnly)
        {
            query = query.Where(a => tiers.Contains(a.RouteTier));
        }

        if (filter.PendingForMeOnly)
        {
            var me = access.EmployeeId;
            var myUser = access.UserId;
            query = query.Where(a => a.Status == LeaveStatus.Pending && a.EmployeeId != me && a.ApplicantUserId != myUser);
        }

        if (filter.EmployeeId is { } emp)
        {
            query = query.Where(a => a.EmployeeId == emp);
        }

        if (filter.DepartmentId is { } dep)
        {
            query = query.Where(a => db.Employees.Any(e => e.Id == a.EmployeeId && e.DepartmentId == dep));
        }

        if (filter.LeaveTypeId is { } type)
        {
            query = query.Where(a => a.LeaveTypeId == type);
        }

        if (filter.Status is { } status)
        {
            query = query.Where(a => a.Status == status);
        }

        if (filter.From is { } from)
        {
            query = query.Where(a => a.EndDate >= from);
        }

        if (filter.To is { } to)
        {
            query = query.Where(a => a.StartDate <= to);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var s = filter.Search.Trim();
            query = query.Where(a => a.ApplicationNumber.Contains(s)
                || db.Employees.Any(e => e.Id == a.EmployeeId && (e.FirstName.Contains(s) || e.LastName.Contains(s) || e.EmployeeCode.Contains(s))));
        }

        var paging = new PageRequest(filter.Page, filter.PageSize);
        var total = await query.CountAsync(cancellationToken);
        var page = await LeaveQueries.Project(db, query.OrderByDescending(a => a.SubmittedAtUtc).ThenByDescending(a => a.Id).Skip(paging.Skip).Take(paging.SafePageSize))
            .ToListAsync(cancellationToken);
        var items = page.OrderByDescending(a => a.SubmittedAtUtc).ThenByDescending(a => a.Id).ToList();
        return new PagedResult<LeaveApplicationListItem>(items, paging.SafePage, paging.SafePageSize, total);
    }

    public async Task<Result<LeaveApprovalSummaryDto>> GetSummaryAsync(CancellationToken cancellationToken = default)
    {
        var perms = await access.PermissionsAsync(cancellationToken);
        var tiers = LeaveRouting.DecidableTiers(perms);
        if (!perms.Contains(P.Leave.ViewAll) && tiers.Count == 0)
        {
            return LeaveErrors.Forbidden;
        }

        var query = db.LeaveApplications.AsNoTracking();
        if (!perms.Contains(P.Leave.ViewAll))
        {
            query = query.Where(a => tiers.Contains(a.RouteTier));
        }

        var counts = await query.GroupBy(a => a.Status).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);
        var today = access.Today;
        var onLeaveToday = await query.Where(a => a.Status == LeaveStatus.Approved && a.StartDate <= today && a.EndDate >= today)
            .Select(a => a.EmployeeId).Distinct().CountAsync(cancellationToken);
        var upcoming = await query.CountAsync(a => a.Status == LeaveStatus.Approved && a.StartDate > today, cancellationToken);
        var me = access.EmployeeId;
        var myUser = access.UserId;
        var pendingForMe = tiers.Count == 0 ? 0 : await db.LeaveApplications.AsNoTracking()
            .CountAsync(a => a.Status == LeaveStatus.Pending && tiers.Contains(a.RouteTier) && a.EmployeeId != me && a.ApplicantUserId != myUser, cancellationToken);

        return new LeaveApprovalSummaryDto(counts.Values.Sum(), counts.GetValueOrDefault(LeaveStatus.Pending), counts.GetValueOrDefault(LeaveStatus.Approved),
            counts.GetValueOrDefault(LeaveStatus.Rejected), counts.GetValueOrDefault(LeaveStatus.Cancelled), onLeaveToday, upcoming, pendingForMe);
    }

    public Task<Result> ApproveAsync(LeaveDecisionInput input, CancellationToken cancellationToken = default) =>
        DecideAsync(input, requiredPermission: null, LeaveApprovalActionType.Approved, async (a, employee, type, me, ct) =>
        {
            a.Approve(me, access.EmployeeId, input.Remarks, access.NowUtc);
            return await DeductAsync(a, employee, type, releaseReservation: true, ct);
        }, cancellationToken);

    public Task<Result> RejectAsync(LeaveDecisionInput input, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(input.Remarks))
        {
            return Task.FromResult<Result>(LeaveErrors.RemarksRequired);
        }

        return DecideAsync(input, requiredPermission: null, LeaveApprovalActionType.Rejected, async (a, employee, type, me, ct) =>
        {
            a.Reject(me, access.EmployeeId, input.Remarks, access.NowUtc);
            await ReleaseAsync(a, employee, type, ct);
            return null;
        }, cancellationToken);
    }

    public Task<Result> CancelApprovedAsync(LeaveDecisionInput input, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(input.Remarks))
        {
            return Task.FromResult<Result>(LeaveErrors.RemarksRequired);
        }

        return DecideAsync(input, P.Leave.CancelApproved, LeaveApprovalActionType.Cancelled, async (a, employee, type, me, ct) =>
        {
            a.CancelApproved(me, access.EmployeeId, input.Remarks, access.NowUtc);
            if (type.TracksBalance && await ledger.IsDeductedAsync(a.Id, ct))
            {
                var balance = await ledger.GetOrCreateAsync(employee, type, a.Year, ct);
                db.LeaveBalanceTransactions.Add(balance.Record(LeaveBalanceTransactionType.Restore, a.ChargeableDays, a.Id,
                    "Restored: " + a.ApplicationNumber + " cancelled", me, access.NowUtc));
            }

            return null;
        }, cancellationToken);
    }

    public Task<Result> OverrideRejectedAsync(LeaveDecisionInput input, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(input.Remarks))
        {
            return Task.FromResult<Result>(LeaveErrors.RemarksRequired);
        }

        return DecideAsync(input, P.Leave.Override, LeaveApprovalActionType.Overridden, async (a, employee, type, me, ct) =>
        {
            a.OverrideRejectedToApproved(me, access.EmployeeId, input.Remarks, access.NowUtc);
            return await DeductAsync(a, employee, type, releaseReservation: false, ct);
        }, cancellationToken);
    }

    public Task<Result> RerouteAsync(LeaveDecisionInput input, LeaveRouteTier tier, CancellationToken cancellationToken = default) =>
        DecideAsync(input, P.Leave.Override, LeaveApprovalActionType.Rerouted, (a, _, _, _, _) =>
        {
            a.Reroute(tier);
            return Task.FromResult<Error?>(null);
        }, cancellationToken);

    // ------------------------------------------------------------------ core

    private delegate Task<Error?> DecisionStep(LeaveApplication application, Employee employee, LeaveType type, int deciderUserId, CancellationToken cancellationToken);

    /// <summary>
    /// Loads and authorizes, then runs <paramref name="step"/> in a transaction. With no <paramref name="requiredPermission"/> the caller
    /// must be able to decide the application's tier (Approve/Reject).
    /// </summary>
    private async Task<Result> DecideAsync(LeaveDecisionInput input, string? requiredPermission, LeaveApprovalActionType action, DecisionStep step,
        CancellationToken cancellationToken)
    {
        if (access.UserId is not { } me)
        {
            return CommonErrors.NotAuthenticated;
        }

        if (input.Remarks is { Length: > LeaveApplication.RemarksMaxLength })
        {
            return LeaveErrors.Rule($"Remarks can be at most {LeaveApplication.RemarksMaxLength} characters.");
        }

        var application = await db.LeaveApplications.Include(a => a.Days).FirstOrDefaultAsync(a => a.Id == input.ApplicationId, cancellationToken);
        if (application is null)
        {
            return CommonErrors.NotFound(nameof(LeaveApplication), input.ApplicationId);
        }

        var perms = await access.PermissionsAsync(cancellationToken);
        if (requiredPermission is null ? !LeaveRouting.CanDecide(application.RouteTier, perms) : !perms.Contains(requiredPermission))
        {
            return requiredPermission is null && (perms.Contains(P.Leave.ApproveStandard) || perms.Contains(P.Leave.ApproveEscalated))
                ? LeaveErrors.CannotDecideTier
                : LeaveErrors.Forbidden;
        }

        if (action != LeaveApprovalActionType.Rerouted
            && (application.EmployeeId == access.EmployeeId || (application.ApplicantUserId.HasValue && application.ApplicantUserId == me)))
        {
            return LeaveErrors.SelfDecision;
        }

        if (input.RowVersion is { Length: > 0 } && db is DbContext ctx)
        {
            ctx.Entry(application).Property(x => x.RowVersion).OriginalValue = input.RowVersion;
        }

        var employee = await db.Employees.IgnoreQueryFilters().FirstAsync(e => e.Id == application.EmployeeId, cancellationToken);
        var type = await db.LeaveTypes.IgnoreQueryFilters().FirstAsync(t => t.Id == application.LeaveTypeId, cancellationToken);
        try
        {
            var result = await db.ExecuteInTransactionAsync<Result>(async ct =>
            {
                var from = application.Status;
                if (await step(application, employee, type, me, ct) is { } failure)
                {
                    return failure;
                }

                db.LeaveApprovalActions.Add(new LeaveApprovalAction(application.Id, action, from, application.Status, me, access.EmployeeId, access.UserName,
                    action == LeaveApprovalActionType.Rerouted ? $"Re-routed to {application.RouteTier}. {input.Remarks}".Trim() : input.Remarks,
                    access.NowUtc, access.IpAddress));
                audit.Add("Leave." + action, nameof(LeaveApplication), application.Id.ToString(CultureInfo.InvariantCulture),
                    new { Status = from }, new { application.Status, application.RouteTier, input.Remarks });
                await NotifyAsync(application, action, ct);
                await db.SaveChangesAsync(ct);
                return Result.Success();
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
        catch (DbUpdateConcurrencyException)
        {
            ClearTracker();
            return LeaveErrors.AlreadyDecided;
        }
        catch (DbUpdateException ex)
        {
            ClearTracker();
            return LeaveApplicationService.IsSlotConflict(ex) ? LeaveErrors.Overlap : LeaveErrors.AlreadyDecided;
        }
    }

    /// <summary>Approval: release the reservation (if any) and deduct. Without a reservation the balance is checked again.</summary>
    private async Task<Error?> DeductAsync(LeaveApplication a, Employee employee, LeaveType type, bool releaseReservation, CancellationToken cancellationToken)
    {
        if (!type.TracksBalance)
        {
            return null;
        }

        var balance = await ledger.GetOrCreateAsync(employee, type, a.Year, cancellationToken);
        var reserved = releaseReservation && await ledger.HasOpenReservationAsync(a.Id, cancellationToken);
        if (reserved)
        {
            db.LeaveBalanceTransactions.Add(balance.Record(LeaveBalanceTransactionType.ReleaseReserve, a.ChargeableDays, a.Id,
                "Released on approval of " + a.ApplicationNumber, access.UserId, access.NowUtc));
        }
        else if (!type.AllowNegativeBalance && balance.Remaining < a.ChargeableDays)
        {
            return LeaveErrors.InsufficientBalance(balance.Remaining, a.ChargeableDays);
        }

        db.LeaveBalanceTransactions.Add(balance.Record(LeaveBalanceTransactionType.Deduct, a.ChargeableDays, a.Id,
            "Approved: " + a.ApplicationNumber, access.UserId, access.NowUtc));
        return null;
    }

    private async Task ReleaseAsync(LeaveApplication a, Employee employee, LeaveType type, CancellationToken cancellationToken)
    {
        if (type.TracksBalance && await ledger.HasOpenReservationAsync(a.Id, cancellationToken))
        {
            var balance = await ledger.GetOrCreateAsync(employee, type, a.Year, cancellationToken);
            db.LeaveBalanceTransactions.Add(balance.Record(LeaveBalanceTransactionType.ReleaseReserve, a.ChargeableDays, a.Id,
                "Released: " + a.ApplicationNumber + " " + a.Status.ToString().ToLowerInvariant(), access.UserId, access.NowUtc));
        }
    }

    /// <summary>Tells the applicant about the decision. The text never includes the reason or attachments.</summary>
    private async Task NotifyAsync(LeaveApplication a, LeaveApprovalActionType action, CancellationToken cancellationToken)
    {
        if (a.ApplicantUserId is not { } applicant || action == LeaveApprovalActionType.Rerouted)
        {
            return;
        }

        var verb = a.Status switch
        {
            LeaveStatus.Approved => "approved",
            LeaveStatus.Rejected => "rejected",
            LeaveStatus.Cancelled => "cancelled",
            _ => "updated",
        };
        await notifications.EnqueueAsync([new NotificationRequest(applicant, NotificationCategory.Leave, $"Leave application {verb}",
            $"{a.ApplicationNumber} for {LeaveQueries.Range(a)} was {verb}.", "/Leave/History",
            string.Create(CultureInfo.InvariantCulture, $"leave:{a.ApplicationNumber}:{verb}:{a.DecidedAtUtc?.Ticks ?? a.CancelledAtUtc?.Ticks}"))], cancellationToken);
    }

    private void ClearTracker()
    {
        if (db is DbContext ctx)
        {
            ctx.ChangeTracker.Clear();
        }
    }
}
