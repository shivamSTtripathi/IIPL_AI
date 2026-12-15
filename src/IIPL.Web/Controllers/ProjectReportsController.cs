using System.Globalization;
using IIPL.Application.Abstractions;
using IIPL.Application.ProjectReports;
using IIPL.Shared.Results;
using IIPL.Shared.Time;
using IIPL.Web.Infrastructure;
using IIPL.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.Web.Controllers;

/// <summary>
/// Phase 2 Step 9 — project reports: list, view with filters, export to Excel (.xlsx) or CSV. Which reports a user may run is decided by
/// <see cref="IProjectReportService"/> (Projects.ViewReports for project reports, employee-work rights for employee reports).
/// </summary>
[Authorize]
public sealed class ProjectReportsController(IProjectReportService reports, IExcelExporter excel, TimeProvider clock) : Controller
{
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var result = await reports.ListAsync(ct);
        return result.IsSuccess ? View(result.Value) : Forbid();
    }

    [HttpGet("ProjectReports/Report/{id}")]
    public async Task<IActionResult> Report(string id, [FromQuery] ProjectReportFilter filter, CancellationToken ct)
    {
        if (ProjectReportCatalog.Find(id) is not { } definition)
        {
            return NotFound();
        }

        var options = await reports.FilterOptionsAsync(definition.Kind, ct);
        if (options.IsFailure)
        {
            return Forbid();
        }

        var table = await reports.RunAsync(definition.Kind, filter, ct);
        if (table.IsFailure && table.Error.Type is ErrorType.Forbidden)
        {
            return Forbid();
        }

        if (table.IsFailure && table.Error.Type is ErrorType.NotFound)
        {
            return NotFound();
        }

        return View(new ReportPageModel(definition, filter, options.Value, table.IsSuccess ? table.Value : null,
            table.IsFailure ? table.Error.Message : null));
    }

    [HttpGet("ProjectReports/Export/{id}")]
    public async Task<IActionResult> Export(string id, [FromQuery] ProjectReportFilter filter, string? format, CancellationToken ct)
    {
        if (ProjectReportCatalog.Find(id) is not { } definition)
        {
            return NotFound();
        }

        var result = await reports.RunAsync(definition.Kind, filter, ct);
        if (result.IsFailure)
        {
            return result.Error.Type switch
            {
                ErrorType.NotFound => NotFound(),
                ErrorType.Validation => BadRequest(result.Error.Message),
                _ => Forbid(),
            };
        }

        var stamp = IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var name = $"IIPL-{definition.Slug}-{stamp}";
        return string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase)
            ? File(ReportFormat.ToCsv(result.Value), "text/csv; charset=utf-8", name + ".csv")
            : File(excel.Export(result.Value), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name + ".xlsx");
    }
}

/// <summary>Report data as JSON for scripts and integrations: the list of reports the caller may run, and one report's table.</summary>
[ApiController]
[Authorize]
[Route("web-api/project-reports")]
public sealed class ProjectReportsApiController(IProjectReportService reports) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct) => this.ToActionResult(await reports.ListAsync(ct));

    [HttpGet("{id}")]
    public async Task<IActionResult> Run(string id, [FromQuery] ProjectReportFilter filter, CancellationToken ct) =>
        ProjectReportCatalog.Find(id) is { } definition ? this.ToActionResult(await reports.RunAsync(definition.Kind, filter, ct)) : NotFound();
}
