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
