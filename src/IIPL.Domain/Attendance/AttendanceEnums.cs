namespace IIPL.Domain.Attendance;

public enum AttendanceEventType
{
    CheckIn = 1,
    CheckOut = 2,
    Correction = 3,
    BiometricPunch = 4,
}

public enum AttendanceMethod
{
    OfficeGps = 1,
    Field = 2,
    Remote = 3,
    Biometric = 4,
    Manual = 5,
}

public enum GeofenceStatus
{
    Unknown = 0,
    Inside = 1,
    Outside = 2,
    NotApplicable = 3,
}

public enum VerificationStatus
{
    Verified = 1,
    LowAccuracy = 2,
    Unverified = 3,
}

/// <summary>Indicators that a submission may be unreliable. They are signals for review, not accusations.</summary>
[Flags]
public enum RiskFlags
{
    None = 0,
    LowAccuracy = 1,
    OutsideGeofence = 2,
    ImplausibleSpeed = 4,
    DeviceChanged = 8,
    ClockSkew = 16,
    NoLocation = 32,
    AwayFromDestination = 64,
}

public enum AttendanceStatus
{
    Present = 1,
    Absent = 2,
    Late = 3,
    HalfDay = 4,
    OnLeave = 5,
    WorkFromHome = 6,
    FieldDuty = 7,
    Holiday = 8,
    WeeklyOff = 9,
    PendingRegularization = 10,
    Incomplete = 11,
}
