namespace IIPL.Application.Communication;

public sealed class TeamsOptions
{
    public const string SectionName = "Teams";

    public long MaxFileSizeBytes { get; set; } = 15 * 1024 * 1024; // 15 MB
    public string StorageRootPath { get; set; } = "App_Data/TeamsUploads";
    public int MessageEditWindowMinutes { get; set; } = 15;
    public int MessageDeleteWindowMinutes { get; set; } = 60;
    public int DefaultRetentionDays { get; set; } = 365;
    public string[] AllowedExtensions { get; set; } =
    [
        ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx",
        ".png", ".jpg", ".jpeg", ".webp", ".txt", ".csv",
    ];
}
