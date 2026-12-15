using System.Security.Cryptography;
using IIPL.Application.Communication;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace IIPL.Infrastructure.Communication;

/// <summary>Stores chat attachments outside wwwroot under opaque GUID storage keys.</summary>
public sealed class LocalChatFileStorage(IOptions<TeamsOptions> options, IHostEnvironment environment) : IChatFileStorage
{
    private string RootDirectory
    {
        get
        {
            var configured = string.IsNullOrWhiteSpace(options.Value.StorageRootPath)
                ? "App_Data/TeamsUploads"
                : options.Value.StorageRootPath;
            var full = Path.IsPathRooted(configured)
                ? Path.GetFullPath(configured)
                : Path.GetFullPath(Path.Combine(environment.ContentRootPath, configured));
            Directory.CreateDirectory(full);
            return full;
        }
    }

    public async Task<StoredChatFile> SaveAsync(string originalFileName, Stream content, CancellationToken cancellationToken = default)
    {
        var ext = Path.GetExtension(originalFileName).ToLowerInvariant();
        var subDir = DateTime.UtcNow.ToString("yyyyMM", System.Globalization.CultureInfo.InvariantCulture);
        var key = $"{subDir}/{Guid.NewGuid():N}{ext}";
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

        var hashHex = Convert.ToHexStringLower(sha.GetHashAndReset());
        return new StoredChatFile(key, hashHex, total);
    }

    public Task<Stream?> OpenReadAsync(string storageKey, CancellationToken cancellationToken = default)
    {
        var physicalPath = ResolvePath(storageKey);
        if (!File.Exists(physicalPath))
        {
            return Task.FromResult<Stream?>(null);
        }

        Stream stream = new FileStream(physicalPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        return Task.FromResult<Stream?>(stream);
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
