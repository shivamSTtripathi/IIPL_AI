using IIPL.Domain.Assistant;
using IIPL.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace IIPL.Infrastructure.Persistence.Configurations;

internal sealed class AssistantConversationConfiguration : IEntityTypeConfiguration<AssistantConversation>
{
    public void Configure(EntityTypeBuilder<AssistantConversation> b)
    {
        b.ToTable("AssistantConversations", Schemas.Assistant);
        b.ConfigureAuditable();
        b.Property(x => x.ConversationKey).HasMaxLength(AssistantConversation.KeyMaxLength).IsUnicode(false);
        b.Property(x => x.Title).HasMaxLength(AssistantConversation.TitleMaxLength);
        b.HasIndex(x => new { x.UserId, x.ConversationKey }).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(x => new { x.UserId, x.LastActivityUtc });
        b.HasIndex(x => x.ExpiresAtUtc);
        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class AssistantMessageConfiguration : IEntityTypeConfiguration<AssistantMessage>
{
    public void Configure(EntityTypeBuilder<AssistantMessage> b)
    {
        b.ToTable("AssistantMessages", Schemas.Assistant);
        b.Property(x => x.Role).HasMaxLength(AssistantMessage.RoleMaxLength).IsUnicode(false);
        b.Property(x => x.Content).HasMaxLength(AssistantMessage.ContentMaxLength);
        b.HasIndex(x => new { x.ConversationId, x.Id });
        b.HasIndex(x => new { x.UserId, x.SentAtUtc });
        b.HasOne<AssistantConversation>()
            .WithMany()
            .HasForeignKey(x => x.ConversationId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
