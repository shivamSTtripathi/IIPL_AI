using System.Globalization;
using System.Security.Cryptography;
using IIPL.Application.Leave;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace IIPL.Infrastructure.Leave;

/// <summary>
/// Stores leave documents on disk outside wwwroot (App_Data/LeaveUploads by default) under opaque GUID keys. Files are only ever
/// streamed through an action that checks access, never served by URL. Same approach as the Teams attachment store.
/// </summary>
public sealed class LocalLeaveFileStorage(IOptions<LeaveOptions> options, IHostEnvironment environment) : ILeaveFileStorage
{
    private string RootDirectory
    {
        get
        {
            var configured = string.IsNullOrWhiteSpace(options.Value.StorageRootPath) ? "App_Data/LeaveUploads" : options.Value.StorageRootPath;
            var full = Path.IsPathRooted(configured)
                ? Path.GetFullPath(configured)
                : Path.GetFullPath(Path.Combine(environment.ContentRootPath, configured));
            Directory.CreateDirectory(full);
            return full;
        }
    }

    public async Task<StoredLeaveFile> SaveAsync(string originalFileName, Stream content, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        var ext = Path.GetExtension(originalFileName).ToLowerInvariant();
        var key = $"{DateTime.UtcNow.ToString("yyyyMM", CultureInfo.InvariantCulture)}/{Guid.NewGuid():N}{ext}";
        var physicalPath = ResolvePath(key);
        Directory.CreateDirectory(Path.GetDirectoryName(physicalPath)!);
        if (content.CanSeek)
        {
            content.Position = 0;
        }

        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long total = 0;
        var buffer = new byte[81920];
        await using (var fs = new FileStream(physicalPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
        {
            int read;
            while ((read = await content.ReadAsync(buffer, cancellationToken)) > 0)
            {
                await fs.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                sha.AppendData(buffer, 0, read);
                total += read;
            }
        }

        return new StoredLeaveFile(key, Convert.ToHexStringLower(sha.GetHashAndReset()), total);
    }

    public Task<Stream?> OpenReadAsync(string storageKey, CancellationToken cancellationToken = default)
    {
        var physicalPath = ResolvePath(storageKey);
        return Task.FromResult<Stream?>(File.Exists(physicalPath)
            ? new FileStream(physicalPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true)
            : null);
    }

    public Task DeleteIfExistsAsync(string storageKey, CancellationToken cancellationToken = default)
    {
        var physicalPath = ResolvePath(storageKey);
        if (File.Exists(physicalPath))
        {
            File.Delete(physicalPath);
        }

        return Task.CompletedTask;
    }

    private string ResolvePath(string storageKey)
    {
        var root = RootDirectory;
        var combined = Path.GetFullPath(Path.Combine(root, storageKey.Replace('/', Path.DirectorySeparatorChar)));
        if (!combined.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Invalid storage key.");
        }

        return combined;
    }
}
