using IIPL.Application.Authorization;
using IIPL.Application.Employees;
using IIPL.Application.Organization;
using IIPL.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.Web.Controllers;

[Authorize]
public sealed class CommunicationMonitoringController(
    UserContext userCtx,
    IOrganizationService org,
    IEmployeeService employees) : Controller
{
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var canAll = await userCtx.CanAsync(Permissions.Teams.ViewAllConversations);
        var canDept = await userCtx.CanAsync(Permissions.Teams.ViewDepartmentConversations);
        var canAudit = await userCtx.CanAsync(Permissions.Teams.ViewCommunicationAuditLogs);

        if (!canAll && !canDept && !canAudit)
        {
            return Forbid();
        }

        ViewBag.CanViewConversations = canAll || canDept;
        ViewBag.CanViewAll = canAll;
        ViewBag.CanInspectAttachments = await userCtx.CanAsync(Permissions.Teams.ViewConversationAttachments);
        ViewBag.CanExport = await userCtx.CanAsync(Permissions.Teams.ExportCommunicationRecords);
        ViewBag.CanViewAuditLogs = canAudit;
        ViewBag.Departments = await org.ListDepartmentsAsync(ct);
        var empRes = await employees.ListAsync(new EmployeeFilter(null, null, null, null, 1, 500), ct);
        ViewBag.Employees = empRes.IsSuccess ? empRes.Value.Items : Array.Empty<EmployeeListItem>();
        return View();
    }
}
