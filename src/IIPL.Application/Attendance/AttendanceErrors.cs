using IIPL.Shared.Results;

namespace IIPL.Application.Attendance;

public static class AttendanceErrors
{
    public static readonly Error ConsentRequired = Error.Validation("Attendance.ConsentRequired",
        "Please read and acknowledge the location privacy notice before your first check-in.");
    public static readonly Error EmployeeInactive = Error.Forbidden("Attendance.EmployeeInactive",
        "Your employment status does not allow attendance marking. Contact HR.");
    public static readonly Error AlreadyCheckedIn = Error.Conflict("Attendance.AlreadyCheckedIn",
        "You are already checked in. Check out before checking in again.");
    public static readonly Error NotCheckedIn = Error.Conflict("Attendance.NotCheckedIn", "You are not checked in.");
    public static readonly Error NoOfficeAssigned = Error.Validation("Attendance.NoOfficeAssigned",
        "No active office location is assigned to you. Contact HR or an administrator.");
    public static readonly Error LocationRequired = Error.Validation("Attendance.LocationRequired",
        "Office check-in needs your location. Allow location access in your browser and try again.");
    public static readonly Error MethodNotAllowed = Error.Forbidden("Attendance.MethodNotAllowed",
        "Your attendance policy does not allow this attendance method.");
    public static readonly Error OffDayNotAllowed = Error.Validation("Attendance.OffDayNotAllowed",
        "Your attendance policy does not allow check-in on a weekly off.");
    public static readonly Error UseFieldWorkflow = Error.Validation("Attendance.UseFieldWorkflow",
        "Field check-ins are made from a field assignment, not the office check-in button.");

    public static Error OutsideGeofence(decimal distance, int radius) => Error.Validation("Attendance.OutsideGeofence",
        $"You are about {distance:0} m from the office, outside the {radius} m office area. Office check-in is only possible at the office. " +
        "If you are working in the field, check in from your field assignment.");

    public static readonly Error FieldLocationRequired = Error.Validation("Field.LocationRequired",
        "A field visit punch needs your location. Allow location access in your browser and try again.");

    public static Error OutsideFieldLocation(decimal distance, string destination, int radius) => Error.Validation("Field.OutsideVisitLocation",
        $"You are about {distance:0} m from {destination}. You can punch in or out for this field visit only within {radius} m of the visit location.");

    public static Error TooSoon(int minutes) => Error.Validation("Attendance.TooSoon",
        $"Check-out is possible {minutes} minute(s) after check-in.");
}
