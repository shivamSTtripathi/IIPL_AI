using IIPL.Domain.Common;

namespace IIPL.Domain.Scheduling;

public enum OutsideGeofenceAction
{
    /// <summary>Office check-in outside the geofence is refused; employee is directed to field/remote workflows.</summary>
    Reject = 1,

    /// <summary>Office check-in outside the geofence is recorded as Unverified with a risk flag.</summary>
    AllowWithFlag = 2,
}

/// <summary>Which attendance methods an employee may use and how exceptions are treated.</summary>
public sealed class AttendancePolicy : AuditableEntity
{
    private AttendancePolicy() { }

    public AttendancePolicy(string name, bool allowOfficeGps, bool allowField, bool allowRemote, OutsideGeofenceAction outsideGeofenceAction,
        bool allowCheckInOnOffDays, int minMinutesBetweenCheckInAndOut)
    {
        Update(name, allowOfficeGps, allowField, allowRemote, outsideGeofenceAction, allowCheckInOnOffDays, minMinutesBetweenCheckInAndOut);
        IsActive = true;
    }

    public string Name { get; private set; } = string.Empty;
    public bool AllowOfficeGps { get; private set; }
    public bool AllowField { get; private set; }
    public bool AllowRemote { get; private set; }
    public OutsideGeofenceAction OutsideGeofenceAction { get; private set; }
    public bool AllowCheckInOnOffDays { get; private set; }
    public int MinMinutesBetweenCheckInAndOut { get; private set; }
    public bool IsDefault { get; private set; }
    public bool IsActive { get; private set; }

    public static AttendancePolicy CreateStandardOffice() =>
        new("Standard Office Policy", allowOfficeGps: true, allowField: false, allowRemote: false, OutsideGeofenceAction.Reject, allowCheckInOnOffDays: true, 1);

    public static AttendancePolicy CreateFieldStaff() =>
        new("Field Staff Policy", allowOfficeGps: true, allowField: true, allowRemote: false, OutsideGeofenceAction.Reject, allowCheckInOnOffDays: true, 1);

    public void Update(string name, bool allowOfficeGps, bool allowField, bool allowRemote, OutsideGeofenceAction outsideGeofenceAction,
        bool allowCheckInOnOffDays, int minMinutesBetweenCheckInAndOut)
    {
        if (minMinutesBetweenCheckInAndOut is < 0 or > 120)
        {
            throw new DomainException("Minimum minutes between check-in and check-out must be between 0 and 120.");
        }

        Name = Guard.Required(name, nameof(Name), 100);
        AllowOfficeGps = allowOfficeGps;
        AllowField = allowField;
        AllowRemote = allowRemote;
        OutsideGeofenceAction = outsideGeofenceAction;
        AllowCheckInOnOffDays = allowCheckInOnOffDays;
        MinMinutesBetweenCheckInAndOut = minMinutesBetweenCheckInAndOut;
    }

    public void MarkDefault(bool isDefault) => IsDefault = isDefault;

    public void SetActive(bool isActive) => IsActive = isActive;
}
