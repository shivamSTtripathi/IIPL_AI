using IIPL.Domain.Common;
using IIPL.Domain.Scheduling;

namespace IIPL.Domain.Leave;

/// <summary>Module-wide settings, kept in a single row (Id = 1) and edited in Leave Settings. The leave year is the calendar year.</summary>
public sealed class LeaveSettings : AuditableEntity
{
    public const int SingletonId = 1;
    public const int MaxAttachmentSizeLimitMb = 25;

    private LeaveSettings() { }

    public static LeaveSettings CreateDefault()
    {
        var settings = new LeaveSettings { Id = SingletonId };
        settings.Update(WeekDays.Sunday, pendingReservesBalance: true, maxAttachmentSizeMb: 5, ".pdf,.jpg,.jpeg,.png", "LV",
            birthdayGreetingsEnabled: true, upcomingLeaveReminderDays: 1);
        return settings;
    }

    /// <summary>Weekly offs of the organization calendar used for monthly working days (Sunday by default).</summary>
    public WeekDays OrganizationWeeklyOffDays { get; private set; }

    /// <summary>Pending applications hold balance so it cannot be booked twice.</summary>
    public bool PendingReservesBalance { get; private set; }

    public int MaxAttachmentSizeMb { get; private set; }

    /// <summary>Comma-separated extensions, e.g. ".pdf,.jpg,.jpeg,.png".</summary>
    public string AllowedAttachmentExtensions { get; private set; } = string.Empty;

    /// <summary>Prefix of application numbers, e.g. "LV" gives LV-2026-000001.</summary>
    public string ApplicationNumberPrefix { get; private set; } = "LV";

    public bool BirthdayGreetingsEnabled { get; private set; }

    /// <summary>Days before an approved leave starts when the applicant is reminded (0 = no reminder).</summary>
    public int UpcomingLeaveReminderDays { get; private set; }

    private static readonly string[] SupportedExtensions = [".pdf", ".jpg", ".jpeg", ".png", ".webp", ".doc", ".docx"];

    public IReadOnlyList<string> AttachmentExtensions =>
        AllowedAttachmentExtensions.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public void Update(WeekDays organizationWeeklyOffDays, bool pendingReservesBalance, int maxAttachmentSizeMb, string allowedAttachmentExtensions,
        string applicationNumberPrefix, bool birthdayGreetingsEnabled, int upcomingLeaveReminderDays)
    {
        if (organizationWeeklyOffDays == (WeekDays)127)
        {
            throw new DomainException("At least one day of the week must be a working day.");
        }

        if (maxAttachmentSizeMb is < 1 or > MaxAttachmentSizeLimitMb)
        {
            throw new DomainException($"Attachment size limit must be between 1 and {MaxAttachmentSizeLimitMb} MB.");
        }

        if (upcomingLeaveReminderDays is < 0 or > 30)
        {
            throw new DomainException("Reminder days must be between 0 and 30.");
        }

        var extensions = Guard.Required(allowedAttachmentExtensions, nameof(AllowedAttachmentExtensions), 200)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(e => e.StartsWith('.') ? e.ToLowerInvariant() : "." + e.ToLowerInvariant())
            .Distinct()
            .ToList();
        if (extensions.Count == 0 || extensions.Any(e => !SupportedExtensions.Contains(e)))
        {
            throw new DomainException("Allowed attachment types must be chosen from: " + string.Join(", ", SupportedExtensions) + ".");
        }

        var prefix = Guard.Required(applicationNumberPrefix, nameof(ApplicationNumberPrefix), 8).ToUpperInvariant();
        if (!prefix.All(char.IsAsciiLetterOrDigit))
        {
            throw new DomainException("The application number prefix may contain letters and digits only.");
        }

        OrganizationWeeklyOffDays = organizationWeeklyOffDays;
        PendingReservesBalance = pendingReservesBalance;
        MaxAttachmentSizeMb = maxAttachmentSizeMb;
        AllowedAttachmentExtensions = string.Join(',', extensions);
        ApplicationNumberPrefix = prefix;
        BirthdayGreetingsEnabled = birthdayGreetingsEnabled;
        UpcomingLeaveReminderDays = upcomingLeaveReminderDays;
    }

    public string FormatApplicationNumber(int year, long sequence) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{ApplicationNumberPrefix}-{year}-{sequence:D6}");
}
