using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using IIPL.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace IIPL.Web.Tests;

/// <summary>Hosts the Web app on its own throw-away database and signs in through the real login form.</summary>
public sealed partial class WebFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string DatabaseName = "IIPLAttendanceMonitoring_WebTests";
    public string AdminEmail { get; } = "superadmin@webtests.iipl.local";
    public string AdminPassword { get; } = NewPassword();
    public string SamplePassword { get; } = NewPassword();

    private static string ConnectionString =>
        $"Server=(localdb)\\MSSQLLocalDB;Database={DatabaseName};Integrated Security=True;TrustServerCertificate=True;Encrypt=False";

    private static string NewPassword() => "Aa1!" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(12)).Replace('/', 'x').Replace('+', 'y');

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        var settings = new Dictionary<string, string>
        {
            ["ConnectionStrings:DefaultConnection"] = ConnectionString,
            ["Database:ApplyMigrationsOnStartup"] = "true",
            ["Database:SeedOnStartup"] = "true",
            ["Seed:SampleData"] = "true",
            ["Seed:SuperAdmin:Email"] = AdminEmail,
            ["Seed:SuperAdmin:Password"] = AdminPassword,
            ["Seed:SamplePassword"] = SamplePassword,
            ["AttendanceJobs:Enabled"] = "false",
            ["IntelliAssist:ApiKey"] = "",
            ["Serilog:MinimumLevel:Default"] = "Warning",
        };
        foreach (var (key, value) in settings)
        {
            builder.UseSetting(key, value);
        }
    }

    public async Task InitializeAsync()
    {
        await DropAsync();
        _ = Server;
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        foreach (var c in _clients.Values)
        {
            c.Dispose();
        }

        _gate.Dispose();
        await DropAsync();
        await base.DisposeAsync();
    }

    private static async Task DropAsync()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(ConnectionString).Options);
        if (db.Database.GetDbConnection().Database != DatabaseName)
        {
            throw new InvalidOperationException("Refusing to drop a non-test database.");
        }

        await db.Database.EnsureDeletedAsync();
    }

    private readonly Dictionary<string, HttpClient> _clients = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>One signed-in client per user, reused across tests (the login endpoint is rate limited).</summary>
    public async Task<HttpClient> SignInAsync(string user, string password)
    {
        await _gate.WaitAsync();
        try
        {
            if (!_clients.TryGetValue(user, out var client))
            {
                client = await NewSignedInClientAsync(user, password);
                _clients[user] = client;
            }

            return client;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<HttpClient> NewSignedInClientAsync(string user, string password)
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false, HandleCookies = true });
        var page = await client.GetStringAsync("/Account/Login");
        var token = TokenRegex().Match(page).Groups[1].Value;
        var response = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["UserName"] = user, ["Password"] = password, ["__RequestVerificationToken"] = token,
        }));
        if (response.StatusCode != HttpStatusCode.Redirect)
        {
            throw new InvalidOperationException("Sign-in failed with " + response.StatusCode);
        }

        return client;
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex TokenRegex();
}

public sealed partial class WebSmokeTests(WebFactory factory) : IClassFixture<WebFactory>
{
    [Fact]
    public async Task Anonymous_users_are_sent_to_login()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        var response = await client.GetAsync("/Dashboard/Management");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/Login", response.Headers.Location!.ToString(), StringComparison.Ordinal);
        Assert.True(response.Headers.Contains("Content-Security-Policy") || (await client.GetAsync("/Account/Login")).Headers.Contains("Content-Security-Policy"));
    }

    [Theory]
    [InlineData("/Dashboard/Management")]
    [InlineData("/Employees")]
    [InlineData("/Employees/Create")]
    [InlineData("/Organization")]
    [InlineData("/Organization?tab=branches")]
    [InlineData("/Organization?tab=designations")]
    [InlineData("/OfficeLocations")]
    [InlineData("/OfficeLocations/Edit")]
    [InlineData("/Shifts")]
    [InlineData("/Roles")]
    [InlineData("/Audit")]
    [InlineData("/Field/Manage")]
    [InlineData("/Field/Create")]
    [InlineData("/Account/Profile")]
    [InlineData("/Account/ChangePassword")]
    [InlineData("/Home/PrivacyNotice")]
    [InlineData("/web-api/dashboard/summary")]
    [InlineData("/web-api/dashboard/live")]
    [InlineData("/web-api/dashboard/trend?days=30")]
    [InlineData("/web-api/dashboard/departments")]
    [InlineData("/Projects")]
    [InlineData("/Projects?archived=true&mine=false")]
    [InlineData("/Projects/Create")]
    [InlineData("/Projects/Details/1")]
    [InlineData("/Projects/Edit/1")]
    [InlineData("/web-api/projects")]
    [InlineData("/web-api/projects/assignable")]
    [InlineData("/web-api/projects/1")]
    [InlineData("/web-api/projects/1/activity")]
    [InlineData("/web-api/projects/employees?search=a")]
    [InlineData("/Projects/1/Modules")]
    [InlineData("/Projects/1/Modules/Create")]
    [InlineData("/Projects/1/Modules/1")]
    [InlineData("/Projects/1/Modules/1/Edit")]
    [InlineData("/web-api/projects/1/modules")]
    [InlineData("/web-api/projects/1/modules/1")]
    [InlineData("/Tasks")]
    [InlineData("/Tasks?projectId=1&open=true")]
    [InlineData("/Tasks/Details/1")]
    [InlineData("/Tasks/Create?projectId=1")]
    [InlineData("/Tasks/Edit/1")]
    [InlineData("/MyWork")]
    [InlineData("/MyWork/History")]
    [InlineData("/web-api/tasks")]
    [InlineData("/web-api/tasks/1")]
    [InlineData("/ProjectMonitoring")]
    [InlineData("/ProjectMonitoring?closed=true")]
    [InlineData("/ProjectMonitoring/Details/1")]
    [InlineData("/EmployeeWork")]
    [InlineData("/EmployeeWork?search=Rohan")]
    [InlineData("/EmployeeWork/Details/6")]
    [InlineData("/web-api/project-dashboard/summary")]
    [InlineData("/web-api/project-dashboard/projects")]
    [InlineData("/web-api/project-dashboard/employees")]
    [InlineData("/web-api/project-dashboard/tasks")]
    [InlineData("/Dependencies")]
    [InlineData("/Projects/1/Dependencies")]
    [InlineData("/Projects/2/Dependencies")]
    [InlineData("/web-api/dependencies")]
    [InlineData("/web-api/dependencies/projects/1")]
    [InlineData("/web-api/dependencies/projects/1/analysis")]
    [InlineData("/web-api/dependencies/tasks/6")]
    [InlineData("/web-api/dependencies/projects/2/modules/7")]
    [InlineData("/web-api/project-dashboard/dependencies")]
    [InlineData("/DependencyGraph")]
    [InlineData("/DependencyGraph?projectId=2")]
    [InlineData("/web-api/dependency-graph")]
    [InlineData("/web-api/dependency-graph?projectId=1&status=blocked")]
    [InlineData("/web-api/dependency-graph?moduleId=7")]
    [InlineData("/web-api/my-work")]
    public async Task Administrator_pages_render(string url)
    {
        var client = await factory.SignInAsync(factory.AdminEmail, factory.AdminPassword);
        var response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("/Dashboard/Me")]
    [InlineData("/Attendance/History")]
    [InlineData("/Field/My")]
    [InlineData("/web-api/attendance/today")]
    [InlineData("/web-api/attendance/month?year=2026&month=12")]
    [InlineData("/web-api/field/mine")]
    public async Task Field_employee_pages_render(string url)
    {
        var client = await factory.SignInAsync("farhan.ali@sample.iipl.local", factory.SamplePassword);
        var response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("/Dashboard/Management")]
    [InlineData("/Employees")]
    [InlineData("/Roles")]
    [InlineData("/Audit")]
    public async Task Ordinary_employee_is_denied_management_pages(string url)
    {
        var client = await factory.SignInAsync("sanjay.bhatt@sample.iipl.local", factory.SamplePassword);
        var response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("AccessDenied", response.Headers.Location!.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Managing_director_sees_employee_attendance_and_detail_pages()
    {
        var client = await factory.SignInAsync("rajesh.kumar@sample.iipl.local", factory.SamplePassword);
        foreach (var url in new[] { "/Dashboard/Management", "/Attendance/Employee/2", "/Employees/Details/2", "/Field/Manage" })
        {
            var response = await client.GetAsync(url);
            Assert.True(response.StatusCode == HttpStatusCode.OK, url + " returned " + response.StatusCode);
        }
    }

    // ------------------------------------------------------------ Phase 2: projects
    // Sample projects in a fresh test database: 1 = DMS (manager Neha Gupta; Rohan, Sneha, Karan, Ankit), 2 = HMS (manager Ankit Verma;
    // Neha, Rohan, Karan), 3 = CRM (manager Pooja Nair; Amit, Divya, Sneha, Kavita; Farhan released).

    [Fact]
    public async Task Ordinary_employee_sees_only_own_projects_and_cannot_manage_them()
    {
        var client = await factory.SignInAsync("sanjay.bhatt@sample.iipl.local", factory.SamplePassword);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Projects")).StatusCode);

        var list = await client.GetStringAsync("/web-api/projects");
        Assert.Contains("\"totalCount\":0", list, StringComparison.Ordinal);

        foreach (var url in new[] { "/Projects/Create", "/Projects/Details/1", "/Projects/Edit/1" })
        {
            var response = await client.GetAsync(url);
            Assert.True(response.StatusCode == HttpStatusCode.Redirect && response.Headers.Location!.ToString().Contains("AccessDenied", StringComparison.Ordinal),
                url + " returned " + response.StatusCode);
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/web-api/projects/employees")).StatusCode);
    }

    [Fact]
    public async Task Developer_sees_assigned_projects_but_not_others()
    {
        var client = await factory.SignInAsync("rohan.das@sample.iipl.local", factory.SamplePassword);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Projects/Details/1")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Projects/Details/2")).StatusCode);

        var crm = await client.GetAsync("/Projects/Details/3");
        Assert.Equal(HttpStatusCode.Redirect, crm.StatusCode);
        Assert.Contains("AccessDenied", crm.Headers.Location!.ToString(), StringComparison.Ordinal);

        var edit = await client.GetAsync("/Projects/Edit/1");
        Assert.Equal(HttpStatusCode.Redirect, edit.StatusCode);
    }

    [Fact]
    public async Task Project_manager_can_edit_own_project_and_team_leader_sees_team_projects_read_only()
    {
        var client = await factory.SignInAsync("neha.gupta@sample.iipl.local", factory.SamplePassword);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Projects/Edit/1")).StatusCode);

        // CRM is visible through the team scope (Sneha reports to Neha) but Neha cannot edit it.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Projects/Details/3")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/Projects/Edit/3")).StatusCode);
    }

    [Fact]
    public async Task Managing_director_creates_a_project_and_it_becomes_assignable()
    {
        var client = await factory.SignInAsync("rajesh.kumar@sample.iipl.local", factory.SamplePassword);
        var form = await client.GetStringAsync("/Projects/Create");
        var token = ProjectTokenRegex().Match(form).Groups[1].Value;
        var response = await client.PostAsync("/Projects/Create", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Code"] = "smk", ["Name"] = "Smoke Test Project", ["Priority"] = "High", ["Status"] = "NotStarted",
            ["StartDate"] = "2026-12-01", ["ExpectedEndDate"] = "2027-03-31", ["__RequestVerificationToken"] = token,
        }));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Projects/Details/", response.Headers.Location!.ToString(), StringComparison.Ordinal);

        var assignable = await client.GetStringAsync("/web-api/projects/assignable");
        Assert.Contains("Smoke Test Project", assignable, StringComparison.Ordinal);
        Assert.Contains("SMK", assignable, StringComparison.Ordinal);

        var details = await client.GetStringAsync(response.Headers.Location!.ToString());
        Assert.Contains("Project SMK created", details, StringComparison.Ordinal);
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex ProjectTokenRegex();

    // ------------------------------------------------------------ Phase 2: modules
    // Sample modules: DMS has 5 (Authentication, Document Upload, Document Viewer, Database, Frontend), HMS 4, CRM 2.

    [Fact]
    public async Task Project_manager_manages_modules_of_own_project()
    {
        var client = await factory.SignInAsync("neha.gupta@sample.iipl.local", factory.SamplePassword);
        var list = await client.GetStringAsync("/Projects/1/Modules");
        Assert.Contains("Document Upload", list, StringComparison.Ordinal);
        Assert.Contains("New module", list, StringComparison.Ordinal);
        Assert.Contains("1/3 tasks", list, StringComparison.Ordinal);

        var form = await client.GetStringAsync("/Projects/1/Modules/Create");
        var token = ProjectTokenRegex().Match(form).Groups[1].Value;
        var created = await client.PostAsync("/Projects/1/Modules/Create", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Name"] = "Reporting", ["Priority"] = "Medium", ["SortOrder"] = "60", ["StartDate"] = "2026-12-01", ["DueDate"] = "2027-01-31",
            ["__RequestVerificationToken"] = token,
        }));
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        var details = await client.GetStringAsync(created.Headers.Location!.ToString());
        Assert.Contains("Reporting", details, StringComparison.Ordinal);
        Assert.Contains("Assign project member", details, StringComparison.Ordinal);

        // Duplicate module names in one project are refused.
        var again = await client.PostAsync("/Projects/1/Modules/Create", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Name"] = "Reporting", ["Priority"] = "Medium", ["SortOrder"] = "70", ["__RequestVerificationToken"] = token,
        }));
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Contains("already has a module", await again.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // HMS is managed by Ankit: Neha is a member there, so she can view its modules but not manage them.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Projects/2/Modules")).StatusCode);
        var hmsCreate = await client.GetAsync("/Projects/2/Modules/Create");
        Assert.Equal(HttpStatusCode.Redirect, hmsCreate.StatusCode);
        Assert.Contains("AccessDenied", hmsCreate.Headers.Location!.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Developer_sees_modules_read_only_and_outsiders_are_refused()
    {
        var client = await factory.SignInAsync("rohan.das@sample.iipl.local", factory.SamplePassword);
        var list = await client.GetStringAsync("/Projects/1/Modules");
        Assert.Contains("Authentication", list, StringComparison.Ordinal);
        Assert.DoesNotContain("New module", list, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/web-api/projects/1/modules")).StatusCode);

        var crm = await client.GetAsync("/Projects/3/Modules");
        Assert.Equal(HttpStatusCode.Redirect, crm.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/web-api/projects/3/modules")).StatusCode);

        var outsider = await factory.SignInAsync("sanjay.bhatt@sample.iipl.local", factory.SamplePassword);
        Assert.Equal(HttpStatusCode.Redirect, (await outsider.GetAsync("/Projects/1/Modules/1")).StatusCode);
    }

    // ------------------------------------------------------------ Phase 2: tasks and My work
    // Sample tasks (ids in a fresh database): DMS-1..10 = ids 1..10, e.g. 2 "Password reset flow" (Sneha, in progress),
    // 3 "Role-based authorization" (Rohan, to do), 5 "File type and size validation" (Rohan, blocked). DMS modules: 1 Authentication .. 5 Frontend.

    [Fact]
    public async Task Assignee_starts_own_task_and_logs_work_but_cannot_plan_or_touch_others()
    {
        var client = await factory.SignInAsync("rohan.das@sample.iipl.local", factory.SamplePassword);
        var myWork = await client.GetStringAsync("/MyWork");
        Assert.Contains("Role-based authorization", myWork, StringComparison.Ordinal);
        Assert.Contains("Daily work update", myWork, StringComparison.Ordinal);
        var token = ProjectTokenRegex().Match(myWork).Groups[1].Value;

        var start = await client.PostAsync("/Tasks/Status/3", Form(token, ("status", "InProgress"), ("returnUrl", "/MyWork")));
        Assert.Equal(HttpStatusCode.Redirect, start.StatusCode);
        Assert.Equal("/MyWork", start.Headers.Location!.ToString());
        Assert.Contains("In progress", await client.GetStringAsync("/Tasks/Details/3"), StringComparison.Ordinal);

        // Planning moves stay with managers; other people's tasks are off limits.
        Assert.Contains("AccessDenied", (await client.PostAsync("/Tasks/Status/3", Form(token, ("status", "Cancelled")))).Headers.Location!.ToString(),
            StringComparison.Ordinal);
        Assert.Contains("AccessDenied", (await client.PostAsync("/Tasks/Progress/2", Form(token, ("percent", "80")))).Headers.Location!.ToString(),
            StringComparison.Ordinal);
        Assert.Contains("AccessDenied", (await client.GetAsync("/Tasks/Edit/1")).Headers.Location!.ToString(), StringComparison.Ordinal);

        var update = await client.PostAsync("/MyWork/WorkUpdate", Form(token, ("projectId", "1"), ("taskId", "3"), ("hoursSpent", "2"),
            ("summary", "Role checks for the document API"), ("progressAfter", "20")));
        Assert.Equal(HttpStatusCode.Redirect, update.StatusCode);
        Assert.Contains("Work update saved", await client.GetStringAsync("/MyWork"), StringComparison.Ordinal);
        Assert.Contains("20%", await client.GetStringAsync("/Tasks/Details/3"), StringComparison.Ordinal);

        // A day cannot exceed 24 self-reported hours.
        await client.PostAsync("/MyWork/WorkUpdate", Form(token, ("projectId", "1"), ("hoursSpent", "23"), ("summary", "Too much")));
        Assert.Contains("cannot exceed 24 hours", await client.GetStringAsync("/MyWork"), StringComparison.Ordinal);

        // A blocker needs a reason.
        await client.PostAsync("/Tasks/Status/3", Form(token, ("status", "Blocked"), ("note", "")));
        Assert.Contains("Describe what is blocking", await client.GetStringAsync("/Tasks/Details/3"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Project_manager_creates_and_assigns_tasks_and_assignee_joins_the_module()
    {
        var client = await factory.SignInAsync("neha.gupta@sample.iipl.local", factory.SamplePassword);
        var form = await client.GetStringAsync("/Tasks/Create?projectId=1&moduleId=3");
        var token = ProjectTokenRegex().Match(form).Groups[1].Value;
        var ankit = Regex.Match(form, "<option value=\"(\\d+)\">Ankit Verma").Groups[1].Value;
        Assert.False(string.IsNullOrEmpty(ankit));

        var created = await client.PostAsync("/Tasks/Create", Form(token, ("ProjectId", "1"), ("ModuleId", "3"), ("Title", "Viewer accessibility review"),
            ("Priority", "High"), ("InitialStatus", "ToDo"), ("EstimatedHours", "4"), ("AssigneeEmployeeId", ankit)));
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        var details = await client.GetStringAsync(created.Headers.Location!.ToString());
        Assert.Contains("Viewer accessibility review", details, StringComparison.Ordinal);
        Assert.Contains("Ankit Verma", details, StringComparison.Ordinal);

        // Ankit was not in the Document Viewer module; assigning the task added him (logged).
        var module = await client.GetStringAsync("/Projects/1/Modules/3");
        Assert.Contains("Ankit Verma", module, StringComparison.Ordinal);
        Assert.Contains("Viewer accessibility review", module, StringComparison.Ordinal);

        // Neha is not the manager of HMS, so she cannot plan its tasks.
        Assert.Contains("AccessDenied", (await client.GetAsync("/Tasks/Create?projectId=2")).Headers.Location!.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Employee_without_projects_sees_empty_my_work_and_no_tasks()
    {
        var client = await factory.SignInAsync("sanjay.bhatt@sample.iipl.local", factory.SamplePassword);
        Assert.Contains("No open tasks assigned to you", await client.GetStringAsync("/MyWork"), StringComparison.Ordinal);
        Assert.Contains("\"totalCount\":0", await client.GetStringAsync("/web-api/tasks"), StringComparison.Ordinal);
        Assert.Contains("AccessDenied", (await client.GetAsync("/Tasks/Details/1")).Headers.Location!.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Managing_director_monitors_projects_employees_and_sees_dashboard_panel()
    {
        var client = await factory.SignInAsync("rajesh.kumar@sample.iipl.local", factory.SamplePassword);

        var dashboard = await client.GetStringAsync("/Dashboard/Management");
        Assert.Contains("id=\"project-stats\"", dashboard, StringComparison.Ordinal);
        Assert.Contains("project-stats.js", dashboard, StringComparison.Ordinal);
        Assert.Contains("id=\"k-present\"", dashboard, StringComparison.Ordinal); // attendance KPIs unchanged

        var summary = await client.GetStringAsync("/web-api/project-dashboard/summary");
        Assert.Contains("\"projects\":{\"total\":", summary, StringComparison.Ordinal);
        Assert.Contains("\"tasks\":{\"total\":", summary, StringComparison.Ordinal);

        var projects = await client.GetStringAsync("/ProjectMonitoring");
        Assert.Contains("DMS", projects, StringComparison.Ordinal);
        Assert.Contains("HMS", projects, StringComparison.Ordinal);

        var detail = await client.GetStringAsync("/ProjectMonitoring/Details/1");
        Assert.Contains("Employee progress", detail, StringComparison.Ordinal);
        Assert.Contains("Module assignments", detail, StringComparison.Ordinal);

        var employees = await client.GetStringAsync("/EmployeeWork");
        Assert.Contains("Rohan Das", employees, StringComparison.Ordinal);
        Assert.Contains("Farhan Ali", employees, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/EmployeeWork/Details/99999")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/ProjectMonitoring/Details/99999")).StatusCode);
    }

    [Fact]
    public async Task Team_leader_monitors_only_own_team()
    {
        var client = await factory.SignInAsync("neha.gupta@sample.iipl.local", factory.SamplePassword);
        var employees = await client.GetStringAsync("/EmployeeWork");
        Assert.Contains("Rohan Das", employees, StringComparison.Ordinal);
        Assert.DoesNotContain("Farhan Ali", employees, StringComparison.Ordinal);

        var farhan = await client.GetAsync("/EmployeeWork?search=Farhan");
        Assert.Contains("No employees in your scope", await farhan.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Employee_and_hr_manager_cannot_open_project_monitoring()
    {
        var employee = await factory.SignInAsync("sanjay.bhatt@sample.iipl.local", factory.SamplePassword);
        foreach (var url in new[] { "/ProjectMonitoring", "/EmployeeWork", "/EmployeeWork/Details/6" })
        {
            var response = await employee.GetAsync(url);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Contains("AccessDenied", response.Headers.Location!.ToString(), StringComparison.Ordinal);
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await employee.GetAsync("/web-api/project-dashboard/summary")).StatusCode);

        var hr = await factory.SignInAsync("priya.sharma@sample.iipl.local", factory.SamplePassword);
        var dashboard = await hr.GetStringAsync("/Dashboard/Management");
        Assert.DoesNotContain("id=\"project-stats\"", dashboard, StringComparison.Ordinal);
        Assert.Contains("id=\"k-present\"", dashboard, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Managing_director_sees_sample_dependencies_bottleneck_and_delay_impact()
    {
        var client = await factory.SignInAsync("rajesh.kumar@sample.iipl.local", factory.SamplePassword);
        Assert.Contains("DMS", await client.GetStringAsync("/Dependencies"), StringComparison.Ordinal);

        var hms = await client.GetStringAsync("/Projects/2/Dependencies");
        Assert.Contains("Patient Management", hms, StringComparison.Ordinal);
        Assert.Contains("Billing Management", hms, StringComparison.Ordinal);

        var dms = await client.GetStringAsync("/Projects/1/Dependencies");
        Assert.Contains("Bottlenecks &amp; delayed chains", dms, StringComparison.Ordinal);
        Assert.Contains("File type and size validation</strong> <span class=\"pill pill-danger no-dot\">blocked and overdue", dms, StringComparison.Ordinal);
        Assert.Contains("Waiting for approval", dms, StringComparison.Ordinal);

        var analysis = await client.GetStringAsync("/web-api/dependencies/projects/1/analysis");
        var rohan = Regex.Match(analysis, "\"id\":(\\d+),\"name\":\"Rohan Das\"").Groups[1].Value;
        Assert.NotEmpty(rohan);
        var impact = await client.GetStringAsync($"/Projects/1/Dependencies?impactEmployeeId={rohan}&delayDays=5");
        Assert.Contains("open task(s) slip by 5 day(s)", impact, StringComparison.Ordinal);
        Assert.Contains("PDF viewer component", impact, StringComparison.Ordinal);

        Assert.Contains("File type and size validation", await client.GetStringAsync("/web-api/project-dashboard/dependencies"), StringComparison.Ordinal);
        Assert.Contains("Bottlenecks", await client.GetStringAsync("/ProjectMonitoring/Details/1"), StringComparison.Ordinal);
        Assert.Contains("Work others depend on", await client.GetStringAsync($"/EmployeeWork/Details/{rohan}"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Circular_cross_project_and_self_dependencies_are_refused()
    {
        var client = await factory.SignInAsync("rajesh.kumar@sample.iipl.local", factory.SamplePassword);
        var token = ProjectTokenRegex().Match(await client.GetStringAsync("/Projects/2/Dependencies")).Groups[1].Value;

        async Task<string> AddAsync(string kind, string dependent, string prerequisite)
        {
            var response = await client.PostAsync("/Projects/2/Dependencies/Add",
                Form(token, ("kind", kind), ("dependentId", dependent), ("prerequisiteId", prerequisite)));
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            return await client.GetStringAsync("/Projects/2/Dependencies");
        }

        // HMS: Patient (7) waits for Authentication (6), Appointment (8) for Patient, Billing (9) for Appointment.
        Assert.Contains("would create a circular dependency", await AddAsync("Module", "6", "9"), StringComparison.Ordinal);
        Assert.Contains("would create a circular dependency", await AddAsync("Module", "6", "7"), StringComparison.Ordinal);
        Assert.Contains("must belong to this project", await AddAsync("Module", "7", "1"), StringComparison.Ordinal);
        Assert.Contains("cannot depend on itself", await AddAsync("Module", "7", "7"), StringComparison.Ordinal);
        Assert.Contains("already exists", await AddAsync("Module", "7", "6"), StringComparison.Ordinal);
        // Cross-level deadlock: a task of Authentication waiting for a task of Appointment management.
        Assert.Contains("would create a circular dependency", await AddAsync("Task", "11", "13"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unfinished_prerequisites_block_starting_unless_the_manager_overrides()
    {
        var client = await factory.SignInAsync("rajesh.kumar@sample.iipl.local", factory.SamplePassword);
        var token = ProjectTokenRegex().Match(await client.GetStringAsync("/Tasks/Details/6")).Groups[1].Value;

        // DMS-6 "PDF viewer component" waits for the blocked DMS-5 and for the Document Upload module.
        await client.PostAsync("/Tasks/Status/6", Form(token, ("status", "InProgress")));
        var refused = await client.GetStringAsync("/Tasks/Details/6");
        Assert.Contains("waits for unfinished prerequisites", refused, StringComparison.Ordinal);
        Assert.Contains("Override dependencies", refused, StringComparison.Ordinal);

        await client.PostAsync("/Tasks/Status/6", Form(token, ("status", "InProgress"), ("overrideDependencies", "true")));
        var started = await client.GetStringAsync("/Tasks/Details/6");
        Assert.Contains("prerequisite check overridden", started, StringComparison.Ordinal);

        // HMS module Patient Management (7) waits for Authentication (6).
        await client.PostAsync("/Projects/2/Modules/7/Status", Form(token, ("status", "InProgress")));
        Assert.Contains("waits for unfinished module(s): Authentication", await client.GetStringAsync("/Projects/2/Modules/7"), StringComparison.Ordinal);
        await client.PostAsync("/Projects/2/Modules/7/Status", Form(token, ("status", "InProgress"), ("overrideDependencies", "true")));
        Assert.Contains("(dependency check overridden)", await client.GetStringAsync("/Projects/2/Modules/7"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Assignee_proposes_for_own_task_and_only_managers_approve()
    {
        var rohan = await factory.SignInAsync("rohan.das@sample.iipl.local", factory.SamplePassword);
        var page = await rohan.GetStringAsync("/Tasks/Details/3");
        Assert.Contains("Propose", page, StringComparison.Ordinal);
        var token = ProjectTokenRegex().Match(page).Groups[1].Value;

        await rohan.PostAsync("/Projects/1/Dependencies/Add", Form(token, ("kind", "Task"), ("dependentId", "3"), ("prerequisiteId", "2"),
            ("returnUrl", "/Tasks/Details/3")));
        Assert.Contains("pill-warning no-dot\">Proposed", await rohan.GetStringAsync("/Tasks/Details/3"), StringComparison.Ordinal);

        // Not his task: refused. Approving the sample proposal (task dependency 5): refused.
        var other = await rohan.PostAsync("/Projects/1/Dependencies/Add", Form(token, ("kind", "Task"), ("dependentId", "9"), ("prerequisiteId", "2")));
        Assert.Contains("AccessDenied", other.Headers.Location!.ToString(), StringComparison.Ordinal);
        var approve = await rohan.PostAsync("/Projects/1/Dependencies/Task/5/Approve", Form(token));
        Assert.Contains("AccessDenied", approve.Headers.Location!.ToString(), StringComparison.Ordinal);

        var md = await factory.SignInAsync("rajesh.kumar@sample.iipl.local", factory.SamplePassword);
        var mdToken = ProjectTokenRegex().Match(await md.GetStringAsync("/Projects/1/Dependencies")).Groups[1].Value;
        Assert.Equal(HttpStatusCode.Redirect, (await md.PostAsync("/Projects/1/Dependencies/Task/5/Approve", Form(mdToken))).StatusCode);
        Assert.Contains("Dependency approved.", await md.GetStringAsync("/Projects/1/Dependencies"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Employee_without_dependency_rights_cannot_open_dependency_pages()
    {
        var client = await factory.SignInAsync("sanjay.bhatt@sample.iipl.local", factory.SamplePassword);
        Assert.Contains("AccessDenied", (await client.GetAsync("/Dependencies")).Headers.Location!.ToString(), StringComparison.Ordinal);
        Assert.Contains("AccessDenied", (await client.GetAsync("/Projects/1/Dependencies")).Headers.Location!.ToString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/web-api/dependencies/projects/1")).StatusCode);
    }

    [Fact]
    public async Task Concurrent_graph_edits_of_one_project_conflict()
    {
        // Every dependency change bumps Project.GraphRevision; two edits from the same starting state cannot both be saved.
        using var first = factory.Services.CreateScope();
        using var second = factory.Services.CreateScope();
        var a = first.ServiceProvider.GetRequiredService<AppDbContext>();
        var b = second.ServiceProvider.GetRequiredService<AppDbContext>();
        var p1 = await a.Projects.FirstAsync(p => p.Code == "CRM");
        var p2 = await b.Projects.FirstAsync(p => p.Code == "CRM");

        p1.TouchGraph();
        await a.SaveChangesAsync();
        p2.TouchGraph();
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => b.SaveChangesAsync());
    }

    [Fact]
    public async Task Dependency_graph_shows_the_hms_chain_with_people_and_filters_on_the_server()
    {
        var client = await factory.SignInAsync("rajesh.kumar@sample.iipl.local", factory.SamplePassword);
        var page = await client.GetStringAsync("/DependencyGraph?projectId=2");
        Assert.Contains("id=\"dep-graph\"", page, StringComparison.Ordinal);
        Assert.Contains("dependency-graph.js", page, StringComparison.Ordinal);
        Assert.Contains("echarts@5.6.0", page, StringComparison.Ordinal);

        var hms = await client.GetStringAsync("/web-api/dependency-graph?projectId=2");
        foreach (var label in new[] { "\"label\":\"Authentication\"", "\"label\":\"Patient Management\"", "\"label\":\"Appointment Management\"",
                     "\"label\":\"Billing Management\"", "\"kind\":\"moduleDependency\"", "\"kind\":\"employee\"", "\"isShared\":true", "\"insights\":" })
        {
            Assert.Contains(label, hms, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("\"code\":\"DMS\"", hms, StringComparison.Ordinal);
        var blocked = await client.GetStringAsync("/web-api/dependency-graph?projectId=1&status=blocked");
        Assert.Contains("File type and size validation", blocked, StringComparison.Ordinal);
        Assert.DoesNotContain("Dashboard layout", blocked, StringComparison.Ordinal);
        Assert.Contains("\"isDelayedChain\":true", await client.GetStringAsync("/web-api/dependency-graph?projectId=1"), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/web-api/dependency-graph?projectId=99999")).StatusCode);
    }

    [Fact]
    public async Task Dependency_graph_is_refused_without_dependency_rights()
    {
        foreach (var email in new[] { "sanjay.bhatt@sample.iipl.local", "priya.sharma@sample.iipl.local" })
        {
            var client = await factory.SignInAsync(email, factory.SamplePassword);
            Assert.Contains("AccessDenied", (await client.GetAsync("/DependencyGraph")).Headers.Location!.ToString(), StringComparison.Ordinal);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/web-api/dependency-graph")).StatusCode);
            Assert.DoesNotContain("Dependency graph", await client.GetStringAsync("/Dashboard/Me"), StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("project-employees", "Project-wise employee report", "Project")]
    [InlineData("employee-projects", "Employee-wise project report", "Employee code")]
    [InlineData("module-progress", "Module-wise progress report", "Project")]
    [InlineData("task-completion", "Task completion report", "Project")]
    [InlineData("delayed-tasks", "Delayed task report", "Project")]
    [InlineData("employee-workload", "Employee workload report", "Employee code")]
    [InlineData("project-dependencies", "Project dependency report", "Project")]
    [InlineData("employee-contribution", "Employee contribution report", "Employee code")]
    [InlineData("project-completion", "Project completion report", "Code")]
    public async Task Each_report_renders_and_exports_a_valid_workbook_and_csv(string slug, string title, string firstHeader)
    {
        var client = await factory.SignInAsync("rajesh.kumar@sample.iipl.local", factory.SamplePassword);
        var page = await client.GetStringAsync("/ProjectReports/Report/" + slug);
        Assert.Contains(title, page, StringComparison.Ordinal);
        Assert.Contains("Export Excel", page, StringComparison.Ordinal);

        // Follow the links the page renders, so a link that loses the report key fails here.
        var (excelHref, csvHref) = ExportLinks(page);
        Assert.Equal("/ProjectReports/Export/" + slug, excelHref);
        Assert.Equal("/ProjectReports/Export/" + slug + "?format=csv", csvHref);

        var xlsx = await client.GetAsync(excelHref);
        Assert.Equal(HttpStatusCode.OK, xlsx.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", xlsx.Content.Headers.ContentType!.MediaType);
        var fileName = xlsx.Content.Headers.ContentDisposition!.FileNameStar ?? xlsx.Content.Headers.ContentDisposition.FileName!;
        Assert.Matches(@"^""?IIPL-" + slug + @"-\d{4}-\d{2}-\d{2}\.xlsx""?$", fileName);
        using (var workbook = new XLWorkbook(await xlsx.Content.ReadAsStreamAsync()))
        {
            var sheet = workbook.Worksheet(1);
            Assert.Single(sheet.Pictures);
            Assert.Contains(IIPL.Application.ProjectReports.ReportFormat.CompanyName, sheet.Cell(1, 1).GetString(), StringComparison.Ordinal);
            Assert.Equal(title, sheet.Cell(2, 1).GetString());
            var header = sheet.CellsUsed(c => c.GetString() == firstHeader && c.Style.Font.Bold).FirstOrDefault();
            Assert.NotNull(header);
            Assert.Equal(1, header!.Address.ColumnNumber);
            Assert.True(sheet.SheetView.SplitRow >= header.Address.RowNumber); // header row frozen
        }

        var csv = await client.GetAsync(csvHref);
        Assert.Equal("text/csv", csv.Content.Headers.ContentType!.MediaType);
        var bytes = await csv.Content.ReadAsByteArrayAsync();
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        var csvText = System.Text.Encoding.UTF8.GetString(bytes[3..]);
        Assert.StartsWith(IIPL.Application.ProjectReports.ReportFormat.CompanyName + ",", csvText, StringComparison.Ordinal);
        Assert.Contains("\r\n" + firstHeader + ",", csvText, StringComparison.Ordinal);

        Assert.Contains("\"title\":\"" + title + "\"", await client.GetStringAsync("/web-api/project-reports/" + slug), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Export_links_keep_the_report_and_the_current_filters()
    {
        var client = await factory.SignInAsync("rajesh.kumar@sample.iipl.local", factory.SamplePassword);
        var page = await client.GetStringAsync("/ProjectReports/Report/task-completion?projectId=1&from=2026-11-01&to=2026-12-15");
        var (excelHref, csvHref) = ExportLinks(page);
        Assert.StartsWith("/ProjectReports/Export/task-completion?", excelHref, StringComparison.Ordinal);
        foreach (var part in new[] { "projectId=1", "from=2026-11-01", "to=2026-12-15" })
        {
            Assert.Contains(part, excelHref, StringComparison.Ordinal);
            Assert.Contains(part, csvHref, StringComparison.Ordinal);
        }
        Assert.Contains("format=csv", csvHref, StringComparison.Ordinal);
        Assert.DoesNotContain("format=", excelHref, StringComparison.Ordinal);

        var xlsx = await client.GetAsync(excelHref);
        Assert.Equal(HttpStatusCode.OK, xlsx.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", xlsx.Content.Headers.ContentType!.MediaType);
        var csv = await client.GetAsync(csvHref);
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        Assert.Equal("text/csv", csv.Content.Headers.ContentType!.MediaType);
    }

    private static (string Excel, string Csv) ExportLinks(string page)
    {
        static string Href(string page, string label)
        {
            var m = System.Text.RegularExpressions.Regex.Match(page,
                "<a[^>]*href=\"(?<href>[^\"]*)\"[^>]*>(?:(?!</a>).)*" + label, System.Text.RegularExpressions.RegexOptions.Singleline);
            Assert.True(m.Success, "No link labelled " + label);
            return System.Net.WebUtility.HtmlDecode(m.Groups["href"].Value);
        }
        return (Href(page, "Export Excel"), Href(page, "CSV</a>"));
    }

    [Fact]
    public async Task Reports_contain_the_sample_projects_and_validate_filters()
    {
        var client = await factory.SignInAsync("rajesh.kumar@sample.iipl.local", factory.SamplePassword);
        var index = await client.GetStringAsync("/ProjectReports");
        Assert.Equal(9, Regex.Count(index, "report-card"));

        var delayed = await client.GetStringAsync("/web-api/project-reports/delayed-tasks?projectId=1");
        Assert.Contains("File type and size validation", delayed, StringComparison.Ordinal);
        Assert.DoesNotContain("HMS-", delayed, StringComparison.Ordinal);
        var completion = await client.GetStringAsync("/web-api/project-reports/project-completion");
        foreach (var code in new[] { "\"DMS\"", "\"HMS\"", "\"CRM\"" })
        {
            Assert.Contains(code, completion, StringComparison.Ordinal);
        }

        var deps = await client.GetStringAsync("/web-api/project-reports/project-dependencies?projectId=2");
        Assert.Contains("Patient Management", deps, StringComparison.Ordinal);
        Assert.Contains("blocking work now", deps, StringComparison.Ordinal);
        Assert.Contains("not attendance time", await client.GetStringAsync("/web-api/project-reports/employee-contribution"), StringComparison.Ordinal);

        var badPeriod = await client.GetStringAsync("/ProjectReports/Report/task-completion?from=2026-12-10&to=2026-12-01");
        Assert.Contains("The start date must be on or before the end date.", badPeriod, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/ProjectReports/Export/task-completion?from=2026-12-10&to=2026-12-01")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/ProjectReports/Report/no-such-report")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/web-api/project-reports/module-progress?projectId=99999")).StatusCode);
    }

    [Fact]
    public async Task Workload_analytics_shows_limits_groups_and_insights()
    {
        var client = await factory.SignInAsync("rajesh.kumar@sample.iipl.local", factory.SamplePassword);
        var page = await client.GetStringAsync("/Workload");
        Assert.Contains("Workload analytics", page, StringComparison.Ordinal);
        Assert.Contains("Insights", page, StringComparison.Ordinal);
        Assert.Contains("workload.js", page, StringComparison.Ordinal);
        Assert.Contains("Modules depending on one person", page, StringComparison.Ordinal);

        var json = await client.GetStringAsync("/web-api/workload");
        Assert.Contains("\"maxActiveProjects\":3", json, StringComparison.Ordinal);
        Assert.Contains("\"maxOpenTasks\":10", json, StringComparison.Ordinal);
        Assert.Contains("\"insights\":[", json, StringComparison.Ordinal);
        Assert.Contains("\"departments\":[", json, StringComparison.Ordinal);
        Assert.Contains("Neha Gupta", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reports_and_workload_respect_permissions_and_scope()
    {
        foreach (var email in new[] { "sanjay.bhatt@sample.iipl.local", "priya.sharma@sample.iipl.local" })
        {
            var denied = await factory.SignInAsync(email, factory.SamplePassword);
            foreach (var url in new[] { "/ProjectReports", "/ProjectReports/Report/project-completion", "/ProjectReports/Export/employee-workload", "/Workload" })
            {
                var response = await denied.GetAsync(url);
                Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
                Assert.Contains("AccessDenied", response.Headers.Location!.ToString(), StringComparison.Ordinal);
            }

            Assert.Equal(HttpStatusCode.Forbidden, (await denied.GetAsync("/web-api/project-reports")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await denied.GetAsync("/web-api/workload")).StatusCode);
            var menu = await denied.GetStringAsync("/Dashboard/Me");
            Assert.DoesNotContain("Project reports", menu, StringComparison.Ordinal);
            Assert.DoesNotContain("Workload analytics", menu, StringComparison.Ordinal);
        }

        // The team leader sees her team only (Rohan reports to her; Farhan does not).
        int farhan;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            farhan = await db.Employees.Where(e => e.FirstName == "Farhan").Select(e => e.Id).FirstAsync();
        }

        var neha = await factory.SignInAsync("neha.gupta@sample.iipl.local", factory.SamplePassword);
        var workload = await neha.GetStringAsync("/web-api/project-reports/employee-workload");
        Assert.Contains("Rohan Das", workload, StringComparison.Ordinal);
        Assert.DoesNotContain("Farhan", workload, StringComparison.Ordinal);
        Assert.DoesNotContain("Farhan", await neha.GetStringAsync("/web-api/workload"), StringComparison.Ordinal);
        var outOfScope = await neha.GetAsync($"/ProjectReports/Export/employee-workload?employeeId={farhan}");
        Assert.Contains("AccessDenied", outOfScope.Headers.Location!.ToString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Forbidden, (await neha.GetAsync($"/web-api/project-reports/employee-contribution?employeeId={farhan}")).StatusCode);
        Assert.Contains("Project reports", await neha.GetStringAsync("/Dashboard/Me"), StringComparison.Ordinal);
    }

    private static FormUrlEncodedContent Form(string token, params (string Key, string Value)[] fields) =>
        new([.. fields.Select(f => new KeyValuePair<string, string>(f.Key, f.Value)), new("__RequestVerificationToken", token)]);
}
