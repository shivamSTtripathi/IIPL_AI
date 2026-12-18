using IIPL.Application;
using IIPL.Application.Abstractions;
using IIPL.Application.Assistant;
using IIPL.Application.Authorization;
using IIPL.Application.Communication;
using IIPL.Application.Employees;
using IIPL.Infrastructure.Assistant;
using IIPL.Infrastructure.Authorization;
using IIPL.Infrastructure.Communication;
using IIPL.Infrastructure.Identity;
using IIPL.Infrastructure.Jobs;
using IIPL.Infrastructure.Persistence;
using IIPL.Infrastructure.Persistence.Interceptors;
using IIPL.Infrastructure.Seeding;
using IIPL.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IIPL.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "DefaultConnection";

    /// <summary>Registers persistence, identity, authorization and background services shared by the Web and API hosts.</summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration, bool runBackgroundJobs)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"Connection string '{ConnectionStringName}' is not configured.");

        services.AddApplication();
        services.Configure<EmployeeOptions>(configuration.GetSection(EmployeeOptions.SectionName));
        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.SectionName));
        services.Configure<SeedOptions>(configuration.GetSection(SeedOptions.SectionName));
        services.Configure<AttendanceJobOptions>(configuration.GetSection(AttendanceJobOptions.SectionName));
        services.Configure<BirthdayJobOptions>(configuration.GetSection(BirthdayJobOptions.SectionName));
        services.Configure<IIPL.Application.Workload.WorkloadOptions>(configuration.GetSection(IIPL.Application.Workload.WorkloadOptions.SectionName));
        services.Configure<TeamsOptions>(configuration.GetSection(TeamsOptions.SectionName));
        services.Configure<IIPL.Application.Leave.LeaveOptions>(configuration.GetSection(IIPL.Application.Leave.LeaveOptions.SectionName));
        services.Configure<IntelliAssistOptions>(configuration.GetSection(IntelliAssistOptions.SectionName));

        services.AddHttpClient(OpenAiCompatibleAiClient.HttpClientName);
        services.AddHttpContextAccessor();
        services.AddMemoryCache();
        services.AddScoped<ICurrentUser, CurrentUser>();
        services.AddScoped<AuditableEntityInterceptor>();
        services.AddDbContext<AppDbContext>((sp, options) =>
        {
            options.UseSqlServer(connectionString, sql => sql.CommandTimeout(30));
            options.AddInterceptors(sp.GetRequiredService<AuditableEntityInterceptor>());
        });
        services.AddScoped<IApplicationDbContext>(sp => sp.GetRequiredService<AppDbContext>());

        services.AddIdentityCore<ApplicationUser>(o =>
            {
                o.Password.RequiredLength = 8;
                o.Password.RequireDigit = true;
                o.Password.RequireLowercase = true;
                o.Password.RequireUppercase = true;
                o.Password.RequireNonAlphanumeric = true;
                o.Lockout.MaxFailedAccessAttempts = 5;
                o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                o.Lockout.AllowedForNewUsers = true;
                o.User.RequireUniqueEmail = true;
            })
            .AddRoles<ApplicationRole>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddSignInManager()
            .AddDefaultTokenProviders()
            .AddClaimsPrincipalFactory<AppClaimsPrincipalFactory>();

        services.AddSingleton<PermissionCacheVersion>();
        services.AddScoped<IPermissionService, PermissionService>();
        services.AddScoped<IDataScopeService, DataScopeService>();
        services.AddScoped<IAuditService, AuditService>();
        services.AddScoped<IIdentityService, IdentityService>();
        services.AddScoped<IRoleAdminService, RoleAdminService>();
        services.AddScoped<IAuthTokenService, JwtTokenService>();
        services.TryAddScoped<IRealtimePublisher, NullRealtimePublisher>();
        services.TryAddScoped<IChatRealtimePublisher, NullChatRealtimePublisher>();
        services.AddScoped<IChatFileStorage, LocalChatFileStorage>();
        services.TryAddScoped<IMalwareScanner, NoOpMalwareScanner>();
        services.AddScoped<IIPL.Application.Leave.ILeaveDirectory, IIPL.Infrastructure.Leave.LeaveDirectory>();
        services.AddScoped<IIPL.Application.Leave.ILeaveFileStorage, IIPL.Infrastructure.Leave.LocalLeaveFileStorage>();
        services.AddScoped<DbSeeder>();
        services.AddSingleton<IIPL.Application.Abstractions.IExcelExporter, IIPL.Infrastructure.Reports.ClosedXmlExcelExporter>();
        services.AddSingleton<IAiCompletionClient, OpenAiCompatibleAiClient>();
        services.AddScoped<SqlAssistantConversationStore>();
        services.AddScoped<IAssistantConversationStore>(sp => sp.GetRequiredService<SqlAssistantConversationStore>());

        services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        services.AddScoped<IAuthorizationHandler, PermissionAuthorizationHandler>();

        services.AddHealthChecks().AddDbContextCheck<AppDbContext>("database");

        if (runBackgroundJobs)
        {
            services.AddHostedService<DailyAttendanceCloseJob>();
            services.AddHostedService<BirthdayGreetingJob>();
            services.AddHostedService<AssistantRetentionJob>();
        }

        return services;
    }

    /// <summary>Applies migrations (when enabled by configuration) and seeds reference data.</summary>
    public static async Task InitializeDatabaseAsync(this IServiceProvider services, IConfiguration configuration, IHostEnvironment environment)
    {
        await using var scope = services.CreateAsyncScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("DatabaseInitializer");
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        if (configuration.GetValue<bool>("Database:ApplyMigrationsOnStartup"))
        {
            logger.LogInformation("Applying database migrations");
            await db.Database.MigrateAsync();
        }

        if (configuration.GetValue("Database:SeedOnStartup", true))
        {
            // Sample data is never created in Production, whatever the configuration says.
            await scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync(allowSampleData: !environment.IsProduction());
        }
    }
}
