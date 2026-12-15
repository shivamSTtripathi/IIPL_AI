using System.Text.Json;
using IIPL.Application.Abstractions;
using IIPL.Application.Authorization;
using IIPL.Application.Common;
using IIPL.Application.ProjectReports;
using IIPL.Domain.Communication;
using IIPL.Domain.Organization;
using IIPL.Shared.Paging;
using IIPL.Shared.Results;
using IIPL.Shared.Time;
using Microsoft.EntityFrameworkCore;
using K = IIPL.Application.ProjectReports.ReportValueKind;

namespace IIPL.Application.Communication;

public interface ICommunicationMonitoringService
{
    Task<Result<MonitoringDashboardDto>> GetDashboardAsync(CancellationToken cancellationToken = default);
    Task<Result<PagedResult<MonitoringConversationDto>>> ListConversationsAsync(MonitoringFilter filter, CancellationToken cancellationToken = default);
    Task<Result<MonitoringInspectionDto>> InspectConversationAsync(int conversationId, DateOnly? from, DateOnly? to, string? search, CancellationToken cancellationToken = default);
    Task<Result<PagedResult<MessageSearchResultDto>>> SearchMessagesAsync(MonitoringFilter filter, CancellationToken cancellationToken = default);
    Task<Result<AttachmentDownloadDto>> GetAttachmentForMonitoringAsync(long attachmentId, CancellationToken cancellationToken = default);
    Task<Result<PagedResult<MonitoringReportDto>>> ListReportsAsync(MessageReportStatus? status, int page = 1, int pageSize = 25, CancellationToken cancellationToken = default);
    Task<Result> ReviewReportAsync(int reportId, ReviewReportRequest request, CancellationToken cancellationToken = default);
    Task<Result<ReportTable>> BuildExportTableAsync(MonitoringFilter filter, CancellationToken cancellationToken = default);
    Task<Result<PagedResult<CommunicationAuditDto>>> ListAuditLogsAsync(CommunicationAuditFilter filter, CancellationToken cancellationToken = default);
}

public sealed class CommunicationMonitoringService(
    IApplicationDbContext db,
    ICurrentUser currentUser,
    IPermissionService permissions,
    IAuditService systemAudit,
    TimeProvider clock) : ICommunicationMonitoringService
{
    private sealed record MonitoringScope(int UserId, string UserName, bool CanViewAll, int? DepartmentId);

    private async Task<Result<MonitoringScope>> ResolveMonitoringScopeAsync(CancellationToken ct, string? extraPermission = null)
    {
        if (currentUser.UserId is not { } userId)
        {
            return CommonErrors.NotAuthenticated;
        }

        var perms = await permissions.GetPermissionsAsync(userId, ct);
        if (extraPermission is not null && !perms.Contains(extraPermission))
        {
            return Error.Forbidden("Monitoring.PermissionDenied", $"Permission '{extraPermission}' is required.");
        }

        var canAll = perms.Contains(Permissions.Teams.ViewAllConversations);
        var canDept = perms.Contains(Permissions.Teams.ViewDepartmentConversations);
        if (!canAll && !canDept)
        {
            return Error.Forbidden("Monitoring.AccessDenied", "You do not have permission to monitor company communications.");
        }

        int? deptId = null;
        if (!canAll && currentUser.EmployeeId is { } eid)
        {
            deptId = await db.Employees.AsNoTracking()
                .Where(e => e.Id == eid)
                .Select(e => (int?)e.DepartmentId)
                .FirstOrDefaultAsync(ct);
        }

        if (!canAll && !deptId.HasValue)
        {
            return Error.Forbidden("Monitoring.NoDepartmentScope", "Department-scoped monitoring requires an employee department.");
        }

        return new MonitoringScope(userId, currentUser.UserName ?? "user", canAll, deptId);
    }

    private async Task RecordAuditAsync(
        MonitoringScope scope,
        string action,
        int? conversationId = null,
        long? messageId = null,
        long? attachmentId = null,
        object? details = null,
        CancellationToken ct = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var json = details is null ? null : JsonSerializer.Serialize(details);
        db.CommunicationAuditLogs.Add(new CommunicationAuditLog(
            now,
            scope.UserId,
            scope.UserName,
            action,
            conversationId,
            messageId,
            attachmentId,
            json,
            currentUser.IpAddress,
            currentUser.UserAgent,
            currentUser.CorrelationId));
        systemAudit.Add(action, "Communication", (conversationId ?? (int?)messageId ?? (int?)attachmentId)?.ToString(System.Globalization.CultureInfo.InvariantCulture), newValues: details);
        await db.SaveChangesAsync(ct);
    }

    private async Task<IQueryable<ChatConversation>> ScopedConversationsQueryAsync(MonitoringScope scope, CancellationToken ct)
    {
        var query = db.ChatConversations.AsNoTracking();
        if (!scope.CanViewAll && scope.DepartmentId is { } deptId)
        {
            var convIds = await db.ChatConversationMembers.AsNoTracking()
                .Where(m => m.Employee != null && m.Employee.DepartmentId == deptId)
                .Select(m => m.ConversationId)
                .Distinct()
                .ToListAsync(ct);
            query = query.Where(c => convIds.Contains(c.Id));
        }

        return query;
    }

    public async Task<Result<MonitoringDashboardDto>> GetDashboardAsync(CancellationToken cancellationToken = default)
    {
        var scopeRes = await ResolveMonitoringScopeAsync(cancellationToken);
        if (scopeRes.IsFailure)
        {
            return scopeRes.Error;
        }

        var scope = scopeRes.Value;
        var convQuery = await ScopedConversationsQueryAsync(scope, cancellationToken);
        var scopedConvIds = await convQuery.Select(c => c.Id).ToListAsync(cancellationToken);

        var totalConversations = scopedConvIds.Count;
        var groupConversations = await convQuery.CountAsync(c => c.Type == ConversationType.Group, cancellationToken);
        var activeSince = clock.GetUtcNow().UtcDateTime.AddDays(-7);
        var activeConversations = await convQuery.CountAsync(c => c.LastMessageAtUtc != null && c.LastMessageAtUtc >= activeSince, cancellationToken);
        var totalMessages = await db.ChatMessages.AsNoTracking().CountAsync(m => scopedConvIds.Contains(m.ConversationId), cancellationToken);
        var totalAttachments = await db.ChatMessageAttachments.AsNoTracking().CountAsync(a => scopedConvIds.Contains(a.ConversationId), cancellationToken);
        var openReports = await db.ChatMessageReports.AsNoTracking().CountAsync(r => scopedConvIds.Contains(r.ConversationId) && r.Status == MessageReportStatus.Open, cancellationToken);

        var memberDepts = await db.ChatConversationMembers.AsNoTracking()
            .Where(m => scopedConvIds.Contains(m.ConversationId) && m.Employee != null && m.Employee.Department != null)
            .Select(m => new { m.ConversationId, m.Employee!.DepartmentId, DeptName = m.Employee.Department!.Name })
            .Distinct()
            .ToListAsync(cancellationToken);

        var msgCountByDept = await db.ChatMessages.AsNoTracking()
            .Where(m => scopedConvIds.Contains(m.ConversationId) && m.SenderEmployee != null)
            .GroupBy(m => m.SenderEmployee!.DepartmentId)
            .Select(g => new { DeptId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.DeptId, x => x.Count, cancellationToken);

        var byDept = memberDepts
            .GroupBy(x => new { x.DepartmentId, x.DeptName })
            .Select(g => new DepartmentChatCountDto(
                g.Key.DepartmentId,
                g.Key.DeptName,
                g.Select(x => x.ConversationId).Distinct().Count(),
                msgCountByDept.GetValueOrDefault(g.Key.DepartmentId, 0)))
            .OrderByDescending(d => d.MessageCount)
            .ThenBy(d => d.DepartmentName)
            .ToList();

        return new MonitoringDashboardDto(totalConversations, totalMessages, activeConversations, groupConversations, totalAttachments, openReports, byDept);
    }

    public async Task<Result<PagedResult<MonitoringConversationDto>>> ListConversationsAsync(MonitoringFilter filter, CancellationToken cancellationToken = default)
    {
        var scopeRes = await ResolveMonitoringScopeAsync(cancellationToken);
        if (scopeRes.IsFailure)
        {
            return scopeRes.Error;
        }

        var scope = scopeRes.Value;
        var query = await ScopedConversationsQueryAsync(scope, cancellationToken);

        if (filter.Type is { } convType)
        {
            query = query.Where(c => c.Type == convType);
        }

        if (filter.DepartmentId is { } deptId)
        {
            var deptConvIds = db.ChatConversationMembers.AsNoTracking()
                .Where(m => m.Employee != null && m.Employee.DepartmentId == deptId)
                .Select(m => m.ConversationId);
            query = query.Where(c => deptConvIds.Contains(c.Id));
        }

        if (filter.EmployeeId is { } empId)
        {
            var empConvIds = db.ChatConversationMembers.AsNoTracking()
                .Where(m => m.EmployeeId == empId)
                .Select(m => m.ConversationId);
            query = query.Where(c => empConvIds.Contains(c.Id));
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim();
            var matchMemberConvIds = db.ChatConversationMembers.AsNoTracking()
                .Where(m => m.Employee != null &&
                            (m.Employee.FirstName.Contains(term) ||
                             m.Employee.LastName.Contains(term) ||
                             (m.Employee.FirstName + " " + m.Employee.LastName).Contains(term) ||
                             m.Employee.EmployeeCode.Contains(term)))
                .Select(m => m.ConversationId);
            var matchMsgConvIds = db.ChatMessages.AsNoTracking()
                .Where(m => m.Body.Contains(term))
                .Select(m => m.ConversationId);
            query = query.Where(c => (c.Title != null && c.Title.Contains(term)) || matchMemberConvIds.Contains(c.Id) || matchMsgConvIds.Contains(c.Id));
        }

        if (filter.From is { } fromDate)
        {
            var startUtc = IndiaTime.ToUtc(fromDate, TimeOnly.MinValue);
            query = query.Where(c => c.LastMessageAtUtc != null && c.LastMessageAtUtc >= startUtc);
        }

        if (filter.To is { } toDate)
        {
            var endUtc = IndiaTime.ToUtc(toDate.AddDays(1), TimeOnly.MinValue);
            query = query.Where(c => c.LastMessageAtUtc != null && c.LastMessageAtUtc < endUtc);
        }

        if (filter.FlaggedOnly == true)
        {
            var flaggedConvIds = db.ChatMessages.AsNoTracking().Where(m => m.IsFlagged).Select(m => m.ConversationId);
            query = query.Where(c => flaggedConvIds.Contains(c.Id));
        }

        var page = Math.Max(1, filter.Page);
        var pageSize = Math.Clamp(filter.PageSize, 1, 100);
        var total = await query.CountAsync(cancellationToken);

        var rows = await query
            .OrderByDescending(c => c.LastMessageAtUtc ?? c.CreatedAtUtc)
            .ThenByDescending(c => c.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var dtos = await HydrateMonitoringConversationsAsync(rows, cancellationToken);
        return new PagedResult<MonitoringConversationDto>(dtos, total, page, pageSize);
    }

    public async Task<Result<MonitoringInspectionDto>> InspectConversationAsync(
        int conversationId,
        DateOnly? from,
        DateOnly? to,
        string? search,
        CancellationToken cancellationToken = default)
    {
        var scopeRes = await ResolveMonitoringScopeAsync(cancellationToken);
        if (scopeRes.IsFailure)
        {
            return scopeRes.Error;
        }

        var scope = scopeRes.Value;
        var conv = await (await ScopedConversationsQueryAsync(scope, cancellationToken))
            .FirstOrDefaultAsync(c => c.Id == conversationId, cancellationToken);
        if (conv is null)
        {
            return CommonErrors.NotFound("Conversation", conversationId);
        }

        var summary = (await HydrateMonitoringConversationsAsync([conv], cancellationToken))[0];

        var membersRaw = await db.ChatConversationMembers.AsNoTracking()
            .Where(m => m.ConversationId == conversationId)
            .Join(db.Employees.AsNoTracking(), m => m.EmployeeId, e => e.Id, (m, e) => new
            {
                m.EmployeeId,
                e.EmployeeCode,
                FullName = (e.FirstName + " " + e.LastName).Trim(),
                DepartmentName = e.Department != null ? e.Department.Name : "",
                DesignationName = e.Designation != null ? e.Designation.Name : "",
                m.Role,
                m.JoinedAtUtc,
            })
            .ToListAsync(cancellationToken);

        var members = membersRaw
            .GroupBy(m => m.EmployeeId)
            .Select(g => g.First())
            .Select(m => new ConversationMemberDto(m.EmployeeId, m.EmployeeCode, m.FullName, m.DepartmentName, m.DesignationName, m.Role, PresenceStatus.Offline, null, m.JoinedAtUtc))
            .ToList();

        var msgQuery = db.ChatMessages.AsNoTracking().IgnoreQueryFilters().Where(m => m.ConversationId == conversationId);
        if (from is { } fromDate)
        {
            msgQuery = msgQuery.Where(m => m.CreatedAtUtc >= IndiaTime.ToUtc(fromDate, TimeOnly.MinValue));
        }

        if (to is { } toDate)
        {
            msgQuery = msgQuery.Where(m => m.CreatedAtUtc < IndiaTime.ToUtc(toDate.AddDays(1), TimeOnly.MinValue));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            msgQuery = msgQuery.Where(m => m.Body.Contains(term));
        }

        var messages = await msgQuery.OrderBy(m => m.Id).Take(300).ToListAsync(cancellationToken);
        var msgDtos = await HydrateMonitoringMessagesAsync(messages, cancellationToken);

        var attRaw = await db.ChatMessageAttachments.AsNoTracking().IgnoreQueryFilters()
            .Where(a => a.ConversationId == conversationId)
            .OrderByDescending(a => a.CreatedAtUtc)
            .Select(a => new
            {
                a.Id,
                a.OriginalFileName,
                a.ContentType,
                a.FileExtension,
                a.FileSizeBytes,
                a.UploadedByEmployeeId,
                UploadedByName = a.UploadedByEmployee != null ? (a.UploadedByEmployee.FirstName + " " + a.UploadedByEmployee.LastName).Trim() : "Employee",
                a.CreatedAtUtc,
            })
            .ToListAsync(cancellationToken);

        var attachments = attRaw.Select(a => new ChatAttachmentDto(
            a.Id, a.OriginalFileName, a.ContentType, a.FileExtension, a.FileSizeBytes,
            a.UploadedByEmployeeId, a.UploadedByName, a.CreatedAtUtc, FileSignatureValidator.CanPreview(a.FileExtension))).ToList();

        await RecordAuditAsync(scope, "Communication.InspectConversation", conversationId, details: new { from, to, search, messageCount = msgDtos.Count }, ct: cancellationToken);
        return new MonitoringInspectionDto(summary, members, msgDtos, attachments);
    }

    public async Task<Result<PagedResult<MessageSearchResultDto>>> SearchMessagesAsync(MonitoringFilter filter, CancellationToken cancellationToken = default)
    {
        var scopeRes = await ResolveMonitoringScopeAsync(cancellationToken);
        if (scopeRes.IsFailure)
        {
            return scopeRes.Error;
        }

        var scope = scopeRes.Value;
        var scopedConvIds = await (await ScopedConversationsQueryAsync(scope, cancellationToken)).Select(c => c.Id).ToListAsync(cancellationToken);

        var msgQuery = db.ChatMessages.AsNoTracking().Where(m => scopedConvIds.Contains(m.ConversationId));
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim();
            msgQuery = msgQuery.Where(m => m.Body.Contains(term));
        }

        if (filter.EmployeeId is { } empId)
        {
            msgQuery = msgQuery.Where(m => m.SenderEmployeeId == empId);
        }

        if (filter.DepartmentId is { } deptId)
        {
            msgQuery = msgQuery.Where(m => m.SenderEmployee != null && m.SenderEmployee.DepartmentId == deptId);
        }

        if (filter.From is { } fromDate)
        {
            msgQuery = msgQuery.Where(m => m.CreatedAtUtc >= IndiaTime.ToUtc(fromDate, TimeOnly.MinValue));
        }

        if (filter.To is { } toDate)
        {
            msgQuery = msgQuery.Where(m => m.CreatedAtUtc < IndiaTime.ToUtc(toDate.AddDays(1), TimeOnly.MinValue));
        }

        if (filter.FlaggedOnly == true)
        {
            msgQuery = msgQuery.Where(m => m.IsFlagged);
        }

        var page = Math.Max(1, filter.Page);
        var pageSize = Math.Clamp(filter.PageSize, 1, 100);
        var total = await msgQuery.CountAsync(cancellationToken);

        var rows = await msgQuery
            .OrderByDescending(m => m.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(m => new
            {
                m.Id,
                m.ConversationId,
                ConversationType = m.Conversation != null ? m.Conversation.Type : ConversationType.Direct,
                ConversationTitle = m.Conversation != null ? m.Conversation.Title : null,
                m.SenderEmployeeId,
                SenderName = m.SenderEmployee != null ? (m.SenderEmployee.FirstName + " " + m.SenderEmployee.LastName).Trim() : "Employee",
                m.Body,
                m.CreatedAtUtc,
            })
            .ToListAsync(cancellationToken);

        var items = rows.Select(r => new MessageSearchResultDto(
            r.Id, r.ConversationId, r.ConversationTitle ?? $"Conversation #{r.ConversationId}", r.ConversationType,
            r.SenderEmployeeId, r.SenderName, r.Body, r.CreatedAtUtc)).ToList();

        await RecordAuditAsync(scope, "Communication.SearchMessages", details: new { filter.Search, filter.DepartmentId, filter.EmployeeId, filter.From, filter.To, resultCount = items.Count }, ct: cancellationToken);
        return new PagedResult<MessageSearchResultDto>(items, total, page, pageSize);
    }

    public async Task<Result<AttachmentDownloadDto>> GetAttachmentForMonitoringAsync(long attachmentId, CancellationToken cancellationToken = default)
    {
        var scopeRes = await ResolveMonitoringScopeAsync(cancellationToken, Permissions.Teams.ViewConversationAttachments);
        if (scopeRes.IsFailure)
        {
            return scopeRes.Error;
        }

        var scope = scopeRes.Value;
        var att = await db.ChatMessageAttachments.AsNoTracking().IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.Id == attachmentId, cancellationToken);
        if (att is null)
        {
            return CommonErrors.NotFound("Attachment", attachmentId);
        }

        var inScope = await (await ScopedConversationsQueryAsync(scope, cancellationToken))
            .AnyAsync(c => c.Id == att.ConversationId, cancellationToken);
        if (!inScope)
        {
            return CommonErrors.OutOfScope;
        }

        await RecordAuditAsync(scope, "Communication.InspectAttachment", att.ConversationId, att.MessageId, att.Id, new { att.OriginalFileName }, cancellationToken);

        return new AttachmentDownloadDto(
            att.StorageKey, att.OriginalFileName, att.ContentType, att.FileSizeBytes,
            att.ConversationId, FileSignatureValidator.CanPreview(att.FileExtension));
    }

    public async Task<Result<PagedResult<MonitoringReportDto>>> ListReportsAsync(MessageReportStatus? status, int page = 1, int pageSize = 25, CancellationToken cancellationToken = default)
    {
        var scopeRes = await ResolveMonitoringScopeAsync(cancellationToken);
        if (scopeRes.IsFailure)
        {
            return scopeRes.Error;
        }

        var scope = scopeRes.Value;
        var scopedConvIds = await (await ScopedConversationsQueryAsync(scope, cancellationToken)).Select(c => c.Id).ToListAsync(cancellationToken);

        var query = db.ChatMessageReports.AsNoTracking().Where(r => scopedConvIds.Contains(r.ConversationId));
        if (status is { } st)
        {
            query = query.Where(r => r.Status == st);
        }

        var p = Math.Max(1, page);
        var ps = Math.Clamp(pageSize, 1, 100);
        var total = await query.CountAsync(cancellationToken);

        var rows = await query
            .OrderBy(r => r.Status)
            .ThenByDescending(r => r.CreatedAtUtc)
            .Skip((p - 1) * ps)
            .Take(ps)
            .Select(r => new
            {
                r.Id,
                r.MessageId,
                r.ConversationId,
                ConvTitle = r.Conversation != null ? r.Conversation.Title : null,
                SenderId = r.Message != null ? r.Message.SenderEmployeeId : 0,
                SenderName = r.Message != null && r.Message.SenderEmployee != null ? (r.Message.SenderEmployee.FirstName + " " + r.Message.SenderEmployee.LastName).Trim() : "Employee",
                MsgBody = r.Message != null ? r.Message.Body : string.Empty,
                MsgDate = r.Message != null ? r.Message.CreatedAtUtc : r.CreatedAtUtc,
                r.ReportedByEmployeeId,
                ReporterName = r.ReportedByEmployee != null ? (r.ReportedByEmployee.FirstName + " " + r.ReportedByEmployee.LastName).Trim() : "Employee",
                r.Reason,
                r.Status,
                r.ReviewedByUserId,
                r.ReviewedAtUtc,
                r.ReviewNotes,
                r.CreatedAtUtc,
            })
            .ToListAsync(cancellationToken);

        var items = rows.Select(r => new MonitoringReportDto(
            r.Id, r.MessageId, r.ConversationId, r.ConvTitle ?? $"Conversation #{r.ConversationId}",
            r.SenderId, r.SenderName, r.MsgBody, r.MsgDate, r.ReportedByEmployeeId, r.ReporterName,
            r.Reason, r.Status, r.ReviewedByUserId, r.ReviewedAtUtc, r.ReviewNotes, r.CreatedAtUtc)).ToList();

        return new PagedResult<MonitoringReportDto>(items, total, p, ps);
    }

    public async Task<Result> ReviewReportAsync(int reportId, ReviewReportRequest request, CancellationToken cancellationToken = default)
    {
        var scopeRes = await ResolveMonitoringScopeAsync(cancellationToken);
        if (scopeRes.IsFailure)
        {
            return scopeRes.Error;
        }

        var scope = scopeRes.Value;
        var report = await db.ChatMessageReports.FirstOrDefaultAsync(r => r.Id == reportId, cancellationToken);
        if (report is null)
        {
            return CommonErrors.NotFound("Report", reportId);
        }

        var inScope = await (await ScopedConversationsQueryAsync(scope, cancellationToken))
            .AnyAsync(c => c.Id == report.ConversationId, cancellationToken);
        if (!inScope)
        {
            return CommonErrors.OutOfScope;
        }

        if (request.Status == MessageReportStatus.Open)
        {
            return Error.Validation("Monitoring.InvalidReportStatus", "Select Reviewed or Dismissed.");
        }

        report.Review(scope.UserId, request.Status, request.ReviewNotes, clock.GetUtcNow().UtcDateTime);
        if (request.Status == MessageReportStatus.Dismissed)
        {
            var hasOtherOpen = await db.ChatMessageReports.AnyAsync(r => r.MessageId == report.MessageId && r.Id != report.Id && r.Status == MessageReportStatus.Open, cancellationToken);
            if (!hasOtherOpen)
            {
                var msg = await db.ChatMessages.FirstOrDefaultAsync(m => m.Id == report.MessageId, cancellationToken);
                msg?.MarkFlagged(false);
            }
        }

        await RecordAuditAsync(scope, "Communication.ReviewReport", report.ConversationId, report.MessageId, details: new { reportId, request.Status, request.ReviewNotes }, ct: cancellationToken);
        return Result.Success();
    }

    public async Task<Result<ReportTable>> BuildExportTableAsync(MonitoringFilter filter, CancellationToken cancellationToken = default)
    {
        var scopeRes = await ResolveMonitoringScopeAsync(cancellationToken, Permissions.Teams.ExportCommunicationRecords);
        if (scopeRes.IsFailure)
        {
            return scopeRes.Error;
        }

        var scope = scopeRes.Value;
        var scopedConvIds = await (await ScopedConversationsQueryAsync(scope, cancellationToken)).Select(c => c.Id).ToListAsync(cancellationToken);

        var msgQuery = db.ChatMessages.AsNoTracking().Where(m => scopedConvIds.Contains(m.ConversationId));
        if (filter.DepartmentId is { } deptId)
        {
            msgQuery = msgQuery.Where(m => m.SenderEmployee != null && m.SenderEmployee.DepartmentId == deptId);
        }

        if (filter.EmployeeId is { } empId)
        {
            msgQuery = msgQuery.Where(m => m.SenderEmployeeId == empId);
        }

        if (filter.From is { } fromDate)
        {
            msgQuery = msgQuery.Where(m => m.CreatedAtUtc >= IndiaTime.ToUtc(fromDate, TimeOnly.MinValue));
        }

        if (filter.To is { } toDate)
        {
            msgQuery = msgQuery.Where(m => m.CreatedAtUtc < IndiaTime.ToUtc(toDate.AddDays(1), TimeOnly.MinValue));
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim();
            msgQuery = msgQuery.Where(m => m.Body.Contains(term));
        }

        if (filter.FlaggedOnly == true)
        {
            msgQuery = msgQuery.Where(m => m.IsFlagged);
        }

        var rows = await msgQuery
            .OrderByDescending(m => m.Id)
            .Take(2000)
            .Select(m => new
            {
                m.Id,
                m.ConversationId,
                ConversationType = m.Conversation != null ? m.Conversation.Type.ToString() : "Direct",
                ConversationTitle = m.Conversation != null ? m.Conversation.Title : null,
                SenderCode = m.SenderEmployee != null ? m.SenderEmployee.EmployeeCode : "",
                SenderName = m.SenderEmployee != null ? (m.SenderEmployee.FirstName + " " + m.SenderEmployee.LastName).Trim() : "Employee",
                Department = m.SenderEmployee != null && m.SenderEmployee.Department != null ? m.SenderEmployee.Department.Name : "",
                MessageType = m.MessageType.ToString(),
                m.Body,
                m.IsFlagged,
                m.CreatedAtUtc,
            })
            .ToListAsync(cancellationToken);

        await RecordAuditAsync(scope, "Communication.ExportRecords", details: new { filter.DepartmentId, filter.EmployeeId, filter.From, filter.To, filter.Search, rowCount = rows.Count }, ct: cancellationToken);

        var columns = new List<ReportColumn>
        {
            new("Message ID", K.Count),
            new("Conversation"),
            new("Type"),
            new("Sender Code"),
            new("Sender Name"),
            new("Department"),
            new("Message Type"),
            new("Content"),
            new("Flagged", K.YesNo),
            new("Sent (IST)"),
        };

        var dataRows = rows.Select(r => (IReadOnlyList<object?>)[
            (int)Math.Min(r.Id, int.MaxValue),
            r.ConversationTitle ?? $"Direct #{r.ConversationId}",
            r.ConversationType,
            r.SenderCode,
            r.SenderName,
            r.Department,
            r.MessageType,
            r.Body,
            r.IsFlagged,
            IndiaTime.Format(r.CreatedAtUtc, "dd-MMM-yyyy hh:mm tt"),
        ]).ToList();

        return new ReportTable(
            "IIPL Teams Communication Records",
            "Authorized compliance export of internal communication records.",
            [$"Exported by {scope.UserName}", $"Scope: {(scope.CanViewAll ? "Organization" : "Department")}"],
            columns,
            dataRows,
            ["Every communication export is recorded in the immutable Communication Audit Log."],
            clock.GetUtcNow().UtcDateTime);
    }

    public async Task<Result<PagedResult<CommunicationAuditDto>>> ListAuditLogsAsync(CommunicationAuditFilter filter, CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not { } userId)
        {
            return CommonErrors.NotAuthenticated;
        }

        if (!await permissions.HasPermissionAsync(userId, Permissions.Teams.ViewCommunicationAuditLogs, cancellationToken))
        {
            return Error.Forbidden("Monitoring.AuditDenied", "Permission 'Teams.ViewCommunicationAuditLogs' is required.");
        }

        var query = db.CommunicationAuditLogs.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(filter.Action))
        {
            var act = filter.Action.Trim();
            query = query.Where(a => a.Action.Contains(act));
        }

        if (!string.IsNullOrWhiteSpace(filter.ActorUserName))
        {
            var actor = filter.ActorUserName.Trim();
            query = query.Where(a => a.ActorUserName.Contains(actor));
        }

        if (filter.ConversationId is { } cid)
        {
            query = query.Where(a => a.TargetConversationId == cid);
        }

        if (filter.From is { } fromDate)
        {
            query = query.Where(a => a.OccurredAtUtc >= IndiaTime.ToUtc(fromDate, TimeOnly.MinValue));
        }

        if (filter.To is { } toDate)
        {
            query = query.Where(a => a.OccurredAtUtc < IndiaTime.ToUtc(toDate.AddDays(1), TimeOnly.MinValue));
        }

        var page = Math.Max(1, filter.Page);
        var pageSize = Math.Clamp(filter.PageSize, 1, 100);
        var total = await query.CountAsync(cancellationToken);

        var items = await query
            .OrderByDescending(a => a.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(a => new CommunicationAuditDto(
                a.Id, a.OccurredAtUtc, a.ActorUserId, a.ActorUserName, a.Action,
                a.TargetConversationId, a.TargetMessageId, a.TargetAttachmentId, a.DetailsJson, a.IpAddress))
            .ToListAsync(cancellationToken);

        return new PagedResult<CommunicationAuditDto>(items, total, page, pageSize);
    }

    private async Task<List<MonitoringConversationDto>> HydrateMonitoringConversationsAsync(List<ChatConversation> convs, CancellationToken ct)
    {
        if (convs.Count == 0)
        {
            return [];
        }

        var convIds = convs.Select(c => c.Id).ToList();
        var members = await db.ChatConversationMembers.AsNoTracking()
            .Where(m => convIds.Contains(m.ConversationId) && m.Employee != null)
            .Select(m => new
            {
                m.ConversationId,
                m.EmployeeId,
                Name = (m.Employee!.FirstName + " " + m.Employee.LastName).Trim(),
                Dept = m.Employee.Department != null ? m.Employee.Department.Name : "",
            })
            .ToListAsync(ct);

        var msgCounts = await db.ChatMessages.AsNoTracking()
            .Where(m => convIds.Contains(m.ConversationId))
            .GroupBy(m => m.ConversationId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        var attCounts = await db.ChatMessageAttachments.AsNoTracking()
            .Where(a => convIds.Contains(a.ConversationId))
            .GroupBy(a => a.ConversationId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        var reportCounts = await db.ChatMessageReports.AsNoTracking()
            .Where(r => convIds.Contains(r.ConversationId) && r.Status == MessageReportStatus.Open)
            .GroupBy(r => r.ConversationId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        var membersByConv = members.GroupBy(m => m.ConversationId).ToDictionary(g => g.Key, g => g.ToList());

        return convs.Select(c =>
        {
            var mList = membersByConv.GetValueOrDefault(c.Id, []);
            var names = mList.Select(x => x.Name).Distinct().ToList();
            var depts = mList.Select(x => x.Dept).Where(d => !string.IsNullOrEmpty(d)).Distinct().ToList();
            var title = c.Type == ConversationType.Group
                ? (c.Title ?? "Group")
                : (names.Count > 0 ? string.Join(" ↔ ", names) : $"Direct #{c.Id}");

            return new MonitoringConversationDto(
                c.Id, c.Type, title, c.Description, names.Count,
                msgCounts.GetValueOrDefault(c.Id, 0),
                attCounts.GetValueOrDefault(c.Id, 0),
                reportCounts.GetValueOrDefault(c.Id, 0),
                c.LastMessageAtUtc, c.LastMessagePreview, names, depts);
        }).ToList();
    }

    private async Task<List<ChatMessageDto>> HydrateMonitoringMessagesAsync(List<ChatMessage> messages, CancellationToken ct)
    {
        if (messages.Count == 0)
        {
            return [];
        }

        var msgIds = messages.Select(m => m.Id).ToList();
        var senderIds = messages.Select(m => m.SenderEmployeeId).Distinct().ToList();

        var employees = await db.Employees.AsNoTracking()
            .Where(e => senderIds.Contains(e.Id))
            .Select(e => new { e.Id, e.EmployeeCode, Name = (e.FirstName + " " + e.LastName).Trim() })
            .ToDictionaryAsync(e => e.Id, ct);

        var attachments = await db.ChatMessageAttachments.AsNoTracking().IgnoreQueryFilters()
            .Where(a => msgIds.Contains(a.MessageId))
            .Select(a => new
            {
                a.Id,
                a.MessageId,
                a.OriginalFileName,
                a.ContentType,
                a.FileExtension,
                a.FileSizeBytes,
                a.UploadedByEmployeeId,
                UploadedByName = a.UploadedByEmployee != null ? (a.UploadedByEmployee.FirstName + " " + a.UploadedByEmployee.LastName).Trim() : "Employee",
                a.CreatedAtUtc,
            })
            .ToListAsync(ct);

        var attByMsg = attachments.GroupBy(a => a.MessageId).ToDictionary(
            g => g.Key,
            g => (IReadOnlyList<ChatAttachmentDto>)g.Select(a => new ChatAttachmentDto(
                a.Id, a.OriginalFileName, a.ContentType, a.FileExtension, a.FileSizeBytes,
                a.UploadedByEmployeeId, a.UploadedByName, a.CreatedAtUtc, FileSignatureValidator.CanPreview(a.FileExtension))).ToList());

        return messages.Select(m =>
        {
            employees.TryGetValue(m.SenderEmployeeId, out var emp);
            return new ChatMessageDto(
                m.Id, m.ConversationId, m.SenderEmployeeId, emp?.Name ?? "Employee", emp?.EmployeeCode ?? string.Empty,
                m.MessageType, m.IsDeleted ? $"[Deleted] {m.Body}" : m.Body, m.IsEdited, m.EditedAtUtc, m.IsDeleted, m.IsFlagged,
                m.CreatedAtUtc, null, m.ForwardedFromMessageId, false, false, false, 0,
                attByMsg.GetValueOrDefault(m.Id, []), []);
        }).ToList();
    }
}
