using IIPL.Application.Audit;
using IIPL.Application.Authorization;
using IIPL.Infrastructure.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.Web.Controllers;

[HasPermission(Permissions.System.ViewAuditLogs)]
public sealed class AuditController(IAuditQueryService audit) : Controller
{
    public async Task<IActionResult> Index(string? action, string? userName, DateOnly? from, DateOnly? to, int page = 1, CancellationToken ct = default)
    {
        ViewBag.Filter = new AuditFilter(action, userName, from, to, page);
        return View(await audit.ListAsync(new AuditFilter(action, userName, from, to, page, 50), ct));
    }
}
