using IIPL.Application.Attendance;
using IIPL.Domain.Common;
using IIPL.Domain.Field;
using IIPL.Shared.Results;

namespace IIPL.Application.Field;

/// <summary>
/// A field visit with map coordinates can be punched in or out of only within
/// <see cref="FieldAssignment.PunchRadiusMeters"/> of the visit location.
/// </summary>
internal static class FieldPunchRule
{
    /// <summary>Returns the reason the punch is refused, or null when it is allowed.</summary>
    public static Error? Check(FieldAssignment assignment, GeoPoint? position)
    {
        if (assignment.Destination is null)
        {
            // No coordinates were set: the punch is recorded and left for the manager's review, as before.
            return null;
        }

        if (position is not { } point)
        {
            return AttendanceErrors.FieldLocationRequired;
        }

        return assignment.IsWithinPunchRadius(point)
            ? null
            : AttendanceErrors.OutsideFieldLocation(assignment.DistanceFromDestination(point) ?? 0, assignment.DestinationName, FieldAssignment.PunchRadiusMeters);
    }
}
