using System.Security.Cryptography;
using IIPL.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace IIPL.IntegrationTests;

/// <summary>
/// Hosts the API against its own throw-away LocalDB database (IIPLAttendanceMonitoring_Tests).
/// Passwords and the signing key are generated per run and never written anywhere.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string DatabaseName = "IIPLAttendanceMonitoring_Tests";

    public string AdminEmail { get; } = "superadmin@tests.iipl.local";
    public string AdminPassword { get; } = NewPassword();

    private static string ConnectionString =>
        Environment.GetEnvironmentVariable("IIPL_TEST_CONNECTION")
        ?? $"Server=(localdb)\\MSSQLLocalDB;Database={DatabaseName};Integrated Security=True;TrustServerCertificate=True;Encrypt=False";

    public static string NewPassword() => "Aa1!" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(12)).Replace('/', 'x').Replace('+', 'y');

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        // UseSetting (not ConfigureAppConfiguration) so the values are visible while Program builds its services.
        var settings = new Dictionary<string, string>
        {
            ["ConnectionStrings:DefaultConnection"] = ConnectionString,
            ["Database:InitializeFromApi"] = "true",
            ["Database:ApplyMigrationsOnStartup"] = "true",
            ["Database:SeedOnStartup"] = "true",
            ["Seed:SampleData"] = "true",
            ["Seed:SuperAdmin:Email"] = AdminEmail,
            ["Seed:SuperAdmin:Password"] = AdminPassword,
            ["Jwt:SigningKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)),
            ["Serilog:MinimumLevel:Default"] = "Warning",
        };
        foreach (var (key, value) in settings)
        {
            builder.UseSetting(key, value);
        }
    }

    public async Task InitializeAsync()
    {
        await DropTestDatabaseAsync();
        _ = Server; // starts the host: migrates and seeds
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await DropTestDatabaseAsync();
        await base.DisposeAsync();
    }

    private static async Task DropTestDatabaseAsync()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(ConnectionString).Options;
        await using var db = new AppDbContext(options);
        // Safety: only ever drop the dedicated test database.
        if (!string.Equals(db.Database.GetDbConnection().Database, DatabaseName, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Refusing to drop a database that is not the integration-test database.");
        }

        await db.Database.EnsureDeletedAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFactory>
{
    public const string Name = "api";
}
