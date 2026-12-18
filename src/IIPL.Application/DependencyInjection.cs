using FluentValidation;
using IIPL.Application.Attendance;
using IIPL.Application.Audit;
using IIPL.Application.Communication;
using IIPL.Application.Dashboard;
using IIPL.Application.Employees;
using IIPL.Application.Field;
using IIPL.Application.Locations;
using IIPL.Application.Organization;
using IIPL.Application.Projects;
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

        // Phase 2: project, task, workload and dependency management.
        services.AddScoped<ProjectActivityWriter>();
        services.AddScoped<IProjectAccessService, ProjectAccessService>();
        services.AddScoped<IProjectService, ProjectService>();
        services.AddScoped<IProjectModuleService, ProjectModuleService>();
        services.AddScoped<IProjectTaskService, ProjectTaskService>();
        services.AddScoped<IWorkUpdateService, WorkUpdateService>();
        services.AddScoped<IIPL.Application.ProjectMonitoring.IProjectMonitoringService, IIPL.Application.ProjectMonitoring.ProjectMonitoringService>();
        services.AddScoped<IIPL.Application.Dependencies.IDependencyService, IIPL.Application.Dependencies.DependencyService>();
        services.AddScoped<IIPL.Application.Dependencies.IDependencyAnalysisService, IIPL.Application.Dependencies.DependencyAnalysisService>();
        services.AddScoped<IIPL.Application.ProjectGraph.IDependencyGraphService, IIPL.Application.ProjectGraph.DependencyGraphService>();
        services.AddScoped<IIPL.Application.Workload.IWorkloadService, IIPL.Application.Workload.WorkloadService>();
        services.AddScoped<IIPL.Application.ProjectReports.IProjectReportService, IIPL.Application.ProjectReports.ProjectReportService>();

        // Phase 3: IIPL Teams internal communication & monitoring.
        services.AddScoped<ITeamsMessagingService, TeamsMessagingService>();
        services.AddScoped<ICommunicationMonitoringService, CommunicationMonitoringService>();
        services.AddScoped<IPresenceService, PresenceService>();

        // Leave, holiday & birthday management, and in-app notifications.
        services.AddScoped<IIPL.Application.Leave.LeaveAccess>();
        services.AddScoped<IIPL.Application.Leave.LeaveLedger>();
        services.AddScoped<IIPL.Application.Notifications.INotificationService, IIPL.Application.Notifications.NotificationService>();
        services.AddScoped<IIPL.Application.Leave.ILeaveConfigurationService, IIPL.Application.Leave.LeaveConfigurationService>();
        services.AddScoped<IIPL.Application.Leave.IHolidayService, IIPL.Application.Leave.HolidayService>();
        services.AddScoped<IIPL.Application.Leave.IWorkingDaysService, IIPL.Application.Leave.WorkingDaysService>();
        services.AddScoped<IIPL.Application.Leave.ILeaveBalanceService, IIPL.Application.Leave.LeaveBalanceService>();
        services.AddScoped<IIPL.Application.Leave.ILeaveApplicationService, IIPL.Application.Leave.LeaveApplicationService>();
        services.AddScoped<IIPL.Application.Leave.ILeaveApprovalService, IIPL.Application.Leave.LeaveApprovalService>();
        services.AddScoped<IIPL.Application.Leave.IBirthdayService, IIPL.Application.Leave.BirthdayService>();
        services.AddScoped<IIPL.Application.Leave.LeaveAttachmentStore>();
        services.AddScoped<IIPL.Application.Leave.ILeaveAttachmentService, IIPL.Application.Leave.LeaveAttachmentService>();
        services.AddScoped<IIPL.Application.Leave.ILeaveCalendarService, IIPL.Application.Leave.LeaveCalendarService>();
        services.AddScoped<IIPL.Application.Leave.ILeaveLookupService, IIPL.Application.Leave.LeaveLookupService>();
        services.AddScoped<IIPL.Application.Leave.ILeaveReportService, IIPL.Application.Leave.LeaveReportService>();

        // IIPL IntelliAssist AI workplace assistant.
        services.AddScoped<IIPL.Application.Assistant.IAssistantToolExecutor, IIPL.Application.Assistant.AssistantToolExecutor>();
        services.AddScoped<IIPL.Application.Assistant.IChatbotService, IIPL.Application.Assistant.ChatbotService>();
        return services;
    }
}
