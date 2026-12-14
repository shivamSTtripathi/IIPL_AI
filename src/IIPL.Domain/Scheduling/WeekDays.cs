namespace IIPL.Domain.Scheduling;

[Flags]
public enum WeekDays
{
    None = 0,
    Sunday = 1,
    Monday = 2,
    Tuesday = 4,
    Wednesday = 8,
    Thursday = 16,
    Friday = 32,
    Saturday = 64,
}

public static class WeekDaysExtensions
{
    public static WeekDays ToFlag(this DayOfWeek day) => (WeekDays)(1 << (int)day);

    public static bool Contains(this WeekDays days, DayOfWeek day) => (days & day.ToFlag()) != 0;
}
