#pragma warning disable CA5394 // Random is used only to generate sample data.
using IIPL.Application.Authorization;
using IIPL.Domain.Attendance;
using IIPL.Domain.Common;
using IIPL.Domain.Field;
using IIPL.Domain.Organization;
using IIPL.Domain.Projects;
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
        await new LeaveReferenceDataSeeder(db, logger).SeedAsync(cancellationToken);
        await SeedSuperAdminAsync();
        if (allowSampleData && options.Value.SampleData)
        {
            await SeedSampleDataAsync(cancellationToken);
            await SeedSampleProjectsAsync(cancellationToken);
            await SeedSampleModulesAsync(cancellationToken);
            await SeedSampleTasksAsync(cancellationToken);
            await SeedSampleDependenciesAsync(cancellationToken);
        }
    }

    // Runs in one transaction so new permission rows and their one-time grants to existing roles are saved together.
    private async Task SeedPermissionsAndRolesAsync(CancellationToken cancellationToken) =>
        await db.ExecuteInTransactionAsync(async ct =>
        {
            await SeedPermissionsAndRolesCoreAsync(ct);
            return true;
        }, cancellationToken);

    private async Task SeedPermissionsAndRolesCoreAsync(CancellationToken cancellationToken)
    {
        var existing = await db.Permissions.ToDictionaryAsync(p => p.Name, cancellationToken);
        var newlyAdded = new HashSet<string>(StringComparer.Ordinal);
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
                newlyAdded.Add(p.Name);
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
            // Permissions introduced by a later release (inserted in this run) are granted once to existing roles whose defaults
            // include them. A permission is "new" only on the run that inserts it, so later admin removals are never undone.
            var toGrant = isNew || def.Name == SystemRoles.SuperAdministrator
                ? def.Permissions
                : def.Permissions.Where(newlyAdded.Contains).ToList();
            if (toGrant.Count > 0)
            {
                var current = await db.RolePermissions.Where(rp => rp.RoleId == role.Id).Select(rp => rp.PermissionId).ToListAsync(cancellationToken);
                foreach (var id in toGrant.Select(n => permissionIds[n]).Except(current))
                {
                    db.RolePermissions.Add(new RolePermission { RoleId = role.Id, PermissionId = id });
                }

                if (!isNew && def.Name != SystemRoles.SuperAdministrator)
                {
                    logger.LogInformation("Granted {Count} new permission(s) to existing role {Role}", toGrant.Count, def.Name);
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
    private sealed record SampleProject(string Code, string Name, string Description, string Objectives, string Dept, ProjectStatus Status,
        ProjectPriority Priority, int StartOffsetDays, int DurationDays, string ManagerKey, (string Key, ProjectMemberRole Role, string Responsibility)[] Members);

    /// <summary>
    /// Phase 2 sample projects (development only). Runs once: skipped when any project exists or the sample employees are missing.
    /// Modules, tasks and dependencies are added to this sample data in later Phase 2 steps.
    /// </summary>
    private async Task SeedSampleProjectsAsync(CancellationToken cancellationToken)
    {
        if (await db.Projects.IgnoreQueryFilters().AnyAsync(cancellationToken))
        {
            return;
        }

        var emails = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["devmgr"] = "ankit.verma", ["tl"] = "neha.gupta", ["dev1"] = "rohan.das", ["dev2"] = "sneha.iyer", ["dev3"] = "karan.malhotra",
            ["salesmgr"] = "pooja.nair", ["sales1"] = "amit.patel", ["sales2"] = "divya.reddy", ["field1"] = "farhan.ali", ["acc1"] = "kavita.menon",
        };
        var addresses = emails.Values.Select(v => $"{v}@{SampleEmailDomain}").ToList();
        var byEmail = await db.Employees.Where(e => e.IsSampleData && addresses.Contains(e.Email))
            .ToDictionaryAsync(e => e.Email, e => e.Id, cancellationToken);
        if (byEmail.Count != emails.Count)
        {
            return;
        }

        int Emp(string key) => byEmail[$"{emails[key]}@{SampleEmailDomain}"];
        var departments = await db.Departments.ToDictionaryAsync(d => d.Code, d => d.Id, cancellationToken);
        var today = IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime);

        var samples = new[]
        {
            new SampleProject("DMS", "IIPL DMS Application (Sample)", "Document management system for internal documents.",
                "Secure upload, viewing and reporting of company documents.", "DEV", ProjectStatus.InProgress, ProjectPriority.High, -45, 120, "tl",
                [("dev1", ProjectMemberRole.Member, "Authentication and JWT"), ("dev2", ProjectMemberRole.Member, "Document upload API"),
                 ("dev3", ProjectMemberRole.Member, "PDF viewer and frontend"), ("devmgr", ProjectMemberRole.Reviewer, "Architecture review")]),
            new SampleProject("HMS", "Hospital Management System (Sample)", "Patient, appointment and billing management.",
                "Digitise patient registration, appointments and billing.", "DEV", ProjectStatus.Planning, ProjectPriority.Medium, 10, 180, "devmgr",
                [("tl", ProjectMemberRole.Lead, "Technical lead"), ("dev1", ProjectMemberRole.Member, "Authentication module"),
                 ("dev3", ProjectMemberRole.Member, "Appointment management")]),
            new SampleProject("CRM", "Sales CRM Rollout (Sample)", "Customer relationship management rollout for the sales team.",
                "Track leads and customer visits in one place.", "SALES", ProjectStatus.OnHold, ProjectPriority.Medium, -30, 90, "salesmgr",
                [("sales1", ProjectMemberRole.Member, "Lead capture"), ("sales2", ProjectMemberRole.Member, "Customer data migration"),
                 ("dev2", ProjectMemberRole.Member, "CRM integration API"), ("acc1", ProjectMemberRole.Observer, "Billing requirements")]),
        };

        foreach (var sp in samples)
        {
            var start = today.AddDays(sp.StartOffsetDays);
            var project = new Project(sp.Code, sp.Name, sp.Description, sp.Objectives, departments.TryGetValue(sp.Dept, out var deptId) ? deptId : null, sp.Priority,
                sp.Status, start, start.AddDays(sp.DurationDays), isSampleData: true);
            project.SetManager(Emp(sp.ManagerKey));
            db.Projects.Add(project);
            await db.SaveChangesAsync(cancellationToken);

            var assignedOn = start < today ? start : today;
            db.ProjectMembers.Add(new ProjectMember(project.Id, Emp(sp.ManagerKey), ProjectMemberRole.Manager, "Project manager", assignedOn));
            foreach (var (key, role, responsibility) in sp.Members)
            {
                db.ProjectMembers.Add(new ProjectMember(project.Id, Emp(key), role, responsibility, assignedOn));
            }

            db.ProjectActivities.Add(new ProjectActivity(clock.GetUtcNow().UtcDateTime, project.Id, null, null, null, null, "system",
                ProjectActivityType.ProjectCreated, $"Sample project {project.Code} created", null, null, null));
        }

        await db.SaveChangesAsync(cancellationToken);

        // History example: a field executive who previously supported the CRM project.
        var crm = await db.Projects.FirstAsync(p => p.Code == "CRM", cancellationToken);
        var past = new ProjectMember(crm.Id, Emp("field1"), ProjectMemberRole.Member, "Field requirements gathering", today.AddDays(-30));
        past.Release(today.AddDays(-10), "Requirements phase finished");
        db.ProjectMembers.Add(past);
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Sample projects created: {Count}", samples.Length);
    }

    /// <summary>
    /// Development-only sample modules for the sample projects (Phase 2, Step 4). Runs once: skipped when any module exists.
    /// Module members are always current members of the project, and employees work on several modules.
    /// </summary>
    private async Task SeedSampleModulesAsync(CancellationToken cancellationToken)
    {
        if (await db.ProjectModules.IgnoreQueryFilters().AnyAsync(cancellationToken))
        {
            return;
        }

        var projects = await db.Projects.Where(p => p.IsSampleData && !p.IsArchived).ToDictionaryAsync(p => p.Code, cancellationToken);
        var members = await db.ProjectMembers.Where(m => m.ReleasedOn == null && m.Project!.IsSampleData)
            .Select(m => new { m.ProjectId, m.EmployeeId, m.AssignedOn, m.Employee!.Email })
            .ToListAsync(cancellationToken);
        var today = IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime);

        // (project, module, priority, critical, status, start offset, due offset, [(email prefix, responsibility, lead)])
        var samples = new (string Project, string Module, ProjectPriority Priority, bool Critical, ModuleStatus Status, int Start, int Due,
            (string Who, string Responsibility, bool Lead)[] Team)[]
        {
            ("DMS", "Authentication", ProjectPriority.High, true, ModuleStatus.InProgress, -40, 10,
                [("rohan.das", "Login and JWT", true), ("sneha.iyer", "Password reset", false)]),
            ("DMS", "Document Upload", ProjectPriority.High, true, ModuleStatus.InProgress, -30, 25,
                [("sneha.iyer", "Upload API", true), ("rohan.das", "File validation", false)]),
            ("DMS", "Document Viewer", ProjectPriority.Medium, false, ModuleStatus.NotStarted, 0, 45,
                [("karan.malhotra", "PDF viewer", true)]),
            ("DMS", "Database", ProjectPriority.High, false, ModuleStatus.Completed, -45, -20,
                [("ankit.verma", "Schema review", true), ("rohan.das", "Migrations", false)]),
            ("DMS", "Frontend", ProjectPriority.Medium, false, ModuleStatus.InProgress, -20, 60,
                [("karan.malhotra", "UI screens", true), ("sneha.iyer", "Upload screen", false)]),
            ("HMS", "Authentication", ProjectPriority.High, true, ModuleStatus.NotStarted, 10, 40,
                [("rohan.das", "Login and roles", true)]),
            ("HMS", "Patient Management", ProjectPriority.High, true, ModuleStatus.NotStarted, 20, 90,
                [("neha.gupta", "Patient registration", true), ("rohan.das", "Patient search", false)]),
            ("HMS", "Appointment Management", ProjectPriority.Medium, false, ModuleStatus.NotStarted, 30, 110,
                [("karan.malhotra", "Booking calendar", true), ("neha.gupta", "Doctor schedules", false)]),
            ("HMS", "Billing Management", ProjectPriority.Medium, false, ModuleStatus.NotStarted, 60, 150,
                [("ankit.verma", "Billing rules", true), ("karan.malhotra", "Invoice screens", false)]),
            ("CRM", "Lead Capture", ProjectPriority.High, false, ModuleStatus.OnHold, -30, 20,
                [("amit.patel", "Lead forms", true), ("divya.reddy", "Lead import", false)]),
            ("CRM", "Customer Data Migration", ProjectPriority.Medium, false, ModuleStatus.OnHold, -20, 40,
                [("divya.reddy", "Data mapping", true), ("sneha.iyer", "Integration API", false)]),
        };

        var created = 0;
        var sort = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var s in samples)
        {
            if (!projects.TryGetValue(s.Project, out var project))
            {
                continue;
            }

            sort[s.Project] = sort.GetValueOrDefault(s.Project) + 10;
            var start = today.AddDays(s.Start);
            if (project.StartDate is { } projectStart && start < projectStart)
            {
                start = projectStart;
            }

            var due = today.AddDays(s.Due);
            if (due < start)
            {
                due = start;
            }

            var module = new ProjectModule(project.Id, s.Module, $"Sample module of {project.Code}.", null, s.Priority, start, due, s.Critical, sort[s.Project]);
            module.ChangeStatus(s.Status, due < today ? due : today);
            db.ProjectModules.Add(module);
            await db.SaveChangesAsync(cancellationToken);

            foreach (var (who, responsibility, lead) in s.Team)
            {
                var pm = members.FirstOrDefault(m => m.ProjectId == project.Id && m.Email == $"{who}@{SampleEmailDomain}");
                if (pm is not null)
                {
                    db.ModuleMembers.Add(new ModuleMember(module.Id, pm.EmployeeId, responsibility, lead, pm.AssignedOn));
                }
            }

            db.ProjectActivities.Add(new ProjectActivity(clock.GetUtcNow().UtcDateTime, project.Id, module.Id, null, null, null, "system",
                ProjectActivityType.ModuleCreated, $"Sample module \"{module.Name}\" created", null, null, null));
            created++;
        }

        await db.SaveChangesAsync(cancellationToken);
        if (created > 0)
        {
            logger.LogInformation("Sample project modules created: {Count}", created);
        }
    }

    /// <summary>
    /// Development-only sample tasks, assignments and self-reported work updates for the sample projects (Phase 2, Step 5).
    /// Runs once: skipped when any task exists. Assignees are always members of the task's module.
    /// </summary>
    private async Task SeedSampleTasksAsync(CancellationToken cancellationToken)
    {
        if (await db.ProjectTasks.IgnoreQueryFilters().AnyAsync(cancellationToken))
        {
            return;
        }

        var projects = await db.Projects.Where(p => p.IsSampleData && !p.IsArchived).ToDictionaryAsync(p => p.Code, cancellationToken);
        var modules = await db.ProjectModules.Where(m => m.Project!.IsSampleData).ToListAsync(cancellationToken);
        var moduleMembers = await db.ModuleMembers.Where(mm => mm.ReleasedOn == null && mm.Module!.Project!.IsSampleData)
            .Select(mm => new { mm.ModuleId, mm.EmployeeId, mm.AssignedOn, mm.Employee!.Email })
            .ToListAsync(cancellationToken);
        if (projects.Count == 0 || modules.Count == 0)
        {
            return;
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var today = IndiaTime.DateOf(now);
        var S = ProjectTaskStatus.Backlog;
        var samples = new (string Project, string Module, string Title, decimal Hours, int Start, int Due, ProjectTaskStatus Status, int Progress,
            string? Blocked, string[] Who)[]
        {
            ("DMS", "Authentication", "Login API with JWT", 16, -40, -25, ProjectTaskStatus.Completed, 100, null, ["rohan.das"]),
            ("DMS", "Authentication", "Password reset flow", 12, -10, 3, ProjectTaskStatus.InProgress, 40, null, ["sneha.iyer"]),
            ("DMS", "Authentication", "Role-based authorization", 10, 2, 10, ProjectTaskStatus.ToDo, 0, null, ["rohan.das"]),
            ("DMS", "Document Upload", "Upload API endpoint", 20, -12, 5, ProjectTaskStatus.InProgress, 60, null, ["sneha.iyer", "rohan.das"]),
            ("DMS", "Document Upload", "File type and size validation", 6, -8, -2, ProjectTaskStatus.Blocked, 20,
                "Waiting for the list of allowed file types from the document owners", ["rohan.das"]),
            ("DMS", "Document Viewer", "PDF viewer component", 24, 10, 40, S, 0, null, ["karan.malhotra"]),
            ("DMS", "Database", "Database schema design", 12, -45, -35, ProjectTaskStatus.Completed, 100, null, ["ankit.verma"]),
            ("DMS", "Database", "Migration scripts", 8, -35, -22, ProjectTaskStatus.Completed, 100, null, ["rohan.das"]),
            ("DMS", "Frontend", "Upload screen UI", 14, -14, 2, ProjectTaskStatus.UnderReview, 90, null, ["karan.malhotra", "sneha.iyer"]),
            ("DMS", "Frontend", "Dashboard layout", 10, -10, -3, ProjectTaskStatus.InProgress, 30, null, ["karan.malhotra"]),
            ("HMS", "Authentication", "Reuse the DMS login module", 8, 10, 25, ProjectTaskStatus.ToDo, 0, null, ["rohan.das"]),
            ("HMS", "Patient Management", "Patient registration form", 16, 20, 45, ProjectTaskStatus.ToDo, 0, null, ["neha.gupta"]),
            ("HMS", "Appointment Management", "Booking calendar design", 12, 30, 60, S, 0, null, ["karan.malhotra"]),
            ("HMS", "Billing Management", "Billing rules document", 6, 60, 80, S, 0, null, ["ankit.verma"]),
            ("CRM", "Lead Capture", "Lead capture form", 10, -25, -5, ProjectTaskStatus.InProgress, 50, null, ["amit.patel"]),
            ("CRM", "Lead Capture", "Import leads from Excel", 6, -20, -10, ProjectTaskStatus.Cancelled, 0, null, ["divya.reddy"]),
            ("CRM", "Customer Data Migration", "Map legacy customer fields", 8, -15, 10, ProjectTaskStatus.Blocked, 10,
                "Project on hold until the budget is approved", ["divya.reddy"]),
        };

        var created = new Dictionary<string, ProjectTask>(StringComparer.Ordinal);
        foreach (var t in samples)
        {
            if (!projects.TryGetValue(t.Project, out var project) || modules.FirstOrDefault(m => m.ProjectId == project.Id && m.Name == t.Module) is not { } module)
            {
                continue;
            }

            var start = today.AddDays(t.Start);
            var task = new ProjectTask(project.Id, module.Id, project.AllocateTaskNumber(), t.Title, $"Sample task in {module.Name}.", ProjectPriority.Medium,
                start, today.AddDays(t.Due), t.Hours, project.ProjectManagerEmployeeId);
            var started = now.AddDays(Math.Min(t.Start, -1));
            switch (t.Status)
            {
                case ProjectTaskStatus.ToDo:
                    task.ChangeStatus(ProjectTaskStatus.ToDo, now);
                    break;
                case ProjectTaskStatus.InProgress or ProjectTaskStatus.UnderReview or ProjectTaskStatus.Blocked:
                    task.ChangeStatus(ProjectTaskStatus.InProgress, started);
                    task.UpdateProgress(t.Progress, started);
                    if (t.Status != ProjectTaskStatus.InProgress)
                    {
                        task.ChangeStatus(t.Status, now, t.Blocked);
                    }

                    break;
                case ProjectTaskStatus.Completed:
                    task.ChangeStatus(ProjectTaskStatus.InProgress, started);
                    task.ChangeStatus(ProjectTaskStatus.Completed, now.AddDays(t.Due));
                    break;
                case ProjectTaskStatus.Cancelled:
                    task.ChangeStatus(ProjectTaskStatus.Cancelled, now);
                    break;
            }

            db.ProjectTasks.Add(task);
            await db.SaveChangesAsync(cancellationToken);

            var primary = true;
            foreach (var who in t.Who)
            {
                var mm = moduleMembers.FirstOrDefault(x => x.ModuleId == module.Id && x.Email == $"{who}@{SampleEmailDomain}");
                if (mm is null)
                {
                    continue;
                }

                db.TaskAssignments.Add(new TaskAssignment(task.Id, mm.EmployeeId, primary, mm.AssignedOn));
                primary = false;
            }

            db.ProjectActivities.Add(new ProjectActivity(now, project.Id, module.Id, task.Id, null, null, "system", ProjectActivityType.TaskCreated,
                $"Sample task {project.Code}-{task.TaskNumber} \"{task.Title}\" created", null, null, null));
            if (t.Blocked is not null)
            {
                db.ProjectActivities.Add(new ProjectActivity(now, project.Id, module.Id, task.Id, null, null, "system", ProjectActivityType.BlockerReported,
                    $"Blocker reported on {project.Code}-{task.TaskNumber}", t.Blocked, null, null));
            }

            created[t.Title] = task;
        }

        await db.SaveChangesAsync(cancellationToken);

        // A few self-reported work updates (kept separate from attendance).
        var employees = await db.Employees.Where(e => e.IsSampleData).ToDictionaryAsync(e => e.Email, e => e.Id, cancellationToken);
        var updates = new (string Who, string Task, int Day, decimal Hours, string Summary, string? Blockers)[]
        {
            ("sneha.iyer", "Upload API endpoint", -3, 4, "Built the multipart upload endpoint and storage service.", null),
            ("sneha.iyer", "Password reset flow", -2, 3, "Reset token generation and email template.", null),
            ("sneha.iyer", "Upload API endpoint", -1, 5, "Added chunked uploads and progress events.", null),
            ("rohan.das", "Upload API endpoint", -2, 3, "Reviewed the upload API and added unit tests.", null),
            ("rohan.das", "File type and size validation", -1, 2, "Size limits done; file type rules pending.", "Allowed file types not confirmed yet."),
            ("karan.malhotra", "Upload screen UI", -2, 6, "Drag-and-drop upload screen with progress bar.", null),
            ("karan.malhotra", "Dashboard layout", -1, 4, "Dashboard grid and widgets skeleton.", null),
            ("amit.patel", "Lead capture form", -6, 3, "Lead form fields and validation.", null),
        };
        foreach (var u in updates)
        {
            if (!created.TryGetValue(u.Task, out var task) || !employees.TryGetValue($"{u.Who}@{SampleEmailDomain}", out var employeeId))
            {
                continue;
            }

            db.EmployeeWorkUpdates.Add(new EmployeeWorkUpdate(employeeId, today.AddDays(u.Day), task.ProjectId, task.ModuleId, task.Id, u.Hours, u.Summary,
                u.Blockers, null));
        }

        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Sample project tasks created: {Count}", created.Count);
    }

    /// <summary>
    /// Development-only sample dependencies (Phase 2, Step 7), mirroring the example "Authentication → Patient Management → Appointment
    /// Management → Billing Management" plus a few DMS module and task dependencies, one of them behind a blocked, overdue task so a delayed
    /// chain is visible. Runs once: skipped when any dependency exists (deleted ones included). Only sample projects are touched.
    /// </summary>
    private async Task SeedSampleDependenciesAsync(CancellationToken cancellationToken)
    {
        if (await db.ModuleDependencies.IgnoreQueryFilters().AnyAsync(cancellationToken)
            || await db.TaskDependencies.IgnoreQueryFilters().AnyAsync(cancellationToken))
        {
            return;
        }

        var projects = await db.Projects.Where(p => p.IsSampleData && !p.IsArchived).ToDictionaryAsync(p => p.Code, cancellationToken);
        if (!projects.ContainsKey("DMS") && !projects.ContainsKey("HMS"))
        {
            return;
        }

        var ids = projects.Values.Select(p => p.Id).ToList();
        var modules = await db.ProjectModules.Where(m => ids.Contains(m.ProjectId)).ToListAsync(cancellationToken);
        var tasks = await db.ProjectTasks.Where(t => ids.Contains(t.ProjectId)).ToListAsync(cancellationToken);
        var now = clock.GetUtcNow().UtcDateTime;
        var count = 0;

        void Activity(Project project, int? moduleId, int? taskId, string summary) =>
            db.ProjectActivities.Add(new ProjectActivity(now, project.Id, moduleId, taskId, null, null, "system", ProjectActivityType.DependencyAdded,
                summary, null, null, null));

        foreach (var (code, dependent, prerequisite) in new[]
        {
            ("HMS", "Patient Management", "Authentication"),
            ("HMS", "Appointment Management", "Patient Management"),
            ("HMS", "Billing Management", "Appointment Management"),
            ("DMS", "Document Upload", "Database"),
            ("DMS", "Document Viewer", "Document Upload"),
        })
        {
            if (!projects.TryGetValue(code, out var project)
                || modules.FirstOrDefault(m => m.ProjectId == project.Id && m.Name == dependent) is not { } d
                || modules.FirstOrDefault(m => m.ProjectId == project.Id && m.Name == prerequisite) is not { } pre)
            {
                continue;
            }

            db.ModuleDependencies.Add(new ModuleDependency(project.Id, d.Id, pre.Id, DependencyStatus.Approved, "Sample dependency",
                project.ProjectManagerEmployeeId, now));
            Activity(project, d.Id, null, $"Sample dependency: module \"{d.Name}\" waits for \"{pre.Name}\"");
            project.TouchGraph();
            count++;
        }

        foreach (var (code, dependent, prerequisite, proposedBy) in new (string, string, string, string?)[]
        {
            ("DMS", "Upload API endpoint", "Database schema design", null),
            ("DMS", "Role-based authorization", "Login API with JWT", null),
            ("DMS", "Upload screen UI", "Upload API endpoint", null),
            ("DMS", "PDF viewer component", "File type and size validation", null),
            ("DMS", "Dashboard layout", "Role-based authorization", "karan.malhotra"),
        })
        {
            if (!projects.TryGetValue(code, out var project)
                || tasks.FirstOrDefault(t => t.ProjectId == project.Id && t.Title == dependent) is not { } d
                || tasks.FirstOrDefault(t => t.ProjectId == project.Id && t.Title == prerequisite) is not { } pre)
            {
                continue;
            }

            var requester = proposedBy is null
                ? project.ProjectManagerEmployeeId
                : await db.Employees.Where(e => e.Email == $"{proposedBy}@{SampleEmailDomain}").Select(e => (int?)e.Id).FirstOrDefaultAsync(cancellationToken);
            db.TaskDependencies.Add(new TaskDependency(project.Id, d.Id, pre.Id, proposedBy is null ? DependencyStatus.Approved : DependencyStatus.Proposed,
                proposedBy is null ? "Sample dependency" : "Sample proposal: the dashboard needs the role checks", requester, now));
            Activity(project, d.ModuleId, d.Id,
                $"Sample dependency {(proposedBy is null ? "added" : "proposed")}: {code}-{d.TaskNumber} \"{d.Title}\" waits for {code}-{pre.TaskNumber} \"{pre.Title}\"");
            project.TouchGraph();
            count++;
        }

        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Sample dependencies created: {Count}", count);
    }
}
