using System.Globalization;
using IIPL.Application.Abstractions;
using IIPL.Application.Authorization;
using IIPL.Application.Communication;
using IIPL.Domain.Communication;
using IIPL.Infrastructure.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace IIPL.Web.Hubs;

[Authorize]
[HasPermission(Permissions.Teams.Access)]
public sealed class TeamsHub(
    IPresenceService presence,
    ITeamsMessagingService messaging,
    IApplicationDbContext db,
    ICurrentUser currentUser) : Hub
{
    public const string Path = "/hubs/teams";
    public const string PresenceGroup = "teams-presence";

    public static string EmployeeGroup(int employeeId) =>
        "teams-emp:" + employeeId.ToString(CultureInfo.InvariantCulture);

    public override async Task OnConnectedAsync()
    {
        if (currentUser.EmployeeId is { } me)
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, EmployeeGroup(me));
            await Groups.AddToGroupAsync(Context.ConnectionId, PresenceGroup);
            await presence.ConnectAsync(me, Context.ConnectionAborted);
        }

        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (currentUser.EmployeeId is { } me)
        {
            await presence.DisconnectAsync(me, CancellationToken.None);
        }

        await base.OnDisconnectedAsync(exception);
    }

    public async Task SendTyping(int conversationId)
    {
        if (currentUser.EmployeeId is not { } me || conversationId <= 0)
        {
            return;
        }

        var isMember = await db.ChatConversationMembers.AsNoTracking()
            .AnyAsync(m => m.ConversationId == conversationId && m.EmployeeId == me && m.LeftAtUtc == null);
        if (!isMember)
        {
            return;
        }

        var others = await db.ChatConversationMembers.AsNoTracking()
            .Where(m => m.ConversationId == conversationId && m.EmployeeId != me && m.LeftAtUtc == null)
            .Select(m => m.EmployeeId)
            .ToListAsync();
        if (others.Count == 0)
        {
            return;
        }

        var senderName = await db.Employees.AsNoTracking()
            .Where(e => e.Id == me)
            .Select(e => (e.FirstName + " " + e.LastName).Trim())
            .FirstOrDefaultAsync() ?? "Colleague";

        await Clients.Groups(others.Select(EmployeeGroup).ToList())
            .SendAsync("userTyping", new { conversationId, employeeId = me, employeeName = senderName });
    }

    public Task MarkRead(int conversationId, long? upToMessageId) =>
        messaging.MarkReadAsync(conversationId, upToMessageId, Context.ConnectionAborted);
}

public sealed class SignalRChatRealtimePublisher(IHubContext<TeamsHub> hub) : IChatRealtimePublisher
{
    private static List<string> GroupsFor(IReadOnlyList<int> memberEmployeeIds) =>
        memberEmployeeIds.Distinct().Select(TeamsHub.EmployeeGroup).ToList();

    public Task PublishMessageSentAsync(int conversationId, IReadOnlyList<int> memberEmployeeIds, ChatMessageDto message, CancellationToken cancellationToken = default) =>
        memberEmployeeIds.Count == 0
            ? Task.CompletedTask
            : hub.Clients.Groups(GroupsFor(memberEmployeeIds)).SendAsync("messageSent", message, cancellationToken);

    public Task PublishMessageUpdatedAsync(int conversationId, IReadOnlyList<int> memberEmployeeIds, ChatMessageDto message, CancellationToken cancellationToken = default) =>
        memberEmployeeIds.Count == 0
            ? Task.CompletedTask
            : hub.Clients.Groups(GroupsFor(memberEmployeeIds)).SendAsync("messageUpdated", message, cancellationToken);

    public Task PublishMessageDeletedAsync(int conversationId, IReadOnlyList<int> memberEmployeeIds, long messageId, CancellationToken cancellationToken = default) =>
        memberEmployeeIds.Count == 0
            ? Task.CompletedTask
            : hub.Clients.Groups(GroupsFor(memberEmployeeIds)).SendAsync("messageDeleted", new { conversationId, messageId }, cancellationToken);

    public Task PublishReactionsUpdatedAsync(int conversationId, IReadOnlyList<int> memberEmployeeIds, long messageId, IReadOnlyList<ChatReactionDto> reactions, CancellationToken cancellationToken = default) =>
        memberEmployeeIds.Count == 0
            ? Task.CompletedTask
            : hub.Clients.Groups(GroupsFor(memberEmployeeIds)).SendAsync("reactionsUpdated", new { conversationId, messageId, reactions }, cancellationToken);

    public Task PublishReadReceiptAsync(int conversationId, IReadOnlyList<int> memberEmployeeIds, int readerEmployeeId, long lastReadMessageId, DateTime readAtUtc, CancellationToken cancellationToken = default) =>
        memberEmployeeIds.Count == 0
            ? Task.CompletedTask
            : hub.Clients.Groups(GroupsFor(memberEmployeeIds)).SendAsync("readReceiptUpdated", new { conversationId, readerEmployeeId, lastReadMessageId, readAtUtc }, cancellationToken);

    public Task PublishConversationUpdatedAsync(int conversationId, IReadOnlyList<int> memberEmployeeIds, string eventType, CancellationToken cancellationToken = default) =>
        memberEmployeeIds.Count == 0
            ? Task.CompletedTask
            : hub.Clients.Groups(GroupsFor(memberEmployeeIds)).SendAsync("conversationUpdated", new { conversationId, eventType }, cancellationToken);

    public Task PublishPresenceChangedAsync(int employeeId, PresenceStatus status, DateTime lastSeenAtUtc, CancellationToken cancellationToken = default) =>
        hub.Clients.Group(TeamsHub.PresenceGroup).SendAsync("presenceChanged", new { employeeId, status, lastSeenAtUtc }, cancellationToken);
}
