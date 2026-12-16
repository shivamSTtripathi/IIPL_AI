using System.Globalization;
using IIPL.Application.Abstractions;
using IIPL.Application.Authorization;
using IIPL.Application.Leave;
using IIPL.Application.ProjectReports;
using IIPL.Infrastructure.Authorization;
using IIPL.Shared.Results;
using IIPL.Shared.Time;
using IIPL.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.Web.Controllers;

/// <summary>Leave reports with Excel and CSV export (Leave.ViewReports). Reuses the project reports' table, Excel writer and CSV format.</summary>
[HasPermission(Permissions.Leave.ViewReports)]
public sealed class LeaveReportsController(
    ILeaveReportService reports,
    ILeaveLookupService lookups,
    ILeaveConfigurationService configuration,
    IExcelExporter excel,
    TimeProvider clock) : Controller
{
    public IActionResult Index() => View(LeaveReportCatalog.All);

    [HttpGet("LeaveReports/Report/{id}")]
    public async Task<IActionResult> Report(string id, [FromQuery] LeaveReportFilter filter, CancellationToken ct)
    {
        if (LeaveReportCatalog.Find(id) is not { } definition)
        {
            return NotFound();
        }

        var result = await reports.RunAsync(definition.Kind, filter, ct);
        var options = await lookups.GetAsync(ct);
        var types = await configuration.ListTypesAsync(true, ct);
        if (result.IsFailure)
        {
            if (result.Error.Type == ErrorType.Forbidden)
            {
                return Forbid();
            }

            TempData["Error"] = result.Error.Message;
        }

        return View(new LeaveReportPageModel(definition, filter, result.IsSuccess ? result.Value : null,
            options.IsSuccess ? options.Value.Departments : [], types.IsSuccess ? types.Value : [], IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime)));
    }

    [HttpGet("LeaveReports/Export/{id}")]
    public async Task<IActionResult> Export(string id, [FromQuery] LeaveReportFilter filter, string? format, CancellationToken ct)
    {
        if (LeaveReportCatalog.Find(id) is not { } definition)
        {
            return NotFound();
        }

        var result = await reports.RunAsync(definition.Kind, filter, ct);
        if (result.IsFailure)
        {
            return result.Error.Type == ErrorType.Forbidden ? Forbid() : BadRequest(result.Error.Message);
        }

        var stamp = IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var name = $"IIPL-{definition.Slug}-{stamp}";
        return string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase)
            ? File(ReportFormat.ToCsv(result.Value), "text/csv; charset=utf-8", name + ".csv")
            : File(excel.Export(result.Value), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name + ".xlsx");
    }
}
