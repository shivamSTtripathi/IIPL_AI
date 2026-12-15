using IIPL.Domain.Communication;

namespace IIPL.Application.Communication;

public sealed record ColleagueDto(
    int EmployeeId,
    string EmployeeCode,
    string FullName,
    string Email,
    string DepartmentName,
    string DesignationName,
    PresenceStatus PresenceStatus,
    DateTime? LastSeenAtUtc);

public sealed record ConversationSummaryDto(
    int Id,
    ConversationType Type,
    string Title,
    string? Description,
    int? PeerEmployeeId,
    string? PeerEmployeeCode,
    string? PeerDepartment,
    PresenceStatus PeerPresence,
    DateTime? PeerLastSeenAtUtc,
    long? LastMessageId,
    DateTime? LastMessageAtUtc,
    string? LastMessagePreview,
    int UnreadCount,
    bool IsPinned,
    bool IsMuted,
    int MemberCount,
    ConversationMemberRole MyRole,
    bool OnlyAdminsCanPost,
    bool OnlyAdminsCanAddMembers,
    bool AllowFileSharing);

public sealed record ConversationMemberDto(
    int EmployeeId,
    string EmployeeCode,
    string FullName,
    string DepartmentName,
    string DesignationName,
    ConversationMemberRole Role,
    PresenceStatus PresenceStatus,
    DateTime? LastSeenAtUtc,
    DateTime JoinedAtUtc);

public sealed record ChatAttachmentDto(
    long Id,
    string OriginalFileName,
    string ContentType,
    string FileExtension,
    long FileSizeBytes,
    int UploadedByEmployeeId,
    string UploadedByName,
    DateTime CreatedAtUtc,
    bool CanPreview);

public sealed record ChatReactionDto(
    string Emoji,
    int Count,
    bool ReactedByMe,
    IReadOnlyList<string> EmployeeNames);

public sealed record ChatReplyPreviewDto(
    long Id,
    int SenderEmployeeId,
    string SenderName,
    string Body,
    bool IsDeleted);

public sealed record ChatMessageDto(
    long Id,
    int ConversationId,
    int SenderEmployeeId,
    string SenderName,
    string SenderCode,
    ChatMessageType MessageType,
    string Body,
    bool IsEdited,
    DateTime? EditedAtUtc,
    bool IsDeleted,
    bool IsFlagged,
    DateTime CreatedAtUtc,
    ChatReplyPreviewDto? ReplyTo,
    long? ForwardedFromMessageId,
    bool IsMine,
    bool CanEdit,
    bool CanDelete,
    int ReadByCount,
    IReadOnlyList<ChatAttachmentDto> Attachments,
    IReadOnlyList<ChatReactionDto> Reactions);

public sealed record ConversationDetailDto(
    ConversationSummaryDto Summary,
    IReadOnlyList<ConversationMemberDto> Members,
    IReadOnlyList<ChatAttachmentDto> SharedFiles);

public sealed record MessageSearchResultDto(
    long MessageId,
    int ConversationId,
    string ConversationTitle,
    ConversationType ConversationType,
    int SenderEmployeeId,
    string SenderName,
    string Body,
    DateTime CreatedAtUtc);

public sealed record StartDirectChatRequest(int PeerEmployeeId);

public sealed record CreateGroupChatRequest(
    string Title,
    string? Description,
    IReadOnlyList<int> MemberEmployeeIds,
    bool OnlyAdminsCanPost = false,
    bool OnlyAdminsCanAddMembers = true,
    bool AllowFileSharing = true);

public sealed record UpdateGroupRequest(
    string Title,
    string? Description,
    bool OnlyAdminsCanPost,
    bool OnlyAdminsCanAddMembers,
    bool AllowFileSharing);

public sealed record AddGroupMembersRequest(IReadOnlyList<int> EmployeeIds);
public sealed record ChangeMemberRoleRequest(ConversationMemberRole Role);
public sealed record SendMessageRequest(string? Body, long? ReplyToMessageId = null, long? ForwardedFromMessageId = null);
public sealed record EditMessageRequest(string Body);
public sealed record ToggleReactionRequest(string Emoji);
public sealed record ForwardMessageRequest(IReadOnlyList<int> TargetConversationIds);
public sealed record ReportMessageRequest(string Reason);
public sealed record SetFlagRequest(bool Value);

public sealed record UploadAttachmentCommand(
    int ConversationId,
    string? Caption,
    long? ReplyToMessageId,
    string OriginalFileName,
    string ContentType,
    long FileSizeBytes,
    Stream Content);

public sealed record AttachmentDownloadDto(
    string StorageKey,
    string OriginalFileName,
    string ContentType,
    long FileSizeBytes,
    int ConversationId,
    bool CanInlinePreview);

// Monitoring DTOs
public sealed record DepartmentChatCountDto(int DepartmentId, string DepartmentName, int ConversationCount, int MessageCount);

public sealed record MonitoringDashboardDto(
    int TotalConversations,
    int TotalMessages,
    int ActiveConversations,
    int GroupConversations,
    int TotalSharedAttachments,
    int OpenReportedMessages,
    IReadOnlyList<DepartmentChatCountDto> ByDepartment);

public sealed record MonitoringFilter(
    string? Search = null,
    int? DepartmentId = null,
    int? EmployeeId = null,
    ConversationType? Type = null,
    DateOnly? From = null,
    DateOnly? To = null,
    bool? FlaggedOnly = null,
    int Page = 1,
    int PageSize = 25);

public sealed record MonitoringConversationDto(
    int Id,
    ConversationType Type,
    string Title,
    string? Description,
    int MemberCount,
    int MessageCount,
    int AttachmentCount,
    int OpenReportsCount,
    DateTime? LastMessageAtUtc,
    string? LastMessagePreview,
    IReadOnlyList<string> ParticipantNames,
    IReadOnlyList<string> DepartmentNames);

public sealed record MonitoringInspectionDto(
    MonitoringConversationDto Conversation,
    IReadOnlyList<ConversationMemberDto> Members,
    IReadOnlyList<ChatMessageDto> Messages,
    IReadOnlyList<ChatAttachmentDto> Attachments);

public sealed record MonitoringReportDto(
    int Id,
    long MessageId,
    int ConversationId,
    string ConversationTitle,
    int SenderEmployeeId,
    string SenderName,
    string MessageBody,
    DateTime MessageCreatedAtUtc,
    int ReportedByEmployeeId,
    string ReportedByName,
    string Reason,
    MessageReportStatus Status,
    int? ReviewedByUserId,
    DateTime? ReviewedAtUtc,
    string? ReviewNotes,
    DateTime CreatedAtUtc);

public sealed record ReviewReportRequest(MessageReportStatus Status, string? ReviewNotes);

public sealed record CommunicationAuditFilter(
    string? Action = null,
    string? ActorUserName = null,
    int? ConversationId = null,
    DateOnly? From = null,
    DateOnly? To = null,
    int Page = 1,
    int PageSize = 50);

public sealed record CommunicationAuditDto(
    long Id,
    DateTime OccurredAtUtc,
    int ActorUserId,
    string ActorUserName,
    string Action,
    int? TargetConversationId,
    long? TargetMessageId,
    long? TargetAttachmentId,
    string? DetailsJson,
    string? IpAddress);
