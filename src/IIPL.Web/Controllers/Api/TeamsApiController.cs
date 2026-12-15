using IIPL.Application.Authorization;
using IIPL.Application.Communication;
using IIPL.Infrastructure.Authorization;
using IIPL.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace IIPL.Web.Controllers.Api;

[ApiController]
[Route("web-api/teams")]
[HasPermission(Permissions.Teams.Access)]
public sealed class TeamsApiController(ITeamsMessagingService teams, IChatFileStorage storage) : ControllerBase
{
    [HttpGet("unread-count")]
    public async Task<IActionResult> UnreadCount(CancellationToken ct) =>
        this.ToActionResult(await teams.GetUnreadTotalAsync(ct));

    [HttpGet("colleagues")]
    public async Task<IActionResult> Colleagues(string? search, CancellationToken ct) =>
        this.ToActionResult(await teams.SearchColleaguesAsync(search, ct));

    [HttpGet("conversations")]
    public async Task<IActionResult> Conversations(string? search, CancellationToken ct) =>
        this.ToActionResult(await teams.ListConversationsAsync(search, ct));

    [HttpGet("conversations/{id:int}")]
    public async Task<IActionResult> GetConversation(int id, CancellationToken ct) =>
        this.ToActionResult(await teams.GetConversationAsync(id, ct));

    [HttpPost("conversations/direct")]
    public async Task<IActionResult> StartDirect([FromBody] StartDirectChatRequest request, CancellationToken ct) =>
        this.ToActionResult(await teams.StartDirectChatAsync(request, ct));

    [HttpPost("conversations/group"), HasPermission(Permissions.Teams.CreateGroupChats)]
    public async Task<IActionResult> CreateGroup([FromBody] CreateGroupChatRequest request, CancellationToken ct) =>
        this.ToActionResult(await teams.CreateGroupAsync(request, ct));

    [HttpPut("conversations/{id:int}/group"), HasPermission(Permissions.Teams.ManageGroupMembers)]
    public async Task<IActionResult> UpdateGroup(int id, [FromBody] UpdateGroupRequest request, CancellationToken ct) =>
        this.ToActionResult(await teams.UpdateGroupAsync(id, request, ct));

    [HttpPost("conversations/{id:int}/members"), HasPermission(Permissions.Teams.ManageGroupMembers)]
    public async Task<IActionResult> AddMembers(int id, [FromBody] AddGroupMembersRequest request, CancellationToken ct) =>
        this.ToActionResult(await teams.AddGroupMembersAsync(id, request, ct));

    [HttpDelete("conversations/{id:int}/members/{memberEmployeeId:int}"), HasPermission(Permissions.Teams.ManageGroupMembers)]
    public async Task<IActionResult> RemoveMember(int id, int memberEmployeeId, CancellationToken ct) =>
        this.ToActionResult(await teams.RemoveGroupMemberAsync(id, memberEmployeeId, ct));

    [HttpPut("conversations/{id:int}/members/{memberEmployeeId:int}/role"), HasPermission(Permissions.Teams.ManageGroupMembers)]
    public async Task<IActionResult> ChangeRole(int id, int memberEmployeeId, [FromBody] ChangeMemberRoleRequest request, CancellationToken ct) =>
        this.ToActionResult(await teams.ChangeMemberRoleAsync(id, memberEmployeeId, request, ct));

    [HttpPost("conversations/{id:int}/leave")]
    public async Task<IActionResult> LeaveGroup(int id, CancellationToken ct) =>
        this.ToActionResult(await teams.LeaveGroupAsync(id, ct));

    [HttpPost("conversations/{id:int}/pin")]
    public async Task<IActionResult> Pin(int id, [FromBody] SetFlagRequest request, CancellationToken ct) =>
        this.ToActionResult(await teams.SetPinnedAsync(id, request.Value, ct));

    [HttpPost("conversations/{id:int}/mute")]
    public async Task<IActionResult> Mute(int id, [FromBody] SetFlagRequest request, CancellationToken ct) =>
        this.ToActionResult(await teams.SetMutedAsync(id, request.Value, ct));

    [HttpGet("conversations/{id:int}/messages")]
    public async Task<IActionResult> Messages(int id, long? beforeMessageId, int take = 50, CancellationToken ct = default) =>
        this.ToActionResult(await teams.GetMessagesAsync(id, beforeMessageId, take, ct));

    [HttpPost("conversations/{id:int}/messages"), HasPermission(Permissions.Teams.SendMessages), EnableRateLimiting("teams-send")]
    public async Task<IActionResult> SendMessage(int id, [FromBody] SendMessageRequest request, CancellationToken ct) =>
        this.ToActionResult(await teams.SendMessageAsync(id, request, ct));

    [HttpPost("conversations/{id:int}/attachments"), HasPermission(Permissions.Teams.ShareFiles), EnableRateLimiting("teams-send")]
    [RequestSizeLimit(25 * 1024 * 1024)]
    public async Task<IActionResult> UploadAttachment(int id, IFormFile? file, [FromForm] string? caption, [FromForm] long? replyToMessageId, CancellationToken ct)
    {
        if (file is null)
        {
            return BadRequest(new { title = "Please select a file to upload." });
        }

        await using var stream = file.OpenReadStream();
        var cmd = new UploadAttachmentCommand(id, caption, replyToMessageId, file.FileName, file.ContentType, file.Length, stream);
        return this.ToActionResult(await teams.SendAttachmentAsync(cmd, ct));
    }

    [HttpGet("attachments/{attachmentId:long}"), HasPermission(Permissions.Teams.DownloadSharedFiles)]
    public async Task<IActionResult> DownloadAttachment(long attachmentId, bool preview = false, CancellationToken ct = default)
    {
        var meta = await teams.GetAttachmentForDownloadAsync(attachmentId, ct);
        if (meta.IsFailure)
        {
            return this.ToActionResult(meta);
        }

        var stream = await storage.OpenReadAsync(meta.Value.StorageKey, ct);
        if (stream is null)
        {
            return NotFound();
        }

        Response.Headers["X-Content-Type-Options"] = "nosniff";
        if (preview && meta.Value.CanInlinePreview)
        {
            return File(stream, meta.Value.ContentType);
        }

        return File(stream, meta.Value.ContentType, meta.Value.OriginalFileName);
    }

    [HttpPut("messages/{messageId:long}"), HasPermission(Permissions.Teams.SendMessages)]
    public async Task<IActionResult> EditMessage(long messageId, [FromBody] EditMessageRequest request, CancellationToken ct) =>
        this.ToActionResult(await teams.EditMessageAsync(messageId, request, ct));

    [HttpDelete("messages/{messageId:long}"), HasPermission(Permissions.Teams.SendMessages)]
    public async Task<IActionResult> DeleteMessage(long messageId, CancellationToken ct) =>
        this.ToActionResult(await teams.DeleteMessageAsync(messageId, ct));

    [HttpPost("messages/{messageId:long}/reactions"), HasPermission(Permissions.Teams.SendMessages)]
    public async Task<IActionResult> ToggleReaction(long messageId, [FromBody] ToggleReactionRequest request, CancellationToken ct) =>
        this.ToActionResult(await teams.ToggleReactionAsync(messageId, request, ct));

    [HttpPost("messages/{messageId:long}/forward"), HasPermission(Permissions.Teams.SendMessages)]
    public async Task<IActionResult> ForwardMessage(long messageId, [FromBody] ForwardMessageRequest request, CancellationToken ct) =>
        this.ToActionResult(await teams.ForwardMessageAsync(messageId, request, ct));

    [HttpPost("conversations/{id:int}/read")]
    public async Task<IActionResult> MarkRead(int id, [FromQuery] long? upToMessageId, CancellationToken ct) =>
        this.ToActionResult(await teams.MarkReadAsync(id, upToMessageId, ct));

    [HttpGet("search"), HasPermission(Permissions.Teams.SearchMessages)]
    public async Task<IActionResult> Search(string q, int? conversationId, CancellationToken ct) =>
        this.ToActionResult(await teams.SearchMessagesAsync(q, conversationId, ct));

    [HttpPost("messages/{messageId:long}/report")]
    public async Task<IActionResult> Report(long messageId, [FromBody] ReportMessageRequest request, CancellationToken ct) =>
        this.ToActionResult(await teams.ReportMessageAsync(messageId, request, ct));
}
