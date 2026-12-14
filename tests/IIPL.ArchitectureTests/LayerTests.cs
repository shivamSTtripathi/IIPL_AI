using System.Reflection;
using NetArchTest.Rules;

namespace IIPL.ArchitectureTests;

/// <summary>Clean Architecture dependency rules: inner layers never depend on outer layers.</summary>
public sealed class LayerTests
{
    private static readonly Assembly Domain = typeof(IIPL.Domain.Common.DomainException).Assembly;
    private static readonly Assembly Application = typeof(IIPL.Application.DependencyInjection).Assembly;
    private static readonly Assembly Infrastructure = typeof(IIPL.Infrastructure.DependencyInjection).Assembly;

    [Fact]
    public void Domain_has_no_outward_dependencies()
    {
        var result = Types.InAssembly(Domain).ShouldNot()
            .HaveDependencyOnAny("IIPL.Application", "IIPL.Infrastructure", "IIPL.Web", "IIPL.API", "Microsoft.EntityFrameworkCore", "Microsoft.AspNetCore")
            .GetResult();
        Assert.True(result.IsSuccessful, Describe(result));
    }

    [Fact]
    public void Application_does_not_depend_on_infrastructure_or_hosts()
    {
        var result = Types.InAssembly(Application).ShouldNot()
            .HaveDependencyOnAny("IIPL.Infrastructure", "IIPL.Web", "IIPL.API", "Microsoft.AspNetCore", "Microsoft.Data.SqlClient")
            .GetResult();
        Assert.True(result.IsSuccessful, Describe(result));
    }

    [Fact]
    public void Infrastructure_does_not_depend_on_hosts()
    {
        var result = Types.InAssembly(Infrastructure).ShouldNot().HaveDependencyOnAny("IIPL.Web", "IIPL.API").GetResult();
        Assert.True(result.IsSuccessful, Describe(result));
    }

    [Fact]
    public void Domain_entities_do_not_expose_public_setters()
    {
        var offenders = Domain.GetTypes()
            .Where(t => t.IsClass && t.Namespace?.StartsWith("IIPL.Domain", StringComparison.Ordinal) == true)
            .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(p => p.SetMethod?.IsPublic == true && !IsInitOnly(p) && !InfrastructureManaged.Contains(p.Name))
                .Select(p => t.Name + "." + p.Name))
            .ToList();
        Assert.True(offenders.Count == 0, "Public setters: " + string.Join(", ", offenders));
    }

    [Fact]
    public void Services_in_application_are_sealed()
    {
        var result = Types.InAssembly(Application).That().HaveNameEndingWith("Service").And().AreClasses().Should().BeSealed().GetResult();
        Assert.True(result.IsSuccessful, Describe(result));
    }

    // Audit, soft-delete and concurrency columns are set only by the EF Core interceptor / database.
    private static readonly HashSet<string> InfrastructureManaged = new(StringComparer.Ordinal)
    {
        "CreatedAtUtc", "CreatedBy", "UpdatedAtUtc", "UpdatedBy", "IsDeleted", "DeletedAtUtc", "DeletedBy", "RowVersion",
    };

    private static bool IsInitOnly(PropertyInfo p) =>
        p.SetMethod!.ReturnParameter.GetRequiredCustomModifiers().Any(m => m.FullName == "System.Runtime.CompilerServices.IsExternalInit");

    private static string Describe(TestResult result) =>
        result.IsSuccessful ? string.Empty : "Violations: " + string.Join(", ", result.FailingTypeNames ?? []);
}
