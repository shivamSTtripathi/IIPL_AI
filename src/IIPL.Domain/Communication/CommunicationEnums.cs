namespace IIPL.Domain.Communication;

public enum ConversationType
{
    Direct = 1,
    Group = 2,
}

public enum ConversationMemberRole
{
    Owner = 1,
    Admin = 2,
    Member = 3,
}

public enum ChatMessageType
{
    Text = 1,
    File = 2,
    System = 3,
}

public enum PresenceStatus
{
    Offline = 0,
    Online = 1,
    Away = 2,
}

public enum AttachmentScanStatus
{
    Skipped = 0,
    Clean = 1,
    Quarantined = 2,
}

public enum MessageReportStatus
{
    Open = 1,
    Reviewed = 2,
    Dismissed = 3,
}
