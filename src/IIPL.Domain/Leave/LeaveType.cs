using System.Text.RegularExpressions;
using IIPL.Domain.Common;

namespace IIPL.Domain.Leave;

/// <summary>Configurable rules of a leave type. Nothing about a leave type is hard-coded: HR / Super Admin edit these in Leave Settings.</summary>
public sealed record LeaveTypeRules
{
    public bool IsPaid { get; init; } = true;

    /// <summary>False for types such as Unpaid Leave: no entitlement, no balance, days are only counted.</summary>
    public bool TracksBalance { get; init; } = true;

    public bool AllowHalfDay { get; init; } = true;

    /// <summary>Weekly offs (Sunday) inside the range are not charged. False applies the "sandwich" rule.</summary>
    public bool ExcludeWeeklyOffs { get; init; } = true;

    /// <summary>Company holidays inside the range are not charged.</summary>
    public bool ExcludeHolidays { get; init; } = true;

    /// <summary>A supporting document is always required.</summary>
    public bool RequiresAttachment { get; init; }

    /// <summary>A supporting document is required when the chargeable days exceed this number (e.g. sick leave over 2 days).</summary>
    public int? AttachmentRequiredAfterDays { get; init; }

    /// <summary>How many days in the past a leave may start (0 = today or later).</summary>
    public int MaxBackdatedDays { get; init; }

    /// <summary>Minimum days of notice before the leave starts (0 = none).</summary>
    public int MinNoticeDays { get; init; }

    public int? MaxConsecutiveDays { get; init; }

    public bool AllowNegativeBalance { get; init; }
}

public sealed partial class LeaveType : AuditableEntity
{
    private LeaveType() { }

    public LeaveType(string code, string name, string? description, string colorHex, int displayOrder, LeaveTypeRules rules)
    {
        Update(code, name, description, colorHex, displayOrder, rules);
        IsActive = true;
    }

    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public string ColorHex { get; private set; } = "#64748b";
    public int DisplayOrder { get; private set; }
    public bool IsActive { get; private set; }

    public bool IsPaid { get; private set; }
    public bool TracksBalance { get; private set; }
    public bool AllowHalfDay { get; private set; }
    public bool ExcludeWeeklyOffs { get; private set; }
    public bool ExcludeHolidays { get; private set; }
    public bool RequiresAttachment { get; private set; }
    public int? AttachmentRequiredAfterDays { get; private set; }
    public int MaxBackdatedDays { get; private set; }
    public int MinNoticeDays { get; private set; }
    public int? MaxConsecutiveDays { get; private set; }
    public bool AllowNegativeBalance { get; private set; }

    public LeaveTypeRules Rules => new()
    {
        IsPaid = IsPaid,
        TracksBalance = TracksBalance,
        AllowHalfDay = AllowHalfDay,
        ExcludeWeeklyOffs = ExcludeWeeklyOffs,
        ExcludeHolidays = ExcludeHolidays,
        RequiresAttachment = RequiresAttachment,
        AttachmentRequiredAfterDays = AttachmentRequiredAfterDays,
        MaxBackdatedDays = MaxBackdatedDays,
        MinNoticeDays = MinNoticeDays,
        MaxConsecutiveDays = MaxConsecutiveDays,
        AllowNegativeBalance = AllowNegativeBalance,
    };

    public void Update(string code, string name, string? description, string colorHex, int displayOrder, LeaveTypeRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        if (rules.MaxBackdatedDays is < 0 or > 365 || rules.MinNoticeDays is < 0 or > 365)
        {
            throw new DomainException("Backdated and notice days must be between 0 and 365.");
        }

        if (rules.MaxConsecutiveDays is < 1 or > 366 || rules.AttachmentRequiredAfterDays is < 0 or > 366)
        {
            throw new DomainException("Day limits must be between 1 and 366.");
        }

        if (!rules.TracksBalance && rules.IsPaid)
        {
            throw new DomainException("A paid leave type must track a balance.");
        }

        var color = Guard.Required(colorHex, nameof(ColorHex), 7);
        if (!ColorPattern().IsMatch(color))
        {
            throw new DomainException("Colour must be a hex value such as #3b82f6.");
        }

        Code = Guard.Required(code, nameof(Code), 20).ToUpperInvariant();
        Name = Guard.Required(name, nameof(Name), 100);
        Description = Guard.Optional(description, nameof(Description), 300);
        ColorHex = color.ToLowerInvariant();
        DisplayOrder = displayOrder;
        IsPaid = rules.IsPaid;
        TracksBalance = rules.TracksBalance;
        AllowHalfDay = rules.AllowHalfDay;
        ExcludeWeeklyOffs = rules.ExcludeWeeklyOffs;
        ExcludeHolidays = rules.ExcludeHolidays;
        RequiresAttachment = rules.RequiresAttachment;
        AttachmentRequiredAfterDays = rules.AttachmentRequiredAfterDays;
        MaxBackdatedDays = rules.MaxBackdatedDays;
        MinNoticeDays = rules.MinNoticeDays;
        MaxConsecutiveDays = rules.MaxConsecutiveDays;
        AllowNegativeBalance = rules.AllowNegativeBalance;
    }

    /// <summary>True if a supporting document must be attached for this many chargeable days.</summary>
    public bool NeedsAttachment(decimal chargeableDays) =>
        RequiresAttachment || (AttachmentRequiredAfterDays is { } after && chargeableDays > after);

    public void SetActive(bool isActive) => IsActive = isActive;

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex ColorPattern();
}
