using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using IIPL.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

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

public sealed class WebSmokeTests(WebFactory factory) : IClassFixture<WebFactory>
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
}
