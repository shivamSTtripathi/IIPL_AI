using FluentValidation;
using IIPL.Application.Attendance;
using IIPL.Application.Audit;
using IIPL.Application.Dashboard;
using IIPL.Application.Employees;
using IIPL.Application.Field;
using IIPL.Application.Locations;
using IIPL.Application.Organization;
using IIPL.Application.Scheduling;
using Microsoft.Extensions.DependencyInjection;

namespace IIPL.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly, includeInternalTypes: true);
        services.AddSingleton(TimeProvider.System);

        services.AddScoped<IAttendanceService, AttendanceService>();
        services.AddScoped<IDailyAttendanceProcessor, DailyAttendanceProcessor>();
        services.AddScoped<IOrganizationService, OrganizationService>();
        services.AddScoped<IEmployeeService, EmployeeService>();
        services.AddScoped<IOfficeLocationService, OfficeLocationService>();
        services.AddScoped<IShiftService, ShiftService>();
        services.AddScoped<IFieldService, FieldService>();
        services.AddScoped<IDashboardService, DashboardService>();
        services.AddScoped<IAuditQueryService, AuditQueryService>();
        return services;
    }
}
