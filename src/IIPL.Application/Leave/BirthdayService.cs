using IIPL.Application.Abstractions;
using IIPL.Application.Notifications;
using IIPL.Domain.Leave;
using IIPL.Domain.Notifications;
using IIPL.Domain.Organization;
using IIPL.Shared.Results;
using IIPL.Shared.Time;
using Microsoft.EntityFrameworkCore;
using P = IIPL.Application.Authorization.Permissions;

namespace IIPL.Application.Leave;

public interface IBirthdayService
{
    /// <summary>
    /// Birthdays celebrated between two dates (at most 366 days). Visible to every employee with Leave.ViewCalendar, but only
    /// name, department and day/month are returned: never the year or the full date of birth.
    /// </summary>
    Task<Result<IReadOnlyList<BirthdayDto>>> ListAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken = default);

    /// <summary>Today's birthday greetings (IST), several people supported.</summary>
    Task<Result<IReadOnlyList<BirthdayGreetingDto>>> GetTodayGreetingsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Records today's greetings and broadcasts one notification per person. Idempotent: running it again on the same day adds nothing
    /// (unique per employee and year). Called by the daily job; needs no signed-in user. Returns the number of new greetings.
    /// </summary>
    Task<int> EnsureTodayGreetingsAsync(CancellationToken cancellationToken = default);
}

public sealed class BirthdayService(IApplicationDbContext db, LeaveAccess access, INotificationService notifications) : IBirthdayService
{
    private const int MaxRangeDays = 366;

    public async Task<Result<IReadOnlyList<BirthdayDto>>> ListAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
    {
        if (!await access.HasAsync(P.Leave.ViewCalendar, cancellationToken))
        {
            return LeaveErrors.Forbidden;
        }

        if (to < from || to.DayNumber - from.DayNumber >= MaxRangeDays)
        {
            return LeaveErrors.Rule("Choose a date range of up to one year.");
        }

        var people = await CurrentEmployeesWithBirthdayAsync(cancellationToken);
        var today = access.Today;
        var result = new List<BirthdayDto>();
        foreach (var p in people)
        {
            for (var year = from.Year; year <= to.Year; year++)
            {
                var date = BirthdayCalendar.CelebrationDate(p.DateOfBirth, year);
                if (date >= from && date <= to)
                {
                    result.Add(new BirthdayDto(p.Id, p.Name, p.Department, date.Month, date.Day, date, date == today));
                }
            }
        }

        return result.OrderBy(b => b.CelebrationDate).ThenBy(b => b.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<Result<IReadOnlyList<BirthdayGreetingDto>>> GetTodayGreetingsAsync(CancellationToken cancellationToken = default)
    {
        if (!await access.HasAsync(P.Leave.ViewCalendar, cancellationToken))
        {
            return LeaveErrors.Forbidden;
        }

        var today = access.Today;
        var people = await CurrentEmployeesWithBirthdayAsync(cancellationToken);
        return people.Where(p => BirthdayCalendar.IsBirthday(p.DateOfBirth, today))
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(p => new BirthdayGreetingDto(p.Id, p.Name, BirthdayCalendar.Greeting(p.Name, BirthdayCalendar.QuoteIndexFor(p.Id, today.Year))))
            .ToList();
    }

    public async Task<int> EnsureTodayGreetingsAsync(CancellationToken cancellationToken = default)
    {
        var settings = await access.SettingsAsync(cancellationToken);
        if (!settings.BirthdayGreetingsEnabled)
        {
            return 0;
        }

        var today = access.Today;
        var celebrants = (await CurrentEmployeesWithBirthdayAsync(cancellationToken)).Where(p => BirthdayCalendar.IsBirthday(p.DateOfBirth, today)).ToList();
        if (celebrants.Count == 0)
        {
            return 0;
        }

        var ids = celebrants.Select(c => c.Id).ToList();
        var done = await db.BirthdayGreetings.AsNoTracking().Where(g => g.Year == today.Year && ids.Contains(g.EmployeeId))
            .Select(g => g.EmployeeId).ToListAsync(cancellationToken);
        var added = 0;
        var expires = IndiaTime.ToUtc(today.AddDays(1), TimeOnly.MinValue);
        foreach (var c in celebrants.Where(c => !done.Contains(c.Id)))
        {
            var quote = BirthdayCalendar.QuoteIndexFor(c.Id, today.Year);
            db.BirthdayGreetings.Add(new BirthdayGreeting(c.Id, today.Year, today, quote, access.NowUtc));
            await notifications.EnqueueAsync([new NotificationRequest(null, NotificationCategory.Birthday, "🎂 Birthday today",
                BirthdayCalendar.Greeting(c.Name, quote), "/Birthdays", $"bday:{today.Year}:{c.Id}", expires)], cancellationToken);
            added++;
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return added;
        }
        catch (DbUpdateException)
        {
            // Another instance recorded the same greetings at the same moment: nothing is duplicated.
            if (db is DbContext ctx)
            {
                ctx.ChangeTracker.Clear();
            }

            return 0;
        }
    }

    private sealed record Person(int Id, string Name, string Department, DateOnly DateOfBirth);

    /// <summary>Current (not exited) employees with a recorded date of birth. The full date never leaves this service.</summary>
    private async Task<List<Person>> CurrentEmployeesWithBirthdayAsync(CancellationToken cancellationToken) =>
        await (from e in db.Employees.AsNoTracking()
               join d in db.Departments.IgnoreQueryFilters() on e.DepartmentId equals d.Id
               where e.DateOfBirth != null && e.Status != EmploymentStatus.Exited
               select new Person(e.Id, (e.FirstName + " " + e.LastName).Trim(), d.Name, e.DateOfBirth!.Value))
            .ToListAsync(cancellationToken);
}
