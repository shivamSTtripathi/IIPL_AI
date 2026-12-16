using IIPL.Domain.Common;

namespace IIPL.Domain.Leave;

/// <summary>Recurring birthday rules. Birthdays are computed from Employee.DateOfBirth; nothing is created per year in advance.</summary>
public static class BirthdayCalendar
{
    /// <summary>
    /// The date the birthday is celebrated in <paramref name="year"/>. Someone born on 29 February celebrates on 28 February in a
    /// non-leap year.
    /// </summary>
    public static DateOnly CelebrationDate(DateOnly dateOfBirth, int year) =>
        dateOfBirth is { Month: 2, Day: 29 } && !DateTime.IsLeapYear(year)
            ? new DateOnly(year, 2, 28)
            : new DateOnly(year, dateOfBirth.Month, dateOfBirth.Day);

    public static bool IsBirthday(DateOnly dateOfBirth, DateOnly date) => CelebrationDate(dateOfBirth, date.Year) == date;

    /// <summary>Positive greetings shown with the birthday message.</summary>
    public static IReadOnlyList<string> Quotes { get; } =
    [
        "Wishing you a wonderful year filled with happiness, success, and new achievements!",
        "Wishing you a day filled with happiness and a year filled with success. Happy Birthday!",
        "May this new year of your life bring exciting opportunities and great achievements. Happy Birthday!",
        "Another year, another opportunity to achieve greatness. Have a fantastic birthday!",
    ];

    /// <summary>Stable quote choice for an employee and year, so a page refresh does not change the message.</summary>
    public static int QuoteIndexFor(int employeeId, int year) => (int)(((long)employeeId * 31 + year) % Quotes.Count);

    public static string Greeting(string name, int quoteIndex) =>
        $"🎉 Happy Birthday, {name}! {Quotes[((quoteIndex % Quotes.Count) + Quotes.Count) % Quotes.Count]}";
}

/// <summary>Marks that an employee's birthday was celebrated in a year. Unique per (employee, year), so greetings are never duplicated.</summary>
public sealed class BirthdayGreeting : Entity<long>
{
    private BirthdayGreeting() { }

    public BirthdayGreeting(int employeeId, int year, DateOnly celebrationDate, int quoteIndex, DateTime createdAtUtc)
    {
        if (celebrationDate.Year != year)
        {
            throw new DomainException("The celebration date must be in the given year.");
        }

        EmployeeId = employeeId;
        Year = year;
        CelebrationDate = celebrationDate;
        QuoteIndex = quoteIndex;
        CreatedAtUtc = createdAtUtc;
    }

    public int EmployeeId { get; private set; }
    public int Year { get; private set; }
    public DateOnly CelebrationDate { get; private set; }
    public int QuoteIndex { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
}
