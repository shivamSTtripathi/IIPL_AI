using System.Globalization;
using IIPL.Application.Abstractions;
using IIPL.Application.Common;
using IIPL.Application.Communication;
using IIPL.Domain.Communication;
using IIPL.Domain.Leave;
using IIPL.Shared.Results;
using Microsoft.EntityFrameworkCore;
using P = IIPL.Application.Authorization.Permissions;

namespace IIPL.Application.Leave;

/// <summary>Where leave attachments are kept. Configured in the "Leave" section of appsettings.</summary>
public sealed class LeaveOptions
{
    public const string SectionName = "Leave";

    /// <summary>Folder for supporting documents, outside wwwroot. Relative paths are under the app's content root.</summary>
    public string? StorageRootPath { get; set; }
}

public sealed record StoredLeaveFile(string StorageKey, string Sha256Hash, long SizeBytes);

/// <summary>Private file store for leave attachments. Files are never served from a public URL.</summary>
public interface ILeaveFileStorage
{
    Task<StoredLeaveFile> SaveAsync(string originalFileName, Stream content, CancellationToken cancellationToken = default);
    Task<Stream?> OpenReadAsync(string storageKey, CancellationToken cancellationToken = default);
    Task DeleteIfExistsAsync(string storageKey, CancellationToken cancellationToken = default);
}

/// <summary>An uploaded file as received from the browser. The stream must be seekable.</summary>
public sealed record LeaveFileUpload(string FileName, string? ContentType, long Length, Stream Content);

public sealed record LeaveAttachmentDto(int Id, string FileName, string ContentType, long SizeBytes, string? UploadedBy, DateTime UploadedAtUtc, bool CanPreview);

/// <summary>What may be uploaded, from Leave Settings. Shown next to the file picker.</summary>
public sealed record LeaveAttachmentRulesDto(IReadOnlyList<string> Extensions, int MaxSizeMb)
{
    public string Accept => string.Join(',', Extensions);
}

public sealed record LeaveAttachmentDownload(Stream Content, string FileName, string ContentType, bool CanPreview);

/// <summary>A validated file that has been written to storage and still needs its database row.</summary>
public sealed record PreparedLeaveFile(StoredLeaveFile Stored, string FileName, string ContentType, int ScanStatus);

public interface ILeaveAttachmentService
{
    /// <summary>Adds a document to a pending application. Only the applicant, or HR who recorded it on the employee's behalf.</summary>
    Task<Result<LeaveAttachmentDto>> AddAsync(int applicationId, LeaveFileUpload file, CancellationToken cancellationToken = default);

    /// <summary>Attachments of an application: the applicant and holders of Leave.ViewAttachments only.</summary>
    Task<Result<IReadOnlyList<LeaveAttachmentDto>>> ListAsync(int applicationId, CancellationToken cancellationToken = default);

    /// <summary>Opens a document for download (same access rule as the list). Viewing someone else's document is audited.</summary>
    Task<Result<LeaveAttachmentDownload>> OpenAsync(int attachmentId, CancellationToken cancellationToken = default);

    /// <summary>Allowed file types and size limit for anyone who can apply or record leave.</summary>
    Task<LeaveAttachmentRulesDto> GetRulesAsync(CancellationToken cancellationToken = default);
}

/// <summary>Validation (extension, size, real file signature, malware scan) and storage shared by submission and later uploads.</summary>
public sealed class LeaveAttachmentStore(LeaveAccess access, ILeaveFileStorage storage, IMalwareScanner scanner)
{
    public async Task<Result<PreparedLeaveFile>> ValidateAndStoreAsync(LeaveFileUpload file, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        var settings = await access.SettingsAsync(cancellationToken);
        var maxBytes = settings.MaxAttachmentSizeMb * 1024L * 1024L;
        var (isValid, message) = await FileSignatureValidator.ValidateAsync(file.Content, file.FileName, file.Length, maxBytes,
            settings.AttachmentExtensions, cancellationToken);
        if (!isValid)
        {
            return LeaveErrors.InvalidAttachment(message ?? "This file cannot be attached.");
        }

        var ext = Path.GetExtension(file.FileName).Trim().ToLowerInvariant();
        var safeName = Path.GetFileName(file.FileName).Trim();
        var contentType = FileSignatureValidator.NormalizeContentType(ext);
        var scan = await scanner.ScanAsync(file.Content, safeName, contentType, cancellationToken);
        if (scan == AttachmentScanStatus.Quarantined)
        {
            return LeaveErrors.InvalidAttachment("The file failed the security scan and was blocked.");
        }

        if (file.Content.CanSeek)
        {
            file.Content.Position = 0;
        }

        var stored = await storage.SaveAsync(safeName, file.Content, cancellationToken);
        return new PreparedLeaveFile(stored, safeName, contentType, (int)scan);
    }

    public Task DeleteAsync(PreparedLeaveFile file, CancellationToken cancellationToken = default) =>
        storage.DeleteIfExistsAsync(file.Stored.StorageKey, cancellationToken);
}

public sealed class LeaveAttachmentService(
    IApplicationDbContext db,
    LeaveAccess access,
    LeaveAttachmentStore store,
    ILeaveFileStorage storage,
    ILeaveDirectory directory,
    IAuditService audit) : ILeaveAttachmentService
{
    public async Task<Result<LeaveAttachmentDto>> AddAsync(int applicationId, LeaveFileUpload file, CancellationToken cancellationToken = default)
    {
        if (access.UserId is not { } me)
        {
            return CommonErrors.NotAuthenticated;
        }

        var application = await db.LeaveApplications.AsNoTracking().FirstOrDefaultAsync(a => a.Id == applicationId, cancellationToken);
        if (application is null)
        {
            return CommonErrors.NotFound(nameof(LeaveApplication), applicationId);
        }

        var isOwn = application.EmployeeId == access.EmployeeId && await access.HasAsync(P.Leave.Apply, cancellationToken);
        var recordedByMe = application.SubmittedByUserId == me && await access.HasAsync(P.Leave.RecordOnBehalf, cancellationToken);
        if (!isOwn && !recordedByMe)
        {
            return LeaveErrors.NotOwnApplication;
        }

        if (application.Status != LeaveStatus.Pending)
        {
            return LeaveErrors.Rule("Documents can be added only while the application is pending.");
        }

        if (await db.LeaveAttachments.CountAsync(a => a.LeaveApplicationId == applicationId, cancellationToken) >= LeaveLimits.MaxAttachmentsPerApplication)
        {
            return LeaveErrors.Rule($"An application can have at most {LeaveLimits.MaxAttachmentsPerApplication} documents.");
        }

        var prepared = await store.ValidateAndStoreAsync(file, cancellationToken);
        if (prepared.IsFailure)
        {
            return prepared.Error;
        }

        var p = prepared.Value;
        try
        {
            var entity = new LeaveAttachment(applicationId, p.FileName, p.Stored.StorageKey, p.ContentType, p.Stored.SizeBytes, p.Stored.Sha256Hash,
                p.ScanStatus, me);
            db.LeaveAttachments.Add(entity);
            db.LeaveApprovalActions.Add(new LeaveApprovalAction(applicationId, LeaveApprovalActionType.AttachmentAdded, application.Status,
                application.Status, me, access.EmployeeId, access.UserName, p.FileName, access.NowUtc, access.IpAddress));
            audit.Add("Leave.AttachmentAdded", nameof(LeaveApplication), Id(applicationId), newValues: new { p.FileName, p.ContentType, p.Stored.SizeBytes });
            await db.SaveChangesAsync(cancellationToken);
            return new LeaveAttachmentDto(entity.Id, entity.OriginalFileName, entity.ContentType, entity.SizeBytes, access.UserName, entity.CreatedAtUtc,
                FileSignatureValidator.CanPreview(Path.GetExtension(entity.OriginalFileName)));
        }
        catch
        {
            await store.DeleteAsync(p, CancellationToken.None);
            throw;
        }
    }

    public async Task<Result<IReadOnlyList<LeaveAttachmentDto>>> ListAsync(int applicationId, CancellationToken cancellationToken = default)
    {
        var application = await db.LeaveApplications.AsNoTracking().FirstOrDefaultAsync(a => a.Id == applicationId, cancellationToken);
        if (application is null)
        {
            return CommonErrors.NotFound(nameof(LeaveApplication), applicationId);
        }

        if (!await CanViewAsync(application, cancellationToken))
        {
            return LeaveErrors.AttachmentsNotVisible;
        }

        var rows = await db.LeaveAttachments.AsNoTracking().Where(a => a.LeaveApplicationId == applicationId).OrderBy(a => a.Id).ToListAsync(cancellationToken);
        var names = await directory.GetUserDisplayNamesAsync([.. rows.Where(r => r.UploadedByUserId.HasValue).Select(r => r.UploadedByUserId!.Value).Distinct()],
            cancellationToken);
        return rows.Select(r => new LeaveAttachmentDto(r.Id, r.OriginalFileName, r.ContentType, r.SizeBytes,
                r.UploadedByUserId is { } u && names.TryGetValue(u, out var n) ? n : null, r.CreatedAtUtc,
                FileSignatureValidator.CanPreview(Path.GetExtension(r.OriginalFileName))))
            .ToList();
    }

    public async Task<Result<LeaveAttachmentDownload>> OpenAsync(int attachmentId, CancellationToken cancellationToken = default)
    {
        var attachment = await db.LeaveAttachments.AsNoTracking().FirstOrDefaultAsync(a => a.Id == attachmentId, cancellationToken);
        if (attachment is null)
        {
            return CommonErrors.NotFound(nameof(LeaveAttachment), attachmentId);
        }

        var application = await db.LeaveApplications.AsNoTracking().FirstAsync(a => a.Id == attachment.LeaveApplicationId, cancellationToken);
        if (!await CanViewAsync(application, cancellationToken))
        {
            return LeaveErrors.AttachmentsNotVisible;
        }

        var stream = await storage.OpenReadAsync(attachment.StorageKey, cancellationToken);
        if (stream is null)
        {
            return CommonErrors.NotFound(nameof(LeaveAttachment), attachmentId);
        }

        if (application.EmployeeId != access.EmployeeId)
        {
            // Supporting documents may be medical: every view by someone other than the applicant is recorded.
            audit.Add("Leave.AttachmentViewed", nameof(LeaveAttachment), Id(attachmentId),
                newValues: new { application.ApplicationNumber, attachment.OriginalFileName });
            await db.SaveChangesAsync(cancellationToken);
        }

        return new LeaveAttachmentDownload(stream, attachment.OriginalFileName, attachment.ContentType,
            FileSignatureValidator.CanPreview(Path.GetExtension(attachment.OriginalFileName)));
    }

    public async Task<LeaveAttachmentRulesDto> GetRulesAsync(CancellationToken cancellationToken = default)
    {
        var settings = await access.SettingsAsync(cancellationToken);
        return new LeaveAttachmentRulesDto(settings.AttachmentExtensions, settings.MaxAttachmentSizeMb);
    }

    private async Task<bool> CanViewAsync(LeaveApplication application, CancellationToken cancellationToken) =>
        (application.EmployeeId == access.EmployeeId && access.EmployeeId.HasValue)
        || await access.HasAsync(P.Leave.ViewAttachments, cancellationToken);

    private static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);
}

public static class LeaveLimits
{
    public const int MaxAttachmentsPerApplication = 5;
}
