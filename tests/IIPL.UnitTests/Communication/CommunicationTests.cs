using System.Text;
using IIPL.Application.Authorization;
using IIPL.Application.Communication;
using IIPL.Domain.Common;
using IIPL.Domain.Communication;

namespace IIPL.UnitTests.Communication;

public sealed class CommunicationTests
{
    [Fact]
    public void Direct_key_is_symmetric_and_self_chat_is_rejected()
    {
        Assert.Equal("12:45", ChatConversation.BuildDirectKey(45, 12));
        Assert.Equal("12:45", ChatConversation.BuildDirectKey(12, 45));
        Assert.Throws<DomainException>(() => ChatConversation.CreateDirect(7, 7));
    }

    [Fact]
    public void Group_details_cannot_be_blank_or_applied_to_direct_chat()
    {
        var direct = ChatConversation.CreateDirect(1, 2);
        Assert.Throws<DomainException>(() => direct.UpdateGroupDetails("Title", null));

        var grp = ChatConversation.CreateGroup(1, "  Engineering ", "Core team");
        Assert.Equal("Engineering", grp.Title);
        Assert.Throws<DomainException>(() => grp.UpdateGroupDetails("   ", null));
    }

    [Fact]
    public void Member_read_cursor_only_advances_forward()
    {
        var now = new DateTime(2026, 12, 15, 8, 0, 0, DateTimeKind.Utc);
        var m = new ChatConversationMember(1, 10, ConversationMemberRole.Member, now);
        m.MarkRead(100, now);
        m.MarkRead(50, now.AddMinutes(1));
        Assert.Equal(100, m.LastReadMessageId);
        Assert.Equal(now, m.LastReadAtUtc);
    }

    [Fact]
    public void Presence_tracks_multiple_connections_before_going_offline()
    {
        var now = new DateTime(2026, 12, 15, 8, 0, 0, DateTimeKind.Utc);
        var p = new ChatUserPresence(5);
        p.Connect(now);
        p.Connect(now.AddSeconds(5));
        Assert.Equal(PresenceStatus.Online, p.Status);
        Assert.Equal(2, p.ActiveConnectionCount);

        p.Disconnect(now.AddSeconds(10));
        Assert.Equal(PresenceStatus.Online, p.Status);
        Assert.Equal(1, p.ActiveConnectionCount);

        p.Disconnect(now.AddSeconds(15));
        Assert.Equal(PresenceStatus.Offline, p.Status);
        Assert.Equal(0, p.ActiveConnectionCount);
    }

    [Fact]
    public void System_messages_cannot_be_edited()
    {
        var sys = new ChatMessage(1, 2, ChatMessageType.System, "Created group");
        Assert.Throws<DomainException>(() => sys.Edit("Edited", DateTime.UtcNow));
    }

    [Fact]
    public void Report_review_requires_non_open_status()
    {
        var r = new ChatMessageReport(10, 1, 2, "Inappropriate content");
        Assert.Throws<DomainException>(() => r.Review(99, MessageReportStatus.Open, "notes", DateTime.UtcNow));
        r.Review(99, MessageReportStatus.Reviewed, "Confirmed", DateTime.UtcNow);
        Assert.Equal(MessageReportStatus.Reviewed, r.Status);
    }

    [Fact]
    public async Task File_validator_accepts_valid_signatures_and_blocks_spoofed_executables()
    {
        var opts = new TeamsOptions();

        // Valid PDF header
        await using var pdf = new MemoryStream("%PDF-1.7\n..."u8.ToArray());
        var pdfResult = await FileSignatureValidator.ValidateAsync(pdf, "report.pdf", pdf.Length, opts.MaxFileSizeBytes, opts.AllowedExtensions);
        Assert.True(pdfResult.IsValid);

        // Executable MZ header disguised as .pdf
        await using var exeAsPdf = new MemoryStream([0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00]);
        var spoofResult = await FileSignatureValidator.ValidateAsync(exeAsPdf, "invoice.pdf", exeAsPdf.Length, opts.MaxFileSizeBytes, opts.AllowedExtensions);
        Assert.False(spoofResult.IsValid);

        // Disallowed extension
        await using var txt = new MemoryStream(Encoding.UTF8.GetBytes("hello"));
        var badExt = await FileSignatureValidator.ValidateAsync(txt, "script.ps1", txt.Length, opts.MaxFileSizeBytes, opts.AllowedExtensions);
        Assert.False(badExt.IsValid);

        // Oversized file
        var tooBig = await FileSignatureValidator.ValidateAsync(pdf, "report.pdf", opts.MaxFileSizeBytes + 1, opts.MaxFileSizeBytes, opts.AllowedExtensions);
        Assert.False(tooBig.IsValid);
    }

    [Fact]
    public void Ordinary_employee_roles_never_receive_monitoring_permissions()
    {
        var employeeDef = SystemRoles.Defaults.First(r => r.Name == SystemRoles.Employee);
        Assert.Contains(Permissions.Teams.Access, employeeDef.Permissions);
        Assert.Contains(Permissions.Teams.SendMessages, employeeDef.Permissions);
        Assert.DoesNotContain(Permissions.Teams.ViewAllConversations, employeeDef.Permissions);
        Assert.DoesNotContain(Permissions.Teams.ViewDepartmentConversations, employeeDef.Permissions);
        Assert.DoesNotContain(Permissions.Teams.ViewConversationAttachments, employeeDef.Permissions);
        Assert.DoesNotContain(Permissions.Teams.ExportCommunicationRecords, employeeDef.Permissions);
        Assert.DoesNotContain(Permissions.Teams.ViewCommunicationAuditLogs, employeeDef.Permissions);

        // Administrator does not automatically receive export permission unless explicitly assigned.
        var adminDef = SystemRoles.Defaults.First(r => r.Name == SystemRoles.Administrator);
        Assert.Contains(Permissions.Teams.ViewAllConversations, adminDef.Permissions);
        Assert.DoesNotContain(Permissions.Teams.ExportCommunicationRecords, adminDef.Permissions);
    }
}
