using IIPL.Application.Leave;

namespace IIPL.Web.Models;

public sealed record LeaveDashboardModel(
    LeaveBalanceSummaryDto Balance,
    IReadOnlyList<LeaveApplicationListItem> Recent,
    IReadOnlyList<LeaveApplicationListItem> UpcomingLeave,
    IReadOnlyList<HolidayDto> UpcomingHolidays,
    IReadOnlyList<BirthdayGreetingDto> BirthdaysToday,
    DateOnly Today);

public sealed record LeaveApplyModel(
    LeaveApplicantDto Applicant,
    IReadOnlyList<LeaveTypeDto> LeaveTypes,
    LeaveAttachmentRulesDto AttachmentRules,
    DateOnly? PreselectedDate,
    DateOnly Today);

public sealed record LeaveApprovalsModel(
    IIPL.Shared.Paging.PagedResult<LeaveApplicationListItem> Applications,
    LeaveApprovalSummaryDto? Summary,
    bool ShowAll,
    LeaveApplicationFilter Filter,
    IReadOnlyList<IIPL.Application.Organization.LookupItem> Departments,
    IReadOnlyList<LeaveTypeDto> LeaveTypes,
    DateOnly Today);

public sealed record LeaveRecordModel(
    IReadOnlyList<LeaveEmployeeOption> Employees,
    IReadOnlyList<LeaveTypeDto> LeaveTypes,
    LeaveAttachmentRulesDto AttachmentRules,
    int? EmployeeId,
    DateOnly Today);

public sealed record HolidaysModel(
    int Year,
    IReadOnlyList<HolidayDto> Holidays,
    YearWorkingDaysDto? WorkingDays,
    IReadOnlyList<IIPL.Application.Organization.LookupItem> Branches,
    IReadOnlyList<IIPL.Application.Organization.LookupItem> Departments);

public sealed record LeaveSettingsModel(
    IReadOnlyList<LeaveTypeDto> Types,
    IReadOnlyList<LeavePolicyDto> Policies,
    LeaveSettingsDto Settings,
    int Year);

public sealed record LeaveBalancesModel(
    IReadOnlyList<LeaveEmployeeOption> Employees,
    int? EmployeeId,
    int Year,
    int? LeaveTypeId,
    LeaveBalanceSummaryDto? Summary,
    IReadOnlyList<BalanceTransactionDto> Ledger,
    IReadOnlyList<LeavePolicyDto> Policies,
    DateOnly Today);

public sealed record BirthdaysModel(IReadOnlyList<BirthdayDto> Upcoming, IReadOnlyList<BirthdayGreetingDto> Today, DateOnly Date);

public sealed record LeaveReportPageModel(
    LeaveReportDefinition Definition,
    LeaveReportFilter Filter,
    IIPL.Application.ProjectReports.ReportTable? Table,
    IReadOnlyList<IIPL.Application.Organization.LookupItem> Departments,
    IReadOnlyList<LeaveTypeDto> LeaveTypes,
    DateOnly Today);
