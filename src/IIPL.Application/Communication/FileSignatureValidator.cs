using System.Text;

namespace IIPL.Application.Communication;

/// <summary>Validates file extensions and inspects actual file header signatures to prevent disguised executables.</summary>
public static class FileSignatureValidator
{
    private static readonly Dictionary<string, string> ContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = "application/pdf",
        [".doc"] = "application/msword",
        [".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        [".xls"] = "application/vnd.ms-excel",
        [".xlsx"] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        [".ppt"] = "application/vnd.ms-powerpoint",
        [".pptx"] = "application/vnd.openxmlformats-officedocument.presentationml.presentation",
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".webp"] = "image/webp",
        [".txt"] = "text/plain",
        [".csv"] = "text/csv",
    };

    private static readonly HashSet<string> PreviewableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".png", ".jpg", ".jpeg", ".webp", ".txt", ".csv",
    };

    public static bool CanPreview(string extension) => PreviewableExtensions.Contains(extension);

    public static string NormalizeContentType(string extension) =>
        ContentTypes.TryGetValue(extension, out var ct) ? ct : "application/octet-stream";

    public static async Task<(bool IsValid, string? ErrorMessage)> ValidateAsync(
        Stream stream,
        string originalFileName,
        long fileSizeBytes,
        long maxFileSizeBytes,
        IReadOnlyCollection<string> allowedExtensions,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(originalFileName))
        {
            return (false, "File name is required.");
        }

        if (fileSizeBytes <= 0)
        {
            return (false, "Empty files cannot be uploaded.");
        }

        if (fileSizeBytes > maxFileSizeBytes)
        {
            var mb = Math.Round(maxFileSizeBytes / (1024d * 1024d), 1);
            return (false, $"File exceeds the maximum allowed size of {mb} MB.");
        }

        var ext = Path.GetExtension(originalFileName).Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(ext) || !allowedExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
        {
            return (false, $"File type '{ext}' is not permitted.");
        }

        if (!stream.CanSeek)
        {
            return (false, "Uploaded stream is not seekable.");
        }

        stream.Position = 0;
        var header = new byte[Math.Min(512, (int)Math.Min(fileSizeBytes, 512))];
        var read = await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken);
        stream.Position = 0;

        if (read == 0)
        {
            return (false, "Empty files cannot be uploaded.");
        }

        // Reject PE/MZ, ELF, Mach-O, or shebang executables regardless of extension.
        if ((read >= 2 && header[0] == 0x4D && header[1] == 0x5A) ||
            (read >= 4 && header[0] == 0x7F && header[1] == 0x45 && header[2] == 0x4C && header[3] == 0x46))
        {
            return (false, "Executable files are not permitted.");
        }

        var valid = ext switch
        {
            ".pdf" => read >= 4 && header[0] == 0x25 && header[1] == 0x50 && header[2] == 0x44 && header[3] == 0x46, // %PDF
            ".png" => read >= 8 && header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47 &&
                      header[4] == 0x0D && header[5] == 0x0A && header[6] == 0x1A && header[7] == 0x0A,
            ".jpg" or ".jpeg" => read >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF,
            ".webp" => read >= 12 &&
                       header[0] == 0x52 && header[1] == 0x49 && header[2] == 0x46 && header[3] == 0x46 && // RIFF
                       header[8] == 0x57 && header[9] == 0x45 && header[10] == 0x42 && header[11] == 0x50, // WEBP
            ".docx" or ".xlsx" or ".pptx" => read >= 4 && header[0] == 0x50 && header[1] == 0x4B &&
                                             (header[2] == 0x03 || header[2] == 0x05 || header[2] == 0x07), // ZIP PK
            ".doc" or ".xls" or ".ppt" => read >= 8 &&
                                          header[0] == 0xD0 && header[1] == 0xCF && header[2] == 0x11 && header[3] == 0xE0 &&
                                          header[4] == 0xA1 && header[5] == 0xB1 && header[6] == 0x1A && header[7] == 0xE1, // OLE2 CFBF
            ".txt" or ".csv" => IsLikelyText(header.AsSpan(0, read)),
            _ => false,
        };

        return valid ? (true, null) : (false, $"File content does not match the '{ext}' file format.");
    }

    private static bool IsLikelyText(ReadOnlySpan<byte> sample)
    {
        for (var i = 0; i < sample.Length; i++)
        {
            if (sample[i] == 0)
            {
                return false;
            }
        }

        try
        {
            _ = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(sample);
            return true;
        }
        catch (DecoderFallbackException)
        {
            // Also accept plain ASCII/ANSI text without null bytes
            return sample.ToArray().All(b => b >= 0x09);
        }
    }
}
