using IIPL.Domain.Leave;
using IIPL.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace IIPL.Infrastructure.Seeding;

/// <summary>
/// Leave module reference data, seeded in every environment (it is real company data, not sample data). Each part is seeded only when
/// its table is empty (deleted rows included), so later changes by HR are never overwritten or revived.
/// </summary>
internal sealed class LeaveReferenceDataSeeder(AppDbContext db, ILogger logger)
{
    /// <summary>IIPL holiday list 2026 (Gandhi Jayanti corrected from 2025 to 02-Oct-2026). Weekdays are derived from the dates.</summary>
    internal static readonly (DateOnly Date, string Name, string? Description, HolidayCategory Category)[] Holidays2026 =
    [
        (new DateOnly(2026, 1, 26), "Republic Day", null, HolidayCategory.National),
        (new DateOnly(2026, 3, 4), "Holi", null, HolidayCategory.Festival),
        (new DateOnly(2026, 3, 5), "Holi", "Second day of Holi", HolidayCategory.Festival),
        (new DateOnly(2026, 3, 21), "Eid ul Fitr", "Subject to moon sighting", HolidayCategory.Religious),
        (new DateOnly(2026, 8, 15), "Independence Day", null, HolidayCategory.National),
        (new DateOnly(2026, 8, 28), "Rakshabandhan", null, HolidayCategory.Festival),
        (new DateOnly(2026, 10, 2), "Gandhi Jayanti", null, HolidayCategory.National),
        (new DateOnly(2026, 10, 20), "Dussehra", null, HolidayCategory.Festival),
        (new DateOnly(2026, 11, 9), "Deepawali", null, HolidayCategory.Festival),
        (new DateOnly(2026, 11, 11), "Bhai Dooj", null, HolidayCategory.Festival),
        (new DateOnly(2026, 12, 25), "Christmas Day", null, HolidayCategory.Religious),
    ];

    /// <summary>Initial leave types. All rules stay editable in Leave Settings; entitlements start at 0 days until HR sets them.</summary>
    internal static readonly (string Code, string Name, string Color, LeaveTypeRules Rules)[] Types =
    [
        ("CL", "Casual Leave", "#3b82f6", new LeaveTypeRules()),
        ("SL", "Sick Leave", "#ef4444", new LeaveTypeRules { MaxBackdatedDays = 7 }),
        ("EL", "Earned Leave", "#10b981", new LeaveTypeRules()),
        ("PL", "Privilege Leave", "#14b8a6", new LeaveTypeRules()),
        ("EML", "Emergency Leave", "#f59e0b", new LeaveTypeRules { MaxBackdatedDays = 7 }),
        ("UL", "Unpaid Leave", "#64748b", new LeaveTypeRules { IsPaid = false, TracksBalance = false }),
        ("OTH", "Other", "#8b5cf6", new LeaveTypeRules()),
    ];

    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        if (!await db.LeaveSettings.IgnoreQueryFilters().AnyAsync(cancellationToken))
        {
            db.LeaveSettings.Add(LeaveSettings.CreateDefault());
            logger.LogInformation("Seeded default leave settings");
        }

        if (!await db.LeaveTypes.IgnoreQueryFilters().AnyAsync(cancellationToken))
        {
            var order = 10;
            foreach (var (code, name, color, rules) in Types)
            {
                db.LeaveTypes.Add(new LeaveType(code, name, null, color, order, rules));
                order += 10;
            }

            logger.LogInformation("Seeded {Count} leave types", Types.Length);
        }

        await db.SaveChangesAsync(cancellationToken);

        if (!await db.LeavePolicies.IgnoreQueryFilters().AnyAsync(cancellationToken))
        {
            var policy = new LeavePolicy("Standard Leave Policy", "Default entitlements. Set the real number of days per leave type in Leave Settings.",
                prorateForNewJoiners: true);
            policy.MarkDefault(true);
            db.LeavePolicies.Add(policy);
            await db.SaveChangesAsync(cancellationToken);

            var balanceTypes = await db.LeaveTypes.Where(t => t.TracksBalance).Select(t => t.Id).ToListAsync(cancellationToken);
            foreach (var typeId in balanceTypes)
            {
                db.LeavePolicyEntitlements.Add(new LeavePolicyEntitlement(policy.Id, typeId, 0m, AccrualMethod.Upfront, 0m));
            }

            logger.LogInformation("Seeded the default leave policy with 0-day entitlements");
        }

        if (!await db.Holidays.IgnoreQueryFilters().AnyAsync(h => h.Year == 2026, cancellationToken))
        {
            foreach (var (date, name, description, category) in Holidays2026)
            {
                db.Holidays.Add(new Holiday(date, name, description, category, isOptional: false));
            }

            logger.LogInformation("Seeded the 2026 holiday list ({Count} holidays)", Holidays2026.Length);
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
