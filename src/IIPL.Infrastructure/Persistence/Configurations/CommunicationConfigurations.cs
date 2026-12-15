using IIPL.Domain.Communication;
using IIPL.Domain.Organization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace IIPL.Infrastructure.Persistence.Configurations;

internal sealed class ChatConversationConfiguration : IEntityTypeConfiguration<ChatConversation>
{
    public void Configure(EntityTypeBuilder<ChatConversation> b)
    {
        b.ToTable("ChatConversations", Schemas.Communication);
        b.ConfigureAuditable();
        b.Property(x => x.Type).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.DirectKey).HasMaxLength(50);
        b.Property(x => x.Title).HasMaxLength(ChatConversation.TitleMaxLength);
        b.Property(x => x.Description).HasMaxLength(ChatConversation.DescriptionMaxLength);
        b.Property(x => x.LastMessagePreview).HasMaxLength(ChatConversation.PreviewMaxLength);

        b.HasIndex(x => x.DirectKey).IsUnique()
            .HasFilter("[DirectKey] IS NOT NULL AND [IsDeleted] = 0")
            .HasDatabaseName("UX_ChatConversations_DirectKey");
        b.HasIndex(x => x.LastMessageAtUtc);
        b.HasIndex(x => new { x.Type, x.IsArchived });

        b.HasOne(x => x.CreatedByEmployee).WithMany().HasForeignKey(x => x.CreatedByEmployeeId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ChatConversationMemberConfiguration : IEntityTypeConfiguration<ChatConversationMember>
{
    public void Configure(EntityTypeBuilder<ChatConversationMember> b)
    {
        b.ToTable("ChatConversationMembers", Schemas.Communication);
        b.ConfigureAuditable();
        b.Property(x => x.Role).HasConversion<string>().HasMaxLength(20);
        b.Ignore(x => x.IsActive);

        b.HasIndex(x => new { x.ConversationId, x.EmployeeId }).IsUnique()
            .HasFilter("[LeftAtUtc] IS NULL AND [IsDeleted] = 0")
            .HasDatabaseName("UX_ChatConversationMembers_Active");
        b.HasIndex(x => new { x.EmployeeId, x.LeftAtUtc, x.IsPinned });

        b.HasOne(x => x.Conversation).WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ChatGroupSettingsConfiguration : IEntityTypeConfiguration<ChatGroupSettings>
{
    public void Configure(EntityTypeBuilder<ChatGroupSettings> b)
    {
        b.ToTable("ChatGroupSettings", Schemas.Communication, t =>
            t.HasCheckConstraint("CK_ChatGroupSettings_Retention", "[RetentionDaysOverride] IS NULL OR [RetentionDaysOverride] > 0"));
        b.Property(x => x.CreatedBy).HasMaxLength(256);
        b.Property(x => x.UpdatedBy).HasMaxLength(256);
        b.Property(x => x.CreatedAtUtc).HasDefaultValueSql("SYSUTCDATETIME()");

        b.HasIndex(x => x.ConversationId).IsUnique();
        b.HasOne(x => x.Conversation).WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ChatMessageConfiguration : IEntityTypeConfiguration<ChatMessage>
{
    public void Configure(EntityTypeBuilder<ChatMessage> b)
    {
        b.ToTable("ChatMessages", Schemas.Communication);
        b.Property(x => x.MessageType).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Body).HasMaxLength(ChatMessage.BodyMaxLength);
        b.Property(x => x.CreatedBy).HasMaxLength(256);
        b.Property(x => x.UpdatedBy).HasMaxLength(256);
        b.Property(x => x.DeletedBy).HasMaxLength(256);
        b.Property(x => x.CreatedAtUtc).HasDefaultValueSql("SYSUTCDATETIME()");

        b.HasIndex(x => new { x.ConversationId, x.Id });
        b.HasIndex(x => new { x.SenderEmployeeId, x.CreatedAtUtc });
        b.HasIndex(x => new { x.IsFlagged, x.CreatedAtUtc });

        b.HasOne(x => x.Conversation).WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.SenderEmployee).WithMany().HasForeignKey(x => x.SenderEmployeeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.ReplyToMessage).WithMany().HasForeignKey(x => x.ReplyToMessageId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.ForwardedFromMessage).WithMany().HasForeignKey(x => x.ForwardedFromMessageId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ChatMessageAttachmentConfiguration : IEntityTypeConfiguration<ChatMessageAttachment>
{
    public void Configure(EntityTypeBuilder<ChatMessageAttachment> b)
    {
        b.ToTable("ChatMessageAttachments", Schemas.Communication, t =>
            t.HasCheckConstraint("CK_ChatMessageAttachments_Size", "[FileSizeBytes] > 0"));
        b.Property(x => x.StorageKey).HasMaxLength(120);
        b.Property(x => x.OriginalFileName).HasMaxLength(ChatMessageAttachment.FileNameMaxLength);
        b.Property(x => x.ContentType).HasMaxLength(ChatMessageAttachment.ContentTypeMaxLength);
        b.Property(x => x.FileExtension).HasMaxLength(20);
        b.Property(x => x.Sha256Hash).HasMaxLength(64).IsFixedLength();
        b.Property(x => x.ScanStatus).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.DeletedBy).HasMaxLength(256);

        b.HasIndex(x => x.StorageKey).IsUnique();
        b.HasIndex(x => x.MessageId);
        b.HasIndex(x => new { x.ConversationId, x.CreatedAtUtc });

        b.HasOne(x => x.Message).WithMany().HasForeignKey(x => x.MessageId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Conversation).WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.UploadedByEmployee).WithMany().HasForeignKey(x => x.UploadedByEmployeeId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ChatMessageReactionConfiguration : IEntityTypeConfiguration<ChatMessageReaction>
{
    public void Configure(EntityTypeBuilder<ChatMessageReaction> b)
    {
        b.ToTable("ChatMessageReactions", Schemas.Communication);
        b.Property(x => x.Emoji).HasMaxLength(32);

        b.HasIndex(x => new { x.MessageId, x.EmployeeId, x.Emoji }).IsUnique();

        b.HasOne(x => x.Message).WithMany().HasForeignKey(x => x.MessageId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ChatMessageReadReceiptConfiguration : IEntityTypeConfiguration<ChatMessageReadReceipt>
{
    public void Configure(EntityTypeBuilder<ChatMessageReadReceipt> b)
    {
        b.ToTable("ChatMessageReadReceipts", Schemas.Communication);

        b.HasIndex(x => new { x.MessageId, x.EmployeeId }).IsUnique();
        b.HasIndex(x => new { x.ConversationId, x.EmployeeId, x.ReadAtUtc });

        b.HasOne(x => x.Conversation).WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Message).WithMany().HasForeignKey(x => x.MessageId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ChatUserPresenceConfiguration : IEntityTypeConfiguration<ChatUserPresence>
{
    public void Configure(EntityTypeBuilder<ChatUserPresence> b)
    {
        b.ToTable("ChatUserPresences", Schemas.Communication, t =>
            t.HasCheckConstraint("CK_ChatUserPresences_Count", "[ActiveConnectionCount] >= 0"));
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);

        b.HasIndex(x => x.EmployeeId).IsUnique();
        b.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ChatMessageReportConfiguration : IEntityTypeConfiguration<ChatMessageReport>
{
    public void Configure(EntityTypeBuilder<ChatMessageReport> b)
    {
        b.ToTable("ChatMessageReports", Schemas.Communication);
        b.Property(x => x.Reason).HasMaxLength(1000);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.ReviewNotes).HasMaxLength(1000);
        b.Property(x => x.CreatedBy).HasMaxLength(256);
        b.Property(x => x.UpdatedBy).HasMaxLength(256);
        b.Property(x => x.CreatedAtUtc).HasDefaultValueSql("SYSUTCDATETIME()");

        b.HasIndex(x => new { x.Status, x.CreatedAtUtc });
        b.HasIndex(x => x.ConversationId);
        b.HasIndex(x => new { x.MessageId, x.ReportedByEmployeeId }).IsUnique();

        b.HasOne(x => x.Message).WithMany().HasForeignKey(x => x.MessageId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Conversation).WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.ReportedByEmployee).WithMany().HasForeignKey(x => x.ReportedByEmployeeId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CommunicationAuditLogConfiguration : IEntityTypeConfiguration<CommunicationAuditLog>
{
    public void Configure(EntityTypeBuilder<CommunicationAuditLog> b)
    {
        b.ToTable("CommunicationAuditLogs", Schemas.Communication);
        b.Property(x => x.ActorUserName).HasMaxLength(256);
        b.Property(x => x.Action).HasMaxLength(100);
        b.Property(x => x.DetailsJson).HasMaxLength(2000);
        b.Property(x => x.IpAddress).HasMaxLength(64);
        b.Property(x => x.UserAgent).HasMaxLength(512);
        b.Property(x => x.CorrelationId).HasMaxLength(64);

        b.HasIndex(x => x.OccurredAtUtc);
        b.HasIndex(x => new { x.ActorUserId, x.OccurredAtUtc });
        b.HasIndex(x => new { x.TargetConversationId, x.OccurredAtUtc });
    }
}
