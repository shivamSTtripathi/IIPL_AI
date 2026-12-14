#pragma warning disable CA5394 // Random is used only to generate sample data.
using IIPL.Application.Authorization;
using IIPL.Domain.Attendance;
using IIPL.Domain.Common;
using IIPL.Domain.Field;
using IIPL.Domain.Organization;
using IIPL.Domain.Scheduling;
using IIPL.Infrastructure.Identity;
using IIPL.Infrastructure.Persistence;
using IIPL.Shared.Time;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IIPL.Infrastructure.Seeding;

public sealed class SeedOptions
{
    public const string SectionName = "Seed";

    public SuperAdminOptions SuperAdmin { get; set; } = new();

    /// <summary>Create clearly marked sample data. Development only; ignored in Production.</summary>
    public bool SampleData { get; set; }

    /// <summary>Password for every sample account (from user secrets). Sample logins are skipped if empty.</summary>
    public string? SamplePassword { get; set; }

    public sealed class SuperAdminOptions
    {
        public string? Email { get; set; }
        public string? Password { get; set; }
        public string DisplayName { get; set; } = "System Administrator";
    }
}

/// <summary>Idempotent reference-data seeding: permissions, roles, default shift and policies, Super Administrator, optional sample data.</summary>
public sealed class DbSeeder(
    AppDbContext db,
    UserManager<ApplicationUser> users,
    RoleManager<ApplicationRole> roles,
    IOptions<SeedOptions> options,
    TimeProvider clock,
    ILogger<DbSeeder> logger)
{
    public const string SampleEmailDomain = "sample.iipl.local";

    private static readonly string[] SampleDesignations =
    [
        "Managing Director", "HR Manager", "Department Manager", "Team Leader", "Software Developer", "Sales Executive", "Auditor",
        "Accounts Executive", "Administrator", "Field Executive",
    ];

    public async Task SeedAsync(bool allowSampleData, CancellationToken cancellationToken = default)
    {
        await SeedPermissionsAndRolesAsync(cancellationToken);
        await SeedSchedulingDefaultsAsync(cancellationToken);
        await SeedSuperAdminAsync();
        if (allowSampleData && options.Value.SampleData)
        {
            await SeedSampleDataAsync(cancellationToken);
        }
    }

    private async Task SeedPermissionsAndRolesAsync(CancellationToken cancellationToken)
    {
        var existing = await db.Permissions.ToDictionaryAsync(p => p.Name, cancellationToken);
        foreach (var p in Permissions.All)
        {
            if (existing.TryGetValue(p.Name, out var row))
            {
                row.Group = p.Group;
                row.Description = p.Description;
            }
            else
            {
                db.Permissions.Add(new Permission { Name = p.Name, Group = p.Group, Description = p.Description });
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        var permissionIds = await db.Permissions.ToDictionaryAsync(p => p.Name, p => p.Id, cancellationToken);

        foreach (var def in SystemRoles.Defaults)
        {
            var role = await roles.FindByNameAsync(def.Name);
            var isNew = role is null;
            if (role is null)
            {
                role = new ApplicationRole(def.Name, def.Description, isSystem: true);
                await roles.CreateAsync(role);
                logger.LogInformation("Created role {Role}", def.Name);
            }

            // Default permissions are applied only when a role is first created, so later admin changes are kept.
            // The Super Administrator always receives every permission, including ones added in later releases.
            if (isNew || def.Name == SystemRoles.SuperAdministrator)
            {
                var current = await db.RolePermissions.Where(rp => rp.RoleId == role.Id).Select(rp => rp.PermissionId).ToListAsync(cancellationToken);
                foreach (var id in def.Permissions.Select(n => permissionIds[n]).Except(current))
                {
                    db.RolePermissions.Add(new RolePermission { RoleId = role.Id, PermissionId = id });
                }
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task SeedSchedulingDefaultsAsync(CancellationToken cancellationToken)
    {
        if (!await db.Shifts.IgnoreQueryFilters().AnyAsync(cancellationToken))
        {
            var shift = Shift.CreateStandard();
            shift.MarkDefault(true);
            db.Shifts.Add(shift);
        }

        if (!await db.AttendancePolicies.IgnoreQueryFilters().AnyAsync(cancellationToken))
        {
            var office = AttendancePolicy.CreateStandardOffice();
            office.MarkDefault(true);
            db.AttendancePolicies.Add(office);
            db.AttendancePolicies.Add(AttendancePolicy.CreateFieldStaff());
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task SeedSuperAdminAsync()
    {
        var o = options.Value.SuperAdmin;
        if (string.IsNullOrWhiteSpace(o.Email) || string.IsNullOrWhiteSpace(o.Password))
        {
            if (!(await users.GetUsersInRoleAsync(SystemRoles.SuperAdministrator)).Any())
            {
                logger.LogWarning("No Super Administrator exists. Set Seed:SuperAdmin:Email and Seed:SuperAdmin:Password (user secrets or environment) and restart.");
            }

            return;
        }

        if (await users.FindByEmailAsync(o.Email) is not null)
        {
            return;
        }

        var user = new ApplicationUser
        {
            UserName = o.Email,
            Email = o.Email,
            EmailConfirmed = true,
            DisplayName = o.DisplayName,
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
            LockoutEnabled = true,
        };
        var result = await users.CreateAsync(user, o.Password);
        if (!result.Succeeded)
        {
            logger.LogError("Super Administrator could not be created: {Errors}", string.Join("; ", result.Errors.Select(e => e.Description)));
            return;
        }

        await users.AddToRoleAsync(user, SystemRoles.SuperAdministrator);
        logger.LogInformation("Super Administrator account {Email} created", o.Email);
    }

    // ------------------------------------------------------------------ sample data

    private sealed record SampleEmployee(string First, string Last, string Dept, string Designation, string? ManagerKey, bool Field, string[] Roles);

    private async Task SeedSampleDataAsync(CancellationToken cancellationToken)
    {
        if (await db.Employees.IgnoreQueryFilters().AnyAsync(cancellationToken))
        {
            return;
        }

        logger.LogInformation("Seeding SAMPLE data (development only)");
        var branch = new Branch("HQ", "Head Office (Sample)", "Sample address - replace with IIPL's real address");
        db.Branches.Add(branch);
        await db.SaveChangesAsync(cancellationToken);

        // Placeholder coordinates (central New Delhi). Replace with IIPL's real office position in Office Locations.
        var office = new OfficeLocation("IIPL Head Office (Sample coordinates)", "Sample - set the real office position on the map", branch.Id,
            new GeoPoint(28.613939m, 77.209023m), 100, 50);
        db.OfficeLocations.Add(office);

        var departments = new Dictionary<string, Department>
        {
            ["MGMT"] = new("MGMT", "Management", branch.Id, "Directors and leadership"),
            ["DEV"] = new("DEV", "Development", branch.Id, "Software development and technical team"),
            ["SALES"] = new("SALES", "Sales", branch.Id, "Sales and customer visits"),
            ["AUDIT"] = new("AUDIT", "Audit", branch.Id, "Field audits"),
            ["ACC"] = new("ACC", "Accounts", branch.Id, "Finance and accounts"),
            ["ADMIN"] = new("ADMIN", "Administration", branch.Id, "Office administration"),
            ["HR"] = new("HR", "HR", branch.Id, "Human resources"),
        };
        db.Departments.AddRange(departments.Values);

        var designations = SampleDesignations.ToDictionary(n => n, n => new Designation(n, null));
        db.Designations.AddRange(designations.Values);
        await db.SaveChangesAsync(cancellationToken);

        var shift = await db.Shifts.FirstAsync(s => s.IsDefault, cancellationToken);
        var officePolicy = await db.AttendancePolicies.FirstAsync(p => p.IsDefault, cancellationToken);
        var fieldPolicy = await db.AttendancePolicies.FirstAsync(p => p.AllowField, cancellationToken);

        var people = new Dictionary<string, SampleEmployee>
        {
            ["md"] = new("Rajesh", "Kumar", "MGMT", "Managing Director", null, false, [SystemRoles.ManagingDirector]),
            ["hr"] = new("Priya", "Sharma", "HR", "HR Manager", "md", false, [SystemRoles.HrManager]),
            ["admin"] = new("Vikram", "Singh", "ADMIN", "Administrator", "md", false, [SystemRoles.Administrator]),
            ["devmgr"] = new("Ankit", "Verma", "DEV", "Department Manager", "md", false, [SystemRoles.DepartmentManager]),
            ["tl"] = new("Neha", "Gupta", "DEV", "Team Leader", "devmgr", false, [SystemRoles.TeamLeader, SystemRoles.Developer]),
            ["dev1"] = new("Rohan", "Das", "DEV", "Software Developer", "tl", false, [SystemRoles.Developer]),
            ["dev2"] = new("Sneha", "Iyer", "DEV", "Software Developer", "tl", false, [SystemRoles.Developer]),
            ["dev3"] = new("Karan", "Malhotra", "DEV", "Software Developer", "tl", false, [SystemRoles.Developer]),
            ["salesmgr"] = new("Pooja", "Nair", "SALES", "Department Manager", "md", false, [SystemRoles.DepartmentManager]),
            ["sales1"] = new("Amit", "Patel", "SALES", "Sales Executive", "salesmgr", true, [SystemRoles.SalesExecutive]),
            ["sales2"] = new("Divya", "Reddy", "SALES", "Sales Executive", "salesmgr", true, [SystemRoles.SalesExecutive]),
            ["field1"] = new("Farhan", "Ali", "SALES", "Field Executive", "salesmgr", true, [SystemRoles.FieldEmployee]),
            ["auditmgr"] = new("Suresh", "Yadav", "AUDIT", "Department Manager", "md", false, [SystemRoles.DepartmentManager]),
            ["aud1"] = new("Meera", "Joshi", "AUDIT", "Auditor", "auditmgr", true, [SystemRoles.Auditor]),
            ["aud2"] = new("Arjun", "Rao", "AUDIT", "Auditor", "auditmgr", true, [SystemRoles.Auditor]),
            ["acc1"] = new("Kavita", "Menon", "ACC", "Accounts Executive", "md", false, [SystemRoles.AccountsEmployee]),
            ["acc2"] = new("Rahul", "Chawla", "ACC", "Accounts Executive", "acc1", false, [SystemRoles.AccountsEmployee]),
            ["emp1"] = new("Sanjay", "Bhatt", "ADMIN", "Administrator", "admin", false, [SystemRoles.Employee]),
        };

        var today = IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime);
        var created = new Dictionary<string, Employee>();
        var number = 1;
        foreach (var (key, p) in people)
        {
            var e = new Employee($"IIPL-{number++:0000}", p.First, p.Last, $"{p.First}.{p.Last}@{SampleEmailDomain}".ToLowerInvariant(), null,
                today.AddDays(-400), departments[p.Dept].Id, designations[p.Designation].Id, branch.Id, EmploymentType.FullTime, shift.Id,
                p.Field ? fieldPolicy.Id : officePolicy.Id, office.Id, isSampleData: true);
            db.Employees.Add(e);
            created[key] = e;
        }

        await db.SaveChangesAsync(cancellationToken);
        foreach (var (key, p) in people)
        {
            if (p.ManagerKey is not null)
            {
                created[key].SetManager(created[p.ManagerKey].Id);
            }
        }

        departments["MGMT"].SetHead(created["md"].Id);
        departments["DEV"].SetHead(created["devmgr"].Id);
        departments["SALES"].SetHead(created["salesmgr"].Id);
        departments["AUDIT"].SetHead(created["auditmgr"].Id);
        departments["HR"].SetHead(created["hr"].Id);
        await db.SaveChangesAsync(cancellationToken);

        if (!string.IsNullOrWhiteSpace(options.Value.SamplePassword))
        {
            foreach (var (key, p) in people)
            {
                var e = created[key];
                var user = new ApplicationUser
                {
                    UserName = e.Email,
                    Email = e.Email,
                    EmailConfirmed = true,
                    DisplayName = e.FullName,
                    CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
                    LockoutEnabled = true,
                };
                var result = await users.CreateAsync(user, options.Value.SamplePassword);
                if (!result.Succeeded)
                {
                    logger.LogWarning("Sample login for {Email} not created: {Errors}", e.Email, string.Join("; ", result.Errors.Select(x => x.Description)));
                    continue;
                }

                await users.AddToRolesAsync(user, p.Roles.Append(SystemRoles.Employee).Distinct());
                e.LinkUser(user.Id);
            }

            await db.SaveChangesAsync(cancellationToken);
        }
        else
        {
            logger.LogWarning("Seed:SamplePassword is not set, so sample employees have no login accounts.");
        }

        await SeedSampleAttendanceAsync(created, people, shift, office, today, cancellationToken);
        await SeedSampleFieldAssignmentsAsync(created, office, today, cancellationToken);
        logger.LogInformation("Sample data created: {Employees} employees", created.Count);
    }

    private async Task SeedSampleAttendanceAsync(Dictionary<string, Employee> employees, Dictionary<string, SampleEmployee> people, Shift shift,
        OfficeLocation office, DateOnly today, CancellationToken cancellationToken)
    {
        var random = new Random(20261214);
        var rule = ShiftRule.From(shift);
        var device = new DeviceContext(null, "127.0.0.1", "Sample data generator");

        for (var date = today.AddDays(-30); date < today; date = date.AddDays(1))
        {
            foreach (var (key, employee) in employees)
            {
                var isOff = shift.IsWeeklyOff(date);
                var snapshots = new List<AttendanceEventSnapshot>();
                if (!isOff && random.NextDouble() > 0.07)
                {
                    var field = people[key].Field && random.NextDouble() < 0.35;
                    var arrive = new TimeOnly(9, 40).AddMinutes(random.Next(0, 55));
                    var halfDay = random.NextDouble() < 0.04;
                    var leave = halfDay ? new TimeOnly(13, 30).AddMinutes(random.Next(0, 30)) : new TimeOnly(17, 45).AddMinutes(random.Next(0, 60));
                    var forgetCheckout = random.NextDouble() < 0.02;

                    var method = field ? AttendanceMethod.Field : AttendanceMethod.OfficeGps;
                    var inPos = field ? Offset(office.Centre, random, 3000) : Offset(office.Centre, random, 40);
                    var inAccuracy = (decimal)random.Next(5, 35);
                    var inAssessment = field
                        ? new GeofenceAssessment(GeofenceStatus.NotApplicable, null, VerificationStatus.Unverified, RiskFlags.None)
                        : GeofenceEvaluator.Evaluate(inPos, inAccuracy, office.Centre, office.RadiusMeters, office.MaxAccuracyMeters);
                    var inUtc = IndiaTime.ToUtc(date, arrive);
                    var checkIn = AttendanceEvent.Create(employee.Id, date, AttendanceEventType.CheckIn, method, inUtc, inUtc, inPos, inAccuracy, inAssessment,
                        field ? null : office.Id, device, null, "sample-data", notes: "Sample data");
                    db.AttendanceEvents.Add(checkIn);
                    snapshots.Add(new AttendanceEventSnapshot(checkIn.EventType, checkIn.Method, checkIn.OccurredAtUtc, checkIn.RiskFlags));

                    if (!forgetCheckout)
                    {
                        var outUtc = IndiaTime.ToUtc(date, leave);
                        var outPos = field ? Offset(office.Centre, random, 3000) : Offset(office.Centre, random, 40);
                        var outAssessment = field
                            ? new GeofenceAssessment(GeofenceStatus.NotApplicable, null, VerificationStatus.Unverified, RiskFlags.None)
                            : GeofenceEvaluator.Evaluate(outPos, 15, office.Centre, office.RadiusMeters, office.MaxAccuracyMeters);
                        var checkOut = AttendanceEvent.Create(employee.Id, date, AttendanceEventType.CheckOut, method, outUtc, outUtc, outPos, 15, outAssessment,
                            field ? null : office.Id, device, null, "sample-data", notes: "Sample data");
                        db.AttendanceEvents.Add(checkOut);
                        snapshots.Add(new AttendanceEventSnapshot(checkOut.EventType, checkOut.Method, checkOut.OccurredAtUtc, checkOut.RiskFlags));
                    }
                }

                var record = new AttendanceRecord(employee.Id, date);
                record.Apply(AttendanceCalculator.Calculate(rule, date, snapshots, isOff, dayClosed: true));
                db.AttendanceRecords.Add(record);
            }
        }

        SeedSampleToday(employees, people, rule, shift, office, today, random, device);
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Punches for today up to the current time, so the live dashboard is not empty in a demo. The first sample
    /// employee (the Managing Director) is left unpunched so the punch flow can be tried.</summary>
    private void SeedSampleToday(Dictionary<string, Employee> employees, Dictionary<string, SampleEmployee> people, ShiftRule rule, Shift shift,
        OfficeLocation office, DateOnly today, Random random, DeviceContext device)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var isOff = shift.IsWeeklyOff(today);
        foreach (var (key, employee) in employees.Where(e => e.Key != "md"))
        {
            var snapshots = new List<AttendanceEventSnapshot>();
            var arrive = IndiaTime.ToUtc(today, new TimeOnly(9, 40).AddMinutes(random.Next(0, 55)));
            if (!isOff && random.NextDouble() > 0.12 && arrive < now)
            {
                var inPos = Offset(office.Centre, random, 40);
                var inAccuracy = (decimal)random.Next(5, 35);
                var assessment = GeofenceEvaluator.Evaluate(inPos, inAccuracy, office.Centre, office.RadiusMeters, office.MaxAccuracyMeters);
                var checkIn = AttendanceEvent.Create(employee.Id, today, AttendanceEventType.CheckIn, AttendanceMethod.OfficeGps, arrive, arrive, inPos, inAccuracy,
                    assessment, office.Id, device, null, "sample-data", notes: "Sample data");
                db.AttendanceEvents.Add(checkIn);
                snapshots.Add(new AttendanceEventSnapshot(checkIn.EventType, checkIn.Method, checkIn.OccurredAtUtc, checkIn.RiskFlags));

                var leave = IndiaTime.ToUtc(today, new TimeOnly(17, 45).AddMinutes(random.Next(0, 60)));
                if (leave < now && !people[key].Field)
                {
                    var outPos = Offset(office.Centre, random, 40);
                    var checkOut = AttendanceEvent.Create(employee.Id, today, AttendanceEventType.CheckOut, AttendanceMethod.OfficeGps, leave, leave, outPos, 15,
                        GeofenceEvaluator.Evaluate(outPos, 15, office.Centre, office.RadiusMeters, office.MaxAccuracyMeters), office.Id, device, null, "sample-data", notes: "Sample data");
                    db.AttendanceEvents.Add(checkOut);
                    snapshots.Add(new AttendanceEventSnapshot(checkOut.EventType, checkOut.Method, checkOut.OccurredAtUtc, checkOut.RiskFlags));
                }
            }

            if (snapshots.Count > 0)
            {
                var record = new AttendanceRecord(employee.Id, today);
                record.Apply(AttendanceCalculator.Calculate(rule, today, snapshots, isOff, dayClosed: false));
                db.AttendanceRecords.Add(record);
            }
        }
    }

    private async Task SeedSampleFieldAssignmentsAsync(Dictionary<string, Employee> employees, OfficeLocation office, DateOnly today, CancellationToken cancellationToken)
    {
        var random = new Random(7);
        var plans = new (string Assignee, string Manager, string Destination, string Purpose, int Day, TimeOnly Start)[]
        {
            ("sales1", "salesmgr", "Sample Customer - Karol Bagh Showroom", "Product demonstration and order follow-up", 0, new TimeOnly(11, 0)),
            ("sales2", "salesmgr", "Sample Customer - Nehru Place Office", "Quarterly account review", 0, new TimeOnly(14, 0)),
            ("aud1", "auditmgr", "Sample Client - Okhla Warehouse", "Stock audit", 0, new TimeOnly(10, 30)),
            ("aud2", "auditmgr", "Sample Client - Gurgaon Branch", "Compliance audit", 1, new TimeOnly(10, 30)),
            ("field1", "salesmgr", "Sample Distributor - Noida Sector 18", "Collect signed agreements", 1, new TimeOnly(12, 0)),
        };

        foreach (var p in plans)
        {
            var destination = Offset(office.Centre, random, 8000);
            var assignment = new FieldAssignment(employees[p.Assignee].Id, employees[p.Manager].Id, p.Destination, "Sample address", destination,
                FieldAssignment.DefaultRadiusMeters, p.Purpose, today.AddDays(p.Day), p.Start, p.Start.AddHours(2));
            if (p.Day == 0)
            {
                assignment.Accept(clock.GetUtcNow().UtcDateTime);
            }

            db.FieldAssignments.Add(assignment);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Random point within <paramref name="meters"/> of <paramref name="centre"/>.</summary>
    private static GeoPoint Offset(GeoPoint centre, Random random, int meters)
    {
#pragma warning disable CA5394 // Not security-sensitive: sample data only.
        var distance = random.NextDouble() * meters;
        var bearing = random.NextDouble() * 2 * Math.PI;
#pragma warning restore CA5394
        var dLat = distance * Math.Cos(bearing) / 111_320d;
        var dLng = distance * Math.Sin(bearing) / (111_320d * Math.Cos((double)centre.Latitude * Math.PI / 180));
        return new GeoPoint(centre.Latitude + (decimal)dLat, centre.Longitude + (decimal)dLng);
    }
}
