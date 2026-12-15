using System.Globalization;
using IIPL.Application.Abstractions;
using IIPL.Application.Authorization;
using IIPL.Application.Common;
using IIPL.Domain.Communication;
using IIPL.Domain.Organization;
using IIPL.Shared.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace IIPL.Application.Communication;

public interface ITeamsMessagingService
{
    Task<Result<int>> GetUnreadTotalAsync(CancellationToken cancellationToken = default);
    Task<Result<IReadOnlyList<ColleagueDto>>> SearchColleaguesAsync(string? query, CancellationToken cancellationToken = default);
    Task<Result<IReadOnlyList<ConversationSummaryDto>>> ListConversationsAsync(string? search, CancellationToken cancellationToken = default);
    Task<Result<ConversationDetailDto>> GetConversationAsync(int conversationId, CancellationToken cancellationToken = default);
    Task<Result<ConversationSummaryDto>> StartDirectChatAsync(StartDirectChatRequest request, CancellationToken cancellationToken = default);
    Task<Result<ConversationSummaryDto>> CreateGroupAsync(CreateGroupChatRequest request, CancellationToken cancellationToken = default);
    Task<Result<ConversationSummaryDto>> UpdateGroupAsync(int conversationId, UpdateGroupRequest request, CancellationToken cancellationToken = default);
    Task<Result> AddGroupMembersAsync(int conversationId, AddGroupMembersRequest request, CancellationToken cancellationToken = default);
    Task<Result> RemoveGroupMemberAsync(int conversationId, int memberEmployeeId, CancellationToken cancellationToken = default);
    Task<Result> ChangeMemberRoleAsync(int conversationId, int memberEmployeeId, ChangeMemberRoleRequest request, CancellationToken cancellationToken = default);
    Task<Result> LeaveGroupAsync(int conversationId, CancellationToken cancellationToken = default);
    Task<Result> SetPinnedAsync(int conversationId, bool isPinned, CancellationToken cancellationToken = default);
    Task<Result> SetMutedAsync(int conversationId, bool isMuted, CancellationToken cancellationToken = default);
    Task<Result<IReadOnlyList<ChatMessageDto>>> GetMessagesAsync(int conversationId, long? beforeMessageId, int take = 50, CancellationToken cancellationToken = default);
    Task<Result<ChatMessageDto>> SendMessageAsync(int conversationId, SendMessageRequest request, CancellationToken cancellationToken = default);
    Task<Result<ChatMessageDto>> SendAttachmentAsync(UploadAttachmentCommand command, CancellationToken cancellationToken = default);
    Task<Result<AttachmentDownloadDto>> GetAttachmentForDownloadAsync(long attachmentId, CancellationToken cancellationToken = default);
    Task<Result<ChatMessageDto>> EditMessageAsync(long messageId, EditMessageRequest request, CancellationToken cancellationToken = default);
    Task<Result> DeleteMessageAsync(long messageId, CancellationToken cancellationToken = default);
    Task<Result<IReadOnlyList<ChatReactionDto>>> ToggleReactionAsync(long messageId, ToggleReactionRequest request, CancellationToken cancellationToken = default);
    Task<Result<IReadOnlyList<ChatMessageDto>>> ForwardMessageAsync(long messageId, ForwardMessageRequest request, CancellationToken cancellationToken = default);
    Task<Result> MarkReadAsync(int conversationId, long? upToMessageId, CancellationToken cancellationToken = default);
    Task<Result<IReadOnlyList<MessageSearchResultDto>>> SearchMessagesAsync(string query, int? conversationId, CancellationToken cancellationToken = default);
    Task<Result> ReportMessageAsync(long messageId, ReportMessageRequest request, CancellationToken cancellationToken = default);
}

public sealed class TeamsMessagingService(
    IApplicationDbContext db,
    ICurrentUser currentUser,
    IPermissionService permissions,
    IChatFileStorage fileStorage,
    IMalwareScanner malwareScanner,
    IChatRealtimePublisher realtime,
    IOptions<TeamsOptions> options,
    TimeProvider clock) : ITeamsMessagingService
{
    private async Task<Result<int>> RequireCallerEmployeeAsync(string requiredPermission, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId)
        {
            return CommonErrors.NotAuthenticated;
        }

        if (!await permissions.HasPermissionAsync(userId, requiredPermission, ct))
        {
            return Error.Forbidden("Teams.PermissionDenied", $"Permission '{requiredPermission}' is required.");
        }

        if (currentUser.EmployeeId is not { } employeeId)
        {
            return CommonErrors.NoEmployeeProfile;
        }

        var canParticipate = await db.Employees.AsNoTracking()
            .AnyAsync(e => e.Id == employeeId && e.Status != EmploymentStatus.Exited, ct);
        return canParticipate ? employeeId : Error.Forbidden("Teams.InactiveEmployee", "Only active employees may use IIPL Teams.");
    }

    private async Task<ChatConversationMember?> GetActiveMemberAsync(int conversationId, int employeeId, CancellationToken ct) =>
        await db.ChatConversationMembers
            .FirstOrDefaultAsync(m => m.ConversationId == conversationId && m.EmployeeId == employeeId && m.LeftAtUtc == null, ct);

    private async Task<List<int>> GetActiveMemberIdsAsync(int conversationId, CancellationToken ct) =>
        await db.ChatConversationMembers.AsNoTracking()
            .Where(m => m.ConversationId == conversationId && m.LeftAtUtc == null)
            .Select(m => m.EmployeeId)
            .ToListAsync(ct);

    public async Task<Result<int>> GetUnreadTotalAsync(CancellationToken cancellationToken = default)
    {
        var caller = await RequireCallerEmployeeAsync(Permissions.Teams.Access, cancellationToken);
        if (caller.IsFailure)
        {
            return caller.Error;
        }

        var me = caller.Value;
        var memberships = await db.ChatConversationMembers.AsNoTracking()
            .Where(m => m.EmployeeId == me && m.LeftAtUtc == null && !m.IsMuted)
            .Select(m => new { m.ConversationId, LastRead = m.LastReadMessageId ?? 0L })
            .ToListAsync(cancellationToken);

        if (memberships.Count == 0)
        {
            return 0;
        }

        var convIds = memberships.Select(m => m.ConversationId).ToList();
        var map = memberships.ToDictionary(m => m.ConversationId, m => m.LastRead);
        var msgs = await db.ChatMessages.AsNoTracking()
            .Where(msg => convIds.Contains(msg.ConversationId) && msg.SenderEmployeeId != me)
            .Select(msg => new { msg.ConversationId, msg.Id })
            .ToListAsync(cancellationToken);

        return msgs.Count(m => m.Id > map.GetValueOrDefault(m.ConversationId, 0L));
    }

    public async Task<Result<IReadOnlyList<ColleagueDto>>> SearchColleaguesAsync(string? query, CancellationToken cancellationToken = default)
    {
        var caller = await RequireCallerEmployeeAsync(Permissions.Teams.Access, cancellationToken);
        if (caller.IsFailure)
        {
            return caller.Error;
        }

        var me = caller.Value;
        var q = db.Employees.AsNoTracking()
            .Where(e => e.Id != me && e.UserId != null && e.Status != EmploymentStatus.Exited);

        if (!string.IsNullOrWhiteSpace(query))
        {
            var term = query.Trim();
            q = q.Where(e =>
                e.FirstName.Contains(term) ||
                e.LastName.Contains(term) ||
                (e.FirstName + " " + e.LastName).Contains(term) ||
                e.EmployeeCode.Contains(term) ||
                e.Email.Contains(term) ||
                (e.Department != null && e.Department.Name.Contains(term)));
        }

        var employees = await q
            .OrderBy(e => e.FirstName).ThenBy(e => e.LastName)
            .Take(40)
            .Select(e => new
            {
                e.Id,
                e.EmployeeCode,
                FullName = (e.FirstName + " " + e.LastName).Trim(),
                e.Email,
                DepartmentName = e.Department != null ? e.Department.Name : "",
                DesignationName = e.Designation != null ? e.Designation.Name : "",
            })
            .ToListAsync(cancellationToken);

        var empIds = employees.Select(e => e.Id).ToList();
        var presences = await db.ChatUserPresences.AsNoTracking()
            .Where(p => empIds.Contains(p.EmployeeId))
            .ToDictionaryAsync(p => p.EmployeeId, cancellationToken);

        var result = employees.Select(e =>
        {
            presences.TryGetValue(e.Id, out var p);
            return new ColleagueDto(
                e.Id, e.EmployeeCode, e.FullName, e.Email, e.DepartmentName, e.DesignationName,
                p?.Status ?? PresenceStatus.Offline, p?.LastSeenAtUtc);
        }).ToList();

        return result;
    }

    public async Task<Result<IReadOnlyList<ConversationSummaryDto>>> ListConversationsAsync(string? search, CancellationToken cancellationToken = default)
    {
        var caller = await RequireCallerEmployeeAsync(Permissions.Teams.Access, cancellationToken);
        if (caller.IsFailure)
        {
            return caller.Error;
        }

        var me = caller.Value;
        var myMemberships = await db.ChatConversationMembers.AsNoTracking()
            .Where(m => m.EmployeeId == me && m.LeftAtUtc == null)
            .ToListAsync(cancellationToken);

        if (myMemberships.Count == 0)
        {
            return Array.Empty<ConversationSummaryDto>();
        }

        var convIds = myMemberships.Select(m => m.ConversationId).ToList();
        var conversations = await db.ChatConversations.AsNoTracking()
            .Where(c => convIds.Contains(c.Id) && !c.IsArchived)
            .ToDictionaryAsync(c => c.Id, cancellationToken);

        var allActiveMembers = await db.ChatConversationMembers.AsNoTracking()
            .Where(m => convIds.Contains(m.ConversationId) && m.LeftAtUtc == null)
            .Select(m => new { m.ConversationId, m.EmployeeId })
            .ToListAsync(cancellationToken);

        var peerIds = allActiveMembers.Where(m => m.EmployeeId != me).Select(m => m.EmployeeId).Distinct().ToList();
        var peerInfos = await db.Employees.AsNoTracking()
            .Where(e => peerIds.Contains(e.Id))
            .Select(e => new
            {
                e.Id,
                e.EmployeeCode,
                FullName = (e.FirstName + " " + e.LastName).Trim(),
                DepartmentName = e.Department != null ? e.Department.Name : "",
            })
            .ToDictionaryAsync(e => e.Id, cancellationToken);

        var presences = await db.ChatUserPresences.AsNoTracking()
            .Where(p => peerIds.Contains(p.EmployeeId))
            .ToDictionaryAsync(p => p.EmployeeId, cancellationToken);

        var settingsMap = await db.ChatGroupSettings.AsNoTracking()
            .Where(s => convIds.Contains(s.ConversationId))
            .ToDictionaryAsync(s => s.ConversationId, cancellationToken);

        var lastReadMap = myMemberships.ToDictionary(m => m.ConversationId, m => m.LastReadMessageId ?? 0L);
        var messageIds = await db.ChatMessages.AsNoTracking()
            .Where(msg => convIds.Contains(msg.ConversationId) && msg.SenderEmployeeId != me)
            .Select(msg => new { msg.ConversationId, msg.Id })
            .ToListAsync(cancellationToken);

        var unreadByConv = messageIds
            .Where(x => x.Id > lastReadMap.GetValueOrDefault(x.ConversationId, 0L))
            .GroupBy(x => x.ConversationId)
            .ToDictionary(g => g.Key, g => g.Count());

        var memberCounts = allActiveMembers.GroupBy(x => x.ConversationId).ToDictionary(g => g.Key, g => g.Count());
        var membersByConv = allActiveMembers.GroupBy(x => x.ConversationId).ToDictionary(g => g.Key, g => g.Select(x => x.EmployeeId).ToList());

        var list = new List<ConversationSummaryDto>();
        foreach (var m in myMemberships)
        {
            if (!conversations.TryGetValue(m.ConversationId, out var c))
            {
                continue;
            }

            int? peerId = null;
            string? peerCode = null;
            string? peerDept = null;
            var peerPresence = PresenceStatus.Offline;
            DateTime? peerLastSeen = null;
            var title = c.Title ?? "Conversation";

            if (c.Type == ConversationType.Direct)
            {
                var convMembers = membersByConv.GetValueOrDefault(c.Id, []);
                peerId = convMembers.FirstOrDefault(id => id != me);
                if (peerId is > 0 && peerInfos.TryGetValue(peerId.Value, out var peer))
                {
                    title = peer.FullName;
                    peerCode = peer.EmployeeCode;
                    peerDept = peer.DepartmentName;
                    if (presences.TryGetValue(peer.Id, out var p))
                    {
                        peerPresence = p.Status;
                        peerLastSeen = p.LastSeenAtUtc;
                    }
                }
                else
                {
                    title = "Direct Chat";
                }
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                var matches = title.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || (peerCode?.Contains(term, StringComparison.OrdinalIgnoreCase) == true)
                    || (c.LastMessagePreview?.Contains(term, StringComparison.OrdinalIgnoreCase) == true);
                if (!matches)
                {
                    continue;
                }
            }

            settingsMap.TryGetValue(c.Id, out var gs);
            list.Add(new ConversationSummaryDto(
                c.Id,
                c.Type,
                title,
                c.Description,
                peerId,
                peerCode,
                peerDept,
                peerPresence,
                peerLastSeen,
                c.LastMessageId,
                c.LastMessageAtUtc,
                c.LastMessagePreview,
                unreadByConv.GetValueOrDefault(c.Id, 0),
                m.IsPinned,
                m.IsMuted,
                memberCounts.GetValueOrDefault(c.Id, 1),
                m.Role,
                gs?.OnlyAdminsCanPost ?? false,
                gs?.OnlyAdminsCanAddMembers ?? false,
                gs?.AllowFileSharing ?? true));
        }

        return list
            .OrderByDescending(x => x.IsPinned)
            .ThenByDescending(x => x.LastMessageAtUtc ?? DateTime.MinValue)
            .ThenByDescending(x => x.Id)
            .ToList();
    }

    public async Task<Result<ConversationDetailDto>> GetConversationAsync(int conversationId, CancellationToken cancellationToken = default)
    {
        var caller = await RequireCallerEmployeeAsync(Permissions.Teams.Access, cancellationToken);
        if (caller.IsFailure)
        {
            return caller.Error;
        }

        var me = caller.Value;
        var summaryList = await ListConversationsAsync(null, cancellationToken);
        if (summaryList.IsFailure)
        {
            return summaryList.Error;
        }

        var summary = summaryList.Value.FirstOrDefault(c => c.Id == conversationId);
        if (summary is null)
        {
            return Error.Forbidden("Teams.NotAMember", "You are not an active member of this conversation.");
        }

        var membersRaw = await db.ChatConversationMembers.AsNoTracking()
            .Where(m => m.ConversationId == conversationId && m.LeftAtUtc == null)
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
            .OrderBy(x => x.Role)
            .ThenBy(x => x.FullName)
            .ToListAsync(cancellationToken);

        var empIds = membersRaw.Select(m => m.EmployeeId).ToList();
        var presences = await db.ChatUserPresences.AsNoTracking()
            .Where(p => empIds.Contains(p.EmployeeId))
            .ToDictionaryAsync(p => p.EmployeeId, cancellationToken);

        var members = membersRaw.Select(m =>
        {
            presences.TryGetValue(m.EmployeeId, out var p);
            return new ConversationMemberDto(
                m.EmployeeId, m.EmployeeCode, m.FullName, m.DepartmentName, m.DesignationName,
                m.Role, p?.Status ?? PresenceStatus.Offline, p?.LastSeenAtUtc, m.JoinedAtUtc);
        }).ToList();

        var files = await db.ChatMessageAttachments.AsNoTracking()
            .Where(a => a.ConversationId == conversationId)
            .OrderByDescending(a => a.CreatedAtUtc)
            .Take(100)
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

        var sharedFiles = files.Select(f => new ChatAttachmentDto(
            f.Id, f.OriginalFileName, f.ContentType, f.FileExtension, f.FileSizeBytes,
            f.UploadedByEmployeeId, f.UploadedByName, f.CreatedAtUtc, FileSignatureValidator.CanPreview(f.FileExtension)))
            .ToList();

        return new ConversationDetailDto(summary, members, sharedFiles);
    }

    public async Task<Result<ConversationSummaryDto>> StartDirectChatAsync(StartDirectChatRequest request, CancellationToken cancellationToken = default)
    {
        var caller = await RequireCallerEmployeeAsync(Permissions.Teams.Access, cancellationToken);
        if (caller.IsFailure)
        {
            return caller.Error;
        }

        var me = caller.Value;
        if (request.PeerEmployeeId <= 0 || request.PeerEmployeeId == me)
        {
            return Error.Validation("Teams.InvalidPeer", "Select another colleague to chat with.");
        }

        var peerExists = await db.Employees.AsNoTracking()
            .AnyAsync(e => e.Id == request.PeerEmployeeId && e.UserId != null && e.Status != EmploymentStatus.Exited, cancellationToken);
        if (!peerExists)
        {
            return CommonErrors.NotFound("Employee", request.PeerEmployeeId);
        }

        var key = ChatConversation.BuildDirectKey(me, request.PeerEmployeeId);
        var existing = await db.ChatConversations.FirstOrDefaultAsync(c => c.DirectKey == key, cancellationToken);
        if (existing is not null)
        {
            var list = await ListConversationsAsync(null, cancellationToken);
            var found = list.Value.FirstOrDefault(c => c.Id == existing.Id);
            if (found is not null)
            {
                return found;
            }
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var conv = await db.ExecuteInTransactionAsync(async ct =>
        {
            var created = ChatConversation.CreateDirect(me, request.PeerEmployeeId);
            db.ChatConversations.Add(created);
            await db.SaveChangesAsync(ct);

            db.ChatConversationMembers.Add(new ChatConversationMember(created.Id, me, ConversationMemberRole.Member, now));
            db.ChatConversationMembers.Add(new ChatConversationMember(created.Id, request.PeerEmployeeId, ConversationMemberRole.Member, now));
            await db.SaveChangesAsync(ct);
            return created;
        }, cancellationToken);

        await realtime.PublishConversationUpdatedAsync(conv.Id, [me, request.PeerEmployeeId], "created", cancellationToken);
        var summary = (await ListConversationsAsync(null, cancellationToken)).Value.First(c => c.Id == conv.Id);
        return summary;
    }

    public async Task<Result<ConversationSummaryDto>> CreateGroupAsync(CreateGroupChatRequest request, CancellationToken cancellationToken = default)
    {
        var caller = await RequireCallerEmployeeAsync(Permissions.Teams.CreateGroupChats, cancellationToken);
        if (caller.IsFailure)
        {
            return caller.Error;
        }

        var me = caller.Value;
        var title = request.Title?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(title) || title.Length > ChatConversation.TitleMaxLength)
        {
            return Error.Validation("Teams.GroupTitle", $"Group name must be between 1 and {ChatConversation.TitleMaxLength} characters.");
        }

        var distinctMembers = (request.MemberEmployeeIds ?? []).Where(id => id > 0 && id != me).Distinct().ToList();
        var validMemberIds = await db.Employees.AsNoTracking()
            .Where(e => distinctMembers.Contains(e.Id) && e.UserId != null && e.Status != EmploymentStatus.Exited)
            .Select(e => e.Id)
            .ToListAsync(cancellationToken);

        if (validMemberIds.Count == 0)
        {
            return Error.Validation("Teams.GroupMembers", "Select at least one active colleague to create a group.");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var meName = await db.Employees.AsNoTracking().Where(e => e.Id == me).Select(e => (e.FirstName + " " + e.LastName).Trim()).FirstOrDefaultAsync(cancellationToken) ?? "Employee";

        var conv = await db.ExecuteInTransactionAsync(async ct =>
        {
            var created = ChatConversation.CreateGroup(me, title, request.Description);
            db.ChatConversations.Add(created);
            await db.SaveChangesAsync(ct);

            db.ChatGroupSettings.Add(new ChatGroupSettings(created.Id, request.OnlyAdminsCanPost, request.OnlyAdminsCanAddMembers, request.AllowFileSharing));
            db.ChatConversationMembers.Add(new ChatConversationMember(created.Id, me, ConversationMemberRole.Owner, now));
            foreach (var memberId in validMemberIds)
            {
                db.ChatConversationMembers.Add(new ChatConversationMember(created.Id, memberId, ConversationMemberRole.Member, now));
            }

            var sysMsg = new ChatMessage(created.Id, me, ChatMessageType.System, $"{meName} created the group \"{created.Title}\".");
            db.ChatMessages.Add(sysMsg);
            await db.SaveChangesAsync(ct);

            created.RecordLastMessage(sysMsg.Id, sysMsg.CreatedAtUtc, sysMsg.Body);
            await db.SaveChangesAsync(ct);
            return created;
        }, cancellationToken);

        var notifyIds = new List<int> { me };
        notifyIds.AddRange(validMemberIds);
        await realtime.PublishConversationUpdatedAsync(conv.Id, notifyIds, "created", cancellationToken);

        var summary = (await ListConversationsAsync(null, cancellationToken)).Value.First(c => c.Id == conv.Id);
        return summary;
    }

    public async Task<Result<ConversationSummaryDto>> UpdateGroupAsync(int conversationId, UpdateGroupRequest request, CancellationToken cancellationToken = default)
    {
        var caller = await RequireCallerEmployeeAsync(Permissions.Teams.ManageGroupMembers, cancellationToken);
        if (caller.IsFailure)
        {
            return caller.Error;
        }

        var me = caller.Value;
        var conv = await db.ChatConversations.FirstOrDefaultAsync(c => c.Id == conversationId, cancellationToken);
        if (conv is null || conv.Type != ConversationType.Group)
        {
            return CommonErrors.NotFound("Group", conversationId);
        }

        var membership = await GetActiveMemberAsync(conversationId, me, cancellationToken);
        if (membership is null || membership.Role is not (ConversationMemberRole.Owner or ConversationMemberRole.Admin))
        {
            return Error.Forbidden("Teams.GroupAdminOnly", "Only group owners or admins can update group settings.");
        }

        conv.UpdateGroupDetails(request.Title, request.Description);
        var settings = await db.ChatGroupSettings.FirstOrDefaultAsync(s => s.ConversationId == conversationId, cancellationToken);
        if (settings is null)
        {
            db.ChatGroupSettings.Add(new ChatGroupSettings(conversationId, request.OnlyAdminsCanPost, request.OnlyAdminsCanAddMembers, request.AllowFileSharing));
        }
        else
        {
            settings.Update(request.OnlyAdminsCanPost, request.OnlyAdminsCanAddMembers, request.AllowFileSharing, settings.RetentionDaysOverride);
        }

        await db.SaveChangesAsync(cancellationToken);
        var memberIds = await GetActiveMemberIdsAsync(conversationId, cancellationToken);
        await realtime.PublishConversationUpdatedAsync(conversationId, memberIds, "updated", cancellationToken);

        return (await ListConversationsAsync(null, cancellationToken)).Value.First(c => c.Id == conversationId);
    }

    public async Task<Result> AddGroupMembersAsync(int conversationId, AddGroupMembersRequest request, CancellationToken cancellationToken = default)
    {
        var caller = await RequireCallerEmployeeAsync(Permissions.Teams.ManageGroupMembers, cancellationToken);
        if (caller.IsFailure)
        {
            return caller.Error;
        }

        var me = caller.Value;
        var conv = await db.ChatConversations.FirstOrDefaultAsync(c => c.Id == conversationId, cancellationToken);
        if (conv is null || conv.Type != ConversationType.Group)
        {
            return CommonErrors.NotFound("Group", conversationId);
        }

        var membership = await GetActiveMemberAsync(conversationId, me, cancellationToken);
        if (membership is null)
        {
            return Error.Forbidden("Teams.NotAMember", "You are not an active member of this group.");
        }

        var settings = await db.ChatGroupSettings.AsNoTracking().FirstOrDefaultAsync(s => s.ConversationId == conversationId, cancellationToken);
        if ((settings?.OnlyAdminsCanAddMembers ?? true) && membership.Role == ConversationMemberRole.Member)
        {
            return Error.Forbidden("Teams.GroupAdminOnly", "Only group owners or admins can add members.");
        }

        var requestedIds = (request.EmployeeIds ?? []).Where(id => id > 0).Distinct().ToList();
        var validEmployees = await db.Employees.AsNoTracking()
            .Where(e => requestedIds.Contains(e.Id) && e.UserId != null && e.Status != EmploymentStatus.Exited)
            .Select(e => new { e.Id, Name = (e.FirstName + " " + e.LastName).Trim() })
            .ToListAsync(cancellationToken);

        if (validEmployees.Count == 0)
        {
            return Error.Validation("Teams.NoValidMembers", "Select at least one valid active colleague.");
        }

        var existingMembers = await db.ChatConversationMembers
            .Where(m => m.ConversationId == conversationId && requestedIds.Contains(m.EmployeeId))
            .ToListAsync(cancellationToken);

        var now = clock.GetUtcNow().UtcDateTime;
        var addedNames = new List<string>();
        foreach (var emp in validEmployees)
        {
            var row = existingMembers.FirstOrDefault(m => m.EmployeeId == emp.Id);
            if (row is null)
            {
                db.ChatConversationMembers.Add(new ChatConversationMember(conversationId, emp.Id, ConversationMemberRole.Member, now));
                addedNames.Add(emp.Name);
            }
            else if (row.LeftAtUtc is not null)
            {
                row.Rejoin(ConversationMemberRole.Member, now);
                addedNames.Add(emp.Name);
            }
        }

        if (addedNames.Count > 0)
        {
            var sysMsg = new ChatMessage(conversationId, me, ChatMessageType.System, $"Added {string.Join(", ", addedNames)} to the group.");
            db.ChatMessages.Add(sysMsg);
            await db.SaveChangesAsync(cancellationToken);
            conv.RecordLastMessage(sysMsg.Id, sysMsg.CreatedAtUtc, sysMsg.Body);
            await db.SaveChangesAsync(cancellationToken);

            var memberIds = await GetActiveMemberIdsAsync(conversationId, cancellationToken);
            await realtime.PublishConversationUpdatedAsync(conversationId, memberIds, "membersChanged", cancellationToken);
        }

        return Result.Success();
    }

    public async Task<Result> RemoveGroupMemberAsync(int conversationId, int memberEmployeeId, CancellationToken cancellationToken = default)
    {
        var caller = await RequireCallerEmployeeAsync(Permissions.Teams.ManageGroupMembers, cancellationToken);
        if (caller.IsFailure)
        {
            return caller.Error;
        }

        var me = caller.Value;
        var conv = await db.ChatConversations.FirstOrDefaultAsync(c => c.Id == conversationId, cancellationToken);
        if (conv is null || conv.Type != ConversationType.Group)
        {
            return CommonErrors.NotFound("Group", conversationId);
        }

        var myMembership = await GetActiveMemberAsync(conversationId, me, cancellationToken);
        if (myMembership is null || myMembership.Role is not (ConversationMemberRole.Owner or ConversationMemberRole.Admin))
        {
            return Error.Forbidden("Teams.GroupAdminOnly", "Only group owners or admins can remove members.");
        }

        var target = await GetActiveMemberAsync(conversationId, memberEmployeeId, cancellationToken);
        if (target is null)
        {
            return CommonErrors.NotFound("GroupMember", memberEmployeeId);
        }

        if (target.Role == ConversationMemberRole.Owner)
        {
            return Error.Validation("Teams.CannotRemoveOwner", "The group owner cannot be removed.");
        }

        if (myMembership.Role == ConversationMemberRole.Admin && target.Role == ConversationMemberRole.Admin)
        {
            return Error.Forbidden("Teams.OwnerRequired", "Only the group owner can remove another admin.");
        }

        var notifyBefore = await GetActiveMemberIdsAsync(conversationId, cancellationToken);
        var targetName = await db.Employees.AsNoTracking().Where(e => e.Id == memberEmployeeId).Select(e => (e.FirstName + " " + e.LastName).Trim()).FirstOrDefaultAsync(cancellationToken) ?? "Member";
        target.Leave(clock.GetUtcNow().UtcDateTime);
        var sysMsg = new ChatMessage(conversationId, me, ChatMessageType.System, $"{targetName} was removed from the group.");
        db.ChatMessages.Add(sysMsg);
        await db.SaveChangesAsync(cancellationToken);
        conv.RecordLastMessage(sysMsg.Id, sysMsg.CreatedAtUtc, sysMsg.Body);
        await db.SaveChangesAsync(cancellationToken);

        await realtime.PublishConversationUpdatedAsync(conversationId, notifyBefore, "membersChanged", cancellationToken);
        return Result.Success();
    }

    public async Task<Result> ChangeMemberRoleAsync(int conversationId, int memberEmployeeId, ChangeMemberRoleRequest request, CancellationToken cancellationToken = default)
    {
        var caller = await RequireCallerEmployeeAsync(Permissions.Teams.ManageGroupMembers, cancellationToken);
        if (caller.IsFailure)
        {
            return caller.Error;
        }

        var me = caller.Value;
        var myMembership = await GetActiveMemberAsync(conversationId, me, cancellationToken);
        if (myMembership is null || myMembership.Role != ConversationMemberRole.Owner)
        {
            return Error.Forbidden("Teams.OwnerRequired", "Only the group owner can change member roles.");
        }

        if (request.Role == ConversationMemberRole.Owner)
        {
            return Error.Validation("Teams.InvalidRole", "Assign Admin or Member role.");
        }

        var target = await GetActiveMemberAsync(conversationId, memberEmployeeId, cancellationToken);
        if (target is null || target.EmployeeId == me)
        {
            return CommonErrors.NotFound("GroupMember", memberEmployeeId);
        }

        target.ChangeRole(request.Role);
        await db.SaveChangesAsync(cancellationToken);
        var memberIds = await GetActiveMemberIdsAsync(conversationId, cancellationToken);
        await realtime.PublishConversationUpdatedAsync(conversationId, memberIds, "membersChanged", cancellationToken);
        return Result.Success();
    }

    public async Task<Result> LeaveGroupAsync(int conversationId, CancellationToken cancellationToken = default)
    {
        var caller = await RequireCallerEmployeeAsync(Permissions.Teams.Access, cancellationToken);
        if (caller.IsFailure)
        {
            return caller.Error;
        }

        var me = caller.Value;
        var conv = await db.ChatConversations.FirstOrDefaultAsync(c => c.Id == conversationId, cancellationToken);
        if (conv is null || conv.Type != ConversationType.Group)
        {
            return CommonErrors.NotFound("Group", conversationId);
        }

        var myMembership = await GetActiveMemberAsync(conversationId, me, cancellationToken);
        if (myMembership is null)
        {
            return Error.Forbidden("Teams.NotAMember", "You are not a member of this group.");
        }

        var activeOthers = await db.ChatConversationMembers
            .Where(m => m.ConversationId == conversationId && m.EmployeeId != me && m.LeftAtUtc == null)
            .OrderBy(m => m.Role)
            .ThenBy(m => m.JoinedAtUtc)
            .ToListAsync(cancellationToken);

        if (myMembership.Role == ConversationMemberRole.Owner && activeOthers.Count > 0)
        {
            activeOthers[0].ChangeRole(ConversationMemberRole.Owner);
        }

        var notifyBefore = new List<int> { me };
        notifyBefore.AddRange(activeOthers.Select(a => a.EmployeeId));
        var meName = await db.Employees.AsNoTracking().Where(e => e.Id == me).Select(e => (e.FirstName + " " + e.LastName).Trim()).FirstOrDefaultAsync(cancellationToken) ?? "Member";
        myMembership.Leave(clock.GetUtcNow().UtcDateTime);
        var sysMsg = new ChatMessage(conversationId, me, ChatMessageType.System, $"{meName} left the group.");
        db.ChatMessages.Add(sysMsg);
        await db.SaveChangesAsync(cancellationToken);
        conv.RecordLastMessage(sysMsg.Id, sysMsg.CreatedAtUtc, sysMsg.Body);
        await db.SaveChangesAsync(cancellationToken);

        await realtime.PublishConversationUpdatedAsync(conversationId, notifyBefore, "membersChanged", cancellationToken);
        return Result.Success();
    }

    public async Task<Result> SetPinnedAsync(int conversationId, bool isPinned, CancellationToken cancellationToken = default)
    {
        var caller = await RequireCallerEmployeeAsync(Permissions.Teams.Access, cancellationToken);
        if (caller.IsFailure)
        {
            return caller.Error;
        }

        var membership = await GetActiveMemberAsync(conversationId, caller.Value, cancellationToken);
        if (membership is null)
        {
            return Error.Forbidden("Teams.NotAMember", "You are not an active member of this conversation.");
        }

        membership.SetPinned(isPinned);
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result> SetMutedAsync(int conversationId, bool isMuted, CancellationToken cancellationToken = default)
    {
        var caller = await RequireCallerEmployeeAsync(Permissions.Teams.Access, cancellationToken);
        if (caller.IsFailure)
        {
            return caller.Error;
        }

        var membership = await GetActiveMemberAsync(conversationId, caller.Value, cancellationToken);
        if (membership is null)
        {
            return Error.Forbidden("Teams.NotAMember", "You are not an active member of this conversation.");
        }

        membership.SetMuted(isMuted);
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result<IReadOnlyList<ChatMessageDto>>> GetMessagesAsync(int conversationId, long? beforeMessageId, int take = 50, CancellationToken cancellationToken = default)
    {
        var caller = await RequireCallerEmployeeAsync(Permissions.Teams.Access, cancellationToken);
        if (caller.IsFailure)
        {
            return caller.Error;
        }

        var me = caller.Value;
        var membership = await GetActiveMemberAsync(conversationId, me, cancellationToken);
        if (membership is null)
        {
            return Error.Forbidden("Teams.NotAMember", "You are not an active member of this conversation.");
        }

        var limit = Math.Clamp(take, 1, 100);
        var query = db.ChatMessages.AsNoTracking().Where(m => m.ConversationId == conversationId);
        if (beforeMessageId is { } cursor)
        {
            query = query.Where(m => m.Id < cursor);
        }

        var raw = await query.OrderByDescending(m => m.Id).Take(limit).ToListAsync(cancellationToken);
        raw.Reverse();

        return await HydrateMessagesAsync(raw, me, cancellationToken);
    }

    public async Task<Result<ChatMessageDto>> SendMessageAsync(int conversationId, SendMessageRequest request, CancellationToken cancellationToken = default)
    {
        var caller = await RequireCallerEmployeeAsync(Permissions.Teams.SendMessages, cancellationToken);
        if (caller.IsFailure)
        {
            return caller.Error;
        }

        var me = caller.Value;
        var body = request.Body?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(body) || body.Length > ChatMessage.BodyMaxLength)
        {
            return Error.Validation("Teams.EmptyMessage", $"Message must be between 1 and {ChatMessage.BodyMaxLength} characters.");
        }

        var conv = await db.ChatConversations.FirstOrDefaultAsync(c => c.Id == conversationId && !c.IsArchived, cancellationToken);
        if (conv is null)
        {
            return CommonErrors.NotFound("Conversation", conversationId);
        }

        var membership = await GetActiveMemberAsync(conversationId, me, cancellationToken);
        if (membership is null)
        {
            return Error.Forbidden("Teams.NotAMember", "You are not an active member of this conversation.");
        }

        if (conv.Type == ConversationType.Group)
        {
            var settings = await db.ChatGroupSettings.AsNoTracking().FirstOrDefaultAsync(s => s.ConversationId == conversationId, cancellationToken);
            if ((settings?.OnlyAdminsCanPost ?? false) && membership.Role == ConversationMemberRole.Member)
            {
                return Error.Forbidden("Teams.AdminsOnlyPost", "Only group admins can post in this group.");
            }
        }

        if (request.ReplyToMessageId is { } replyId)
        {
            var validReply = await db.ChatMessages.AsNoTracking().AnyAsync(m => m.Id == replyId && m.ConversationId == conversationId, cancellationToken);
            if (!validReply)
            {
                return Error.Validation("Teams.InvalidReply", "Referenced reply message was not found in this conversation.");
            }
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var msg = await db.ExecuteInTransactionAsync(async ct =>
        {
            var created = new ChatMessage(conversationId, me, ChatMessageType.Text, body, request.ReplyToMessageId, request.ForwardedFromMessageId);
            db.ChatMessages.Add(created);
            await db.SaveChangesAsync(ct);

            conv.RecordLastMessage(created.Id, created.CreatedAtUtc, created.Body);
            membership.MarkRead(created.Id, now);
            await db.SaveChangesAsync(ct);
            return created;
        }, cancellationToken);

        var dto = (await HydrateMessagesAsync([msg], me, cancellationToken))[0];
        var memberIds = await GetActiveMemberIdsAsync(conversationId, cancellationToken);
        await realtime.PublishMessageSentAsync(conversationId, memberIds, dto, cancellationToken);
        return dto;
    }

    public async Task<Result<ChatMessageDto>> SendAttachmentAsync(UploadAttachmentCommand command, CancellationToken cancellationToken = default)
    {
        var caller = await RequireCallerEmployeeAsync(Permissions.Teams.ShareFiles, cancellationToken);
        if (caller.IsFailure)
        {
            return caller.Error;
        }

        var me = caller.Value;
        var conv = await db.ChatConversations.FirstOrDefaultAsync(c => c.Id == command.ConversationId && !c.IsArchived, cancellationToken);
        if (conv is null)
        {
            return CommonErrors.NotFound("Conversation", command.ConversationId);
        }

        var membership = await GetActiveMemberAsync(command.ConversationId, me, cancellationToken);
        if (membership is null)
        {
            return Error.Forbidden("Teams.NotAMember", "You are not an active member of this conversation.");
        }

        if (conv.Type == ConversationType.Group)
        {
            var settings = await db.ChatGroupSettings.AsNoTracking().FirstOrDefaultAsync(s => s.ConversationId == command.ConversationId, cancellationToken);
            if (settings is { AllowFileSharing: false })
            {
                return Error.Forbidden("Teams.FileSharingDisabled", "File sharing is disabled in this group.");
            }

            if ((settings?.OnlyAdminsCanPost ?? false) && membership.Role == ConversationMemberRole.Member)
            {
                return Error.Forbidden("Teams.AdminsOnlyPost", "Only group admins can post in this group.");
            }
        }

        var cfg = options.Value;
        var (isValid, validationError) = await FileSignatureValidator.ValidateAsync(
            command.Content, command.OriginalFileName, command.FileSizeBytes, cfg.MaxFileSizeBytes, cfg.AllowedExtensions, cancellationToken);
        if (!isValid)
        {
            return Error.Validation("Teams.InvalidFile", validationError ?? "Invalid file upload.");
        }

        var ext = Path.GetExtension(command.OriginalFileName).Trim().ToLowerInvariant();
        var safeFileName = Path.GetFileName(command.OriginalFileName).Trim();
        var normalizedContentType = FileSignatureValidator.NormalizeContentType(ext);
        var scanStatus = await malwareScanner.ScanAsync(command.Content, safeFileName, normalizedContentType, cancellationToken);
        if (scanStatus == AttachmentScanStatus.Quarantined)
        {
            return Error.Validation("Teams.MalwareBlocked", "The uploaded file failed security scanning and was blocked.");
        }

        if (command.Content.CanSeek)
        {
            command.Content.Position = 0;
        }

        var stored = await fileStorage.SaveAsync(safeFileName, command.Content, cancellationToken);
        var now = clock.GetUtcNow().UtcDateTime;
        var caption = string.IsNullOrWhiteSpace(command.Caption) ? string.Empty : command.Caption.Trim();
        var preview = string.IsNullOrWhiteSpace(caption) ? $"Attachment: {safeFileName}" : caption;

        ChatMessage msg;
        try
        {
            msg = await db.ExecuteInTransactionAsync(async ct =>
            {
                var created = new ChatMessage(command.ConversationId, me, ChatMessageType.File, caption, command.ReplyToMessageId);
                db.ChatMessages.Add(created);
                await db.SaveChangesAsync(ct);

                var att = new ChatMessageAttachment(
                    created.Id, command.ConversationId, me, stored.StorageKey, safeFileName,
                    normalizedContentType, ext, stored.SizeBytes, stored.Sha256Hash, scanStatus, now);
                db.ChatMessageAttachments.Add(att);

                conv.RecordLastMessage(created.Id, created.CreatedAtUtc, preview);
                membership.MarkRead(created.Id, now);
                await db.SaveChangesAsync(ct);
                return created;
            }, cancellationToken);
        }
        catch
        {
            await fileStorage.DeleteIfExistsAsync(stored.StorageKey, cancellationToken);
            throw;
        }

        var dto = (await HydrateMessagesAsync([msg], me, cancellationToken))[0];
        var memberIds = await GetActiveMemberIdsAsync(command.ConversationId, cancellationToken);
        await realtime.PublishMessageSentAsync(command.ConversationId, memberIds, dto, cancellationToken);
        return dto;
    }

    public async Task<Result<AttachmentDownloadDto>> GetAttachmentForDownloadAsync(long attachmentId, CancellationToken cancellationToken = default)
    {
        var caller = await RequireCallerEmployeeAsync(Permissions.Teams.DownloadSharedFiles, cancellationToken);
        if (caller.IsFailure)
        {
            return caller.Error;
        }

        var att = await db.ChatMessageAttachments.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == attachmentId, cancellationToken);
        if (att is null)
        {
            return CommonErrors.NotFound("Attachment", attachmentId);
        }

        var membership = await GetActiveMemberAsync(att.ConversationId, caller.Value, cancellationToken);
        if (membership is null)
        {
            return Error.Forbidden("Teams.NotAMember", "You do not have access to this attachment.");
        }

        return new AttachmentDownloadDto(
            att.StorageKey, att.OriginalFileName, att.ContentType, att.FileSizeBytes,
            att.ConversationId, FileSignatureValidator.CanPreview(att.FileExtension));
    }

    public async Task<Result<ChatMessageDto>> EditMessageAsync(long messageId, EditMessageRequest request, CancellationToken cancellationToken = default)
    {
        var caller = await RequireCallerEmployeeAsync(Permissions.Teams.SendMessages, cancellationToken);
        if (caller.IsFailure)
        {
            return caller.Error;
        }

        var me = caller.Value;
        var msg = await db.ChatMessages.FirstOrDefaultAsync(m => m.Id == messageId, cancellationToken);
        if (msg is null)
        {
            return CommonErrors.NotFound("Message", messageId);
        }

        if (msg.SenderEmployeeId != me)
        {
            return Error.Forbidden("Teams.EditOwnOnly", "You can only edit your own messages.");
        }

        var membership = await GetActiveMemberAsync(msg.ConversationId, me, cancellationToken);
        if (membership is null)
        {
            return Error.Forbidden("Teams.NotAMember", "You are no longer an active member of this conversation.");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var editMinutes = Math.Max(1, options.Value.MessageEditWindowMinutes);
        if (now - msg.CreatedAtUtc > TimeSpan.FromMinutes(editMinutes))
        {
            return Error.Validation("Teams.EditWindowExpired", $"Messages can only be edited within {editMinutes} minutes of sending.");
        }

        msg.Edit(request.Body, now);
        var conv = await db.ChatConversations.FirstOrDefaultAsync(c => c.Id == msg.ConversationId, cancellationToken);
        if (conv is not null && conv.LastMessageId == msg.Id)
        {
            conv.RecordLastMessage(msg.Id, msg.CreatedAtUtc, msg.Body);
        }

        await db.SaveChangesAsync(cancellationToken);

        var dto = (await HydrateMessagesAsync([msg], me, cancellationToken))[0];
        var memberIds = await GetActiveMemberIdsAsync(msg.ConversationId, cancellationToken);
        await realtime.PublishMessageUpdatedAsync(msg.ConversationId, memberIds, dto, cancellationToken);
        return dto;
    }

    public async Task<Result> DeleteMessageAsync(long messageId, CancellationToken cancellationToken = default)
    {
        var caller = await RequireCallerEmployeeAsync(Permissions.Teams.SendMessages, cancellationToken);
        if (caller.IsFailure)
        {
            return caller.Error;
        }

        var me = caller.Value;
        var msg = await db.ChatMessages.FirstOrDefaultAsync(m => m.Id == messageId, cancellationToken);
        if (msg is null)
        {
            return CommonErrors.NotFound("Message", messageId);
        }

        if (msg.SenderEmployeeId != me)
        {
            return Error.Forbidden("Teams.DeleteOwnOnly", "You can only delete your own messages.");
        }

        var membership = await GetActiveMemberAsync(msg.ConversationId, me, cancellationToken);
        if (membership is null)
        {
            return Error.Forbidden("Teams.NotAMember", "You are no longer an active member of this conversation.");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var deleteMinutes = Math.Max(1, options.Value.MessageDeleteWindowMinutes);
        if (now - msg.CreatedAtUtc > TimeSpan.FromMinutes(deleteMinutes))
        {
            return Error.Validation("Teams.DeleteWindowExpired", $"Messages can only be deleted within {deleteMinutes} minutes of sending.");
        }

        db.ChatMessages.Remove(msg);
        var attachments = await db.ChatMessageAttachments.Where(a => a.MessageId == msg.Id).ToListAsync(cancellationToken);
        foreach (var att in attachments)
        {
            db.ChatMessageAttachments.Remove(att);
        }

        var conv = await db.ChatConversations.FirstOrDefaultAsync(c => c.Id == msg.ConversationId, cancellationToken);
        if (conv is not null && conv.LastMessageId == msg.Id)
        {
            conv.RecordLastMessage(msg.Id, msg.CreatedAtUtc, "Message removed");
        }

        await db.SaveChangesAsync(cancellationToken);
        var memberIds = await GetActiveMemberIdsAsync(msg.ConversationId, cancellationToken);
        await realtime.PublishMessageDeletedAsync(msg.ConversationId, memberIds, msg.Id, cancellationToken);
        return Result.Success();
    }

    public async Task<Result<IReadOnlyList<ChatReactionDto>>> ToggleReactionAsync(long messageId, ToggleReactionRequest request, CancellationToken cancellationToken = default)
    {
        var caller = await RequireCallerEmployeeAsync(Permissions.Teams.SendMessages, cancellationToken);
        if (caller.IsFailure)
        {
            return caller.Error;
        }

        var me = caller.Value;
        var emoji = request.Emoji?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(emoji) || emoji.Length > 32)
        {
            return Error.Validation("Teams.InvalidEmoji", "A valid reaction emoji is required.");
        }

        var msg = await db.ChatMessages.AsNoTracking().FirstOrDefaultAsync(m => m.Id == messageId, cancellationToken);
        if (msg is null)
        {
            return CommonErrors.NotFound("Message", messageId);
        }

        var membership = await GetActiveMemberAsync(msg.ConversationId, me, cancellationToken);
        if (membership is null)
        {
            return Error.Forbidden("Teams.NotAMember", "You are not an active member of this conversation.");
        }

        var existing = await db.ChatMessageReactions
            .FirstOrDefaultAsync(r => r.MessageId == messageId && r.EmployeeId == me && r.Emoji == emoji, cancellationToken);

        if (existing is not null)
        {
            db.ChatMessageReactions.Remove(existing);
        }
        else
        {
            db.ChatMessageReactions.Add(new ChatMessageReaction(messageId, me, emoji, clock.GetUtcNow().UtcDateTime));
        }

        await db.SaveChangesAsync(cancellationToken);

        var updated = await LoadReactionsForMessagesAsync([messageId], me, cancellationToken);
        var reactions = updated.GetValueOrDefault(messageId, []);
        var memberIds = await GetActiveMemberIdsAsync(msg.ConversationId, cancellationToken);
        await realtime.PublishReactionsUpdatedAsync(msg.ConversationId, memberIds, messageId, reactions, cancellationToken);
        return Result<IReadOnlyList<ChatReactionDto>>.Success(reactions);
    }

    public async Task<Result<IReadOnlyList<ChatMessageDto>>> ForwardMessageAsync(long messageId, ForwardMessageRequest request, CancellationToken cancellationToken = default)
    {
        var caller = await RequireCallerEmployeeAsync(Permissions.Teams.SendMessages, cancellationToken);
        if (caller.IsFailure)
        {
            return caller.Error;
        }

        var me = caller.Value;
        var source = await db.ChatMessages.AsNoTracking().FirstOrDefaultAsync(m => m.Id == messageId, cancellationToken);
        if (source is null || source.MessageType == ChatMessageType.System)
        {
            return CommonErrors.NotFound("Message", messageId);
        }

        if (await GetActiveMemberAsync(source.ConversationId, me, cancellationToken) is null)
        {
            return Error.Forbidden("Teams.NotAMember", "You do not have access to the source message.");
        }

        var targetIds = (request.TargetConversationIds ?? []).Where(id => id > 0).Distinct().Take(10).ToList();
        if (targetIds.Count == 0)
        {
            return Error.Validation("Teams.NoTargets", "Select at least one destination conversation.");
        }

        var createdMessages = new List<ChatMessageDto>();
        foreach (var targetId in targetIds)
        {
            var body = string.IsNullOrWhiteSpace(source.Body) ? "[Forwarded attachment]" : source.Body;
            var res = await SendMessageAsync(targetId, new SendMessageRequest(body, null, source.Id), cancellationToken);
            if (res.IsSuccess)
            {
                createdMessages.Add(res.Value);
            }
        }

        return createdMessages.Count > 0
            ? createdMessages
            : Error.Forbidden("Teams.ForwardDenied", "Unable to forward to any selected conversation.");
    }

    public async Task<Result> MarkReadAsync(int conversationId, long? upToMessageId, CancellationToken cancellationToken = default)
    {
        var caller = await RequireCallerEmployeeAsync(Permissions.Teams.Access, cancellationToken);
        if (caller.IsFailure)
        {
            return caller.Error;
        }

        var me = caller.Value;
        var membership = await GetActiveMemberAsync(conversationId, me, cancellationToken);
        if (membership is null)
        {
            return Error.Forbidden("Teams.NotAMember", "You are not an active member of this conversation.");
        }

        var targetId = upToMessageId ?? await db.ChatMessages.AsNoTracking()
            .Where(m => m.ConversationId == conversationId)
            .Select(m => (long?)m.Id)
            .MaxAsync(cancellationToken);

        if (targetId is null or <= 0)
        {
            return Result.Success();
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var prevLast = membership.LastReadMessageId ?? 0L;
        if (targetId.Value <= prevLast)
        {
            return Result.Success();
        }

        membership.MarkRead(targetId.Value, now);

        var unreadMsgIds = await db.ChatMessages.AsNoTracking()
            .Where(m => m.ConversationId == conversationId && m.Id > prevLast && m.Id <= targetId.Value && m.SenderEmployeeId != me)
            .Select(m => m.Id)
            .ToListAsync(cancellationToken);

        if (unreadMsgIds.Count > 0)
        {
            var existingReceipts = await db.ChatMessageReadReceipts
                .Where(r => r.EmployeeId == me && unreadMsgIds.Contains(r.MessageId))
                .ToDictionaryAsync(r => r.MessageId, cancellationToken);

            foreach (var mid in unreadMsgIds)
            {
                if (existingReceipts.TryGetValue(mid, out var existing))
                {
                    existing.MarkRead(now);
                }
                else
                {
                    db.ChatMessageReadReceipts.Add(new ChatMessageReadReceipt(conversationId, mid, me, now, now));
                }
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        var memberIds = await GetActiveMemberIdsAsync(conversationId, cancellationToken);
        await realtime.PublishReadReceiptAsync(conversationId, memberIds, me, targetId.Value, now, cancellationToken);
        return Result.Success();
    }

    public async Task<Result<IReadOnlyList<MessageSearchResultDto>>> SearchMessagesAsync(string query, int? conversationId, CancellationToken cancellationToken = default)
    {
        var caller = await RequireCallerEmployeeAsync(Permissions.Teams.SearchMessages, cancellationToken);
        if (caller.IsFailure)
        {
            return caller.Error;
        }

        var me = caller.Value;
        var term = query?.Trim() ?? string.Empty;
        if (term.Length < 2)
        {
            return Array.Empty<MessageSearchResultDto>();
        }

        var activeConvIds = await db.ChatConversationMembers.AsNoTracking()
            .Where(m => m.EmployeeId == me && m.LeftAtUtc == null)
            .Select(m => m.ConversationId)
            .ToListAsync(cancellationToken);

        if (conversationId is { } cid)
        {
            if (!activeConvIds.Contains(cid))
            {
                return Error.Forbidden("Teams.NotAMember", "You are not a member of that conversation.");
            }

            activeConvIds = [cid];
        }

        if (activeConvIds.Count == 0)
        {
            return Array.Empty<MessageSearchResultDto>();
        }

        var summaries = (await ListConversationsAsync(null, cancellationToken)).Value.ToDictionary(c => c.Id);

        var hits = await db.ChatMessages.AsNoTracking()
            .Where(m => activeConvIds.Contains(m.ConversationId) && m.Body.Contains(term))
            .OrderByDescending(m => m.Id)
            .Take(50)
            .Select(m => new
            {
                m.Id,
                m.ConversationId,
                m.SenderEmployeeId,
                SenderName = m.SenderEmployee != null ? (m.SenderEmployee.FirstName + " " + m.SenderEmployee.LastName).Trim() : "Employee",
                m.Body,
                m.CreatedAtUtc,
            })
            .ToListAsync(cancellationToken);

        return hits.Select(h =>
        {
            summaries.TryGetValue(h.ConversationId, out var s);
            return new MessageSearchResultDto(
                h.Id, h.ConversationId, s?.Title ?? "Conversation", s?.Type ?? ConversationType.Direct,
                h.SenderEmployeeId, h.SenderName, h.Body, h.CreatedAtUtc);
        }).ToList();
    }

    public async Task<Result> ReportMessageAsync(long messageId, ReportMessageRequest request, CancellationToken cancellationToken = default)
    {
        var caller = await RequireCallerEmployeeAsync(Permissions.Teams.Access, cancellationToken);
        if (caller.IsFailure)
        {
            return caller.Error;
        }

        var me = caller.Value;
        var reason = request.Reason?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > 1000)
        {
            return Error.Validation("Teams.ReportReason", "Provide a reason between 1 and 1000 characters.");
        }

        var msg = await db.ChatMessages.FirstOrDefaultAsync(m => m.Id == messageId, cancellationToken);
        if (msg is null)
        {
            return CommonErrors.NotFound("Message", messageId);
        }

        if (await GetActiveMemberAsync(msg.ConversationId, me, cancellationToken) is null)
        {
            return Error.Forbidden("Teams.NotAMember", "You do not have access to report this message.");
        }

        var alreadyReported = await db.ChatMessageReports.AsNoTracking()
            .AnyAsync(r => r.MessageId == messageId && r.ReportedByEmployeeId == me, cancellationToken);
        if (alreadyReported)
        {
            return Error.Conflict("Teams.AlreadyReported", "You have already reported this message.");
        }

        db.ChatMessageReports.Add(new ChatMessageReport(messageId, msg.ConversationId, me, reason));
        msg.MarkFlagged(true);
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    internal async Task<List<ChatMessageDto>> HydrateMessagesAsync(List<ChatMessage> messages, int viewerEmployeeId, CancellationToken ct)
    {
        if (messages.Count == 0)
        {
            return [];
        }

        var msgIds = messages.Select(m => m.Id).ToList();
        var senderIds = messages.Select(m => m.SenderEmployeeId).Distinct().ToList();
        var replyIds = messages.Where(m => m.ReplyToMessageId.HasValue).Select(m => m.ReplyToMessageId!.Value).Distinct().ToList();

        var employees = await db.Employees.AsNoTracking()
            .Where(e => senderIds.Contains(e.Id))
            .Select(e => new { e.Id, e.EmployeeCode, Name = (e.FirstName + " " + e.LastName).Trim() })
            .ToDictionaryAsync(e => e.Id, ct);

        var replyLookup = replyIds.Count == 0
            ? new Dictionary<long, ChatReplyPreviewDto>()
            : (await db.ChatMessages.AsNoTracking().IgnoreQueryFilters()
                .Where(m => replyIds.Contains(m.Id))
                .Select(m => new
                {
                    m.Id,
                    m.SenderEmployeeId,
                    SenderName = m.SenderEmployee != null ? (m.SenderEmployee.FirstName + " " + m.SenderEmployee.LastName).Trim() : "Employee",
                    m.Body,
                    m.IsDeleted,
                })
                .ToListAsync(ct))
                .ToDictionary(r => r.Id, r => new ChatReplyPreviewDto(r.Id, r.SenderEmployeeId, r.SenderName, r.IsDeleted ? "Message deleted" : r.Body, r.IsDeleted));

        var attachments = await db.ChatMessageAttachments.AsNoTracking()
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

        var attachmentsByMsg = attachments.GroupBy(a => a.MessageId).ToDictionary(
            g => g.Key,
            g => (IReadOnlyList<ChatAttachmentDto>)g.Select(a => new ChatAttachmentDto(
                a.Id, a.OriginalFileName, a.ContentType, a.FileExtension, a.FileSizeBytes,
                a.UploadedByEmployeeId, a.UploadedByName, a.CreatedAtUtc, FileSignatureValidator.CanPreview(a.FileExtension))).ToList());

        var reactionsByMsg = await LoadReactionsForMessagesAsync(msgIds, viewerEmployeeId, ct);
        var readCounts = await db.ChatMessageReadReceipts.AsNoTracking()
            .Where(r => msgIds.Contains(r.MessageId) && r.ReadAtUtc != null)
            .GroupBy(r => r.MessageId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        var now = clock.GetUtcNow().UtcDateTime;
        var editWin = TimeSpan.FromMinutes(Math.Max(1, options.Value.MessageEditWindowMinutes));
        var delWin = TimeSpan.FromMinutes(Math.Max(1, options.Value.MessageDeleteWindowMinutes));

        return messages.Select(m =>
        {
            employees.TryGetValue(m.SenderEmployeeId, out var emp);
            var isMine = m.SenderEmployeeId == viewerEmployeeId;
            var canEdit = isMine && m.MessageType == ChatMessageType.Text && !m.IsDeleted && (now - m.CreatedAtUtc) <= editWin;
            var canDelete = isMine && m.MessageType != ChatMessageType.System && !m.IsDeleted && (now - m.CreatedAtUtc) <= delWin;

            return new ChatMessageDto(
                m.Id,
                m.ConversationId,
                m.SenderEmployeeId,
                emp?.Name ?? "Employee",
                emp?.EmployeeCode ?? string.Empty,
                m.MessageType,
                m.IsDeleted ? "Message deleted" : m.Body,
                m.IsEdited,
                m.EditedAtUtc,
                m.IsDeleted,
                m.IsFlagged,
                m.CreatedAtUtc,
                m.ReplyToMessageId.HasValue ? replyLookup.GetValueOrDefault(m.ReplyToMessageId.Value) : null,
                m.ForwardedFromMessageId,
                isMine,
                canEdit,
                canDelete,
                readCounts.GetValueOrDefault(m.Id, 0),
                attachmentsByMsg.GetValueOrDefault(m.Id, []),
                reactionsByMsg.GetValueOrDefault(m.Id, []));
        }).ToList();
    }

    private async Task<Dictionary<long, IReadOnlyList<ChatReactionDto>>> LoadReactionsForMessagesAsync(List<long> messageIds, int viewerEmployeeId, CancellationToken ct)
    {
        var raw = await db.ChatMessageReactions.AsNoTracking()
            .Where(r => messageIds.Contains(r.MessageId))
            .Select(r => new
            {
                r.MessageId,
                r.EmployeeId,
                r.Emoji,
                Name = r.Employee != null ? (r.Employee.FirstName + " " + r.Employee.LastName).Trim() : "Employee",
            })
            .ToListAsync(ct);

        return raw.GroupBy(r => r.MessageId).ToDictionary(
            g => g.Key,
            g => (IReadOnlyList<ChatReactionDto>)g.GroupBy(x => x.Emoji)
                .Select(eg => new ChatReactionDto(
                    eg.Key,
                    eg.Count(),
                    eg.Any(x => x.EmployeeId == viewerEmployeeId),
                    eg.Select(x => x.Name).ToList()))
                .ToList());
    }
}
