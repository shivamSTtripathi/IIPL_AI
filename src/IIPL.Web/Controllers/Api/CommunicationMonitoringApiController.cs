using IIPL.Application.Abstractions;
using IIPL.Application.Authorization;
using IIPL.Application.Communication;
using IIPL.Application.ProjectReports;
using IIPL.Domain.Communication;
using IIPL.Infrastructure.Authorization;
using IIPL.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.Web.Controllers.Api;

[ApiController]
[Route("web-api/teams-monitoring")]
[Authorize]
public sealed class CommunicationMonitoringApiController(
    ICommunicationMonitoringService monitoring,
    IChatFileStorage storage,
    IExcelExporter excel) : ControllerBase
{
    [HttpGet("dashboard")]
    public async Task<IActionResult> Dashboard(CancellationToken ct) =>
        this.ToActionResult(await monitoring.GetDashboardAsync(ct));

    [HttpGet("conversations")]
    public async Task<IActionResult> Conversations(
        string? search,
        int? departmentId,
        int? employeeId,
        ConversationType? type,
        DateOnly? from,
        DateOnly? to,
        bool? flaggedOnly,
        int page = 1,
        int pageSize = 25,
        CancellationToken ct = default) =>
        this.ToActionResult(await monitoring.ListConversationsAsync(
            new MonitoringFilter(search, departmentId, employeeId, type, from, to, flaggedOnly, page, pageSize), ct));

    [HttpGet("conversations/{id:int}/inspect")]
    public async Task<IActionResult> Inspect(int id, DateOnly? from, DateOnly? to, string? search, CancellationToken ct) =>
        this.ToActionResult(await monitoring.InspectConversationAsync(id, from, to, search, ct));

    [HttpGet("search")]
    public async Task<IActionResult> Search(
        string? search,
        int? departmentId,
        int? employeeId,
        DateOnly? from,
        DateOnly? to,
        bool? flaggedOnly,
        int page = 1,
        int pageSize = 25,
        CancellationToken ct = default) =>
        this.ToActionResult(await monitoring.SearchMessagesAsync(
            new MonitoringFilter(search, departmentId, employeeId, null, from, to, flaggedOnly, page, pageSize), ct));

    [HttpGet("attachments/{attachmentId:long}"), HasPermission(Permissions.Teams.ViewConversationAttachments)]
    public async Task<IActionResult> DownloadAttachment(long attachmentId, bool preview = false, CancellationToken ct = default)
    {
        var meta = await monitoring.GetAttachmentForMonitoringAsync(attachmentId, ct);
        if (meta.IsFailure)
        {
            return this.ToActionResult(meta);
        }

        var stream = await storage.OpenReadAsync(meta.Value.StorageKey, ct);
        if (stream is null)
        {
            return NotFound();
        }

        Response.Headers["X-Content-Type-Options"] = "nosniff";
        if (preview && meta.Value.CanInlinePreview)
        {
            return File(stream, meta.Value.ContentType);
        }

        return File(stream, meta.Value.ContentType, meta.Value.OriginalFileName);
    }

    [HttpGet("reports")]
    public async Task<IActionResult> Reports(MessageReportStatus? status, int page = 1, int pageSize = 25, CancellationToken ct = default) =>
        this.ToActionResult(await monitoring.ListReportsAsync(status, page, pageSize, ct));

    [HttpPost("reports/{reportId:int}/review")]
    public async Task<IActionResult> ReviewReport(int reportId, [FromBody] ReviewReportRequest request, CancellationToken ct) =>
        this.ToActionResult(await monitoring.ReviewReportAsync(reportId, request, ct));

    [HttpGet("export"), HasPermission(Permissions.Teams.ExportCommunicationRecords)]
    public async Task<IActionResult> Export(
        string? search,
        int? departmentId,
        int? employeeId,
        DateOnly? from,
        DateOnly? to,
        bool? flaggedOnly,
        string format = "xlsx",
        CancellationToken ct = default)
    {
        var table = await monitoring.BuildExportTableAsync(
            new MonitoringFilter(search, departmentId, employeeId, null, from, to, flaggedOnly, 1, 2000), ct);
        if (table.IsFailure)
        {
            return this.ToActionResult(table);
        }

        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmm", System.Globalization.CultureInfo.InvariantCulture);
        if (string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase))
        {
            return File(ReportFormat.ToCsv(table.Value), "text/csv; charset=utf-8", $"iipl-communication-{stamp}.csv");
        }

        return File(excel.Export(table.Value), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"iipl-communication-{stamp}.xlsx");
    }

    [HttpGet("audit-logs"), HasPermission(Permissions.Teams.ViewCommunicationAuditLogs)]
    public async Task<IActionResult> AuditLogs(string? action, string? actorUserName, int? conversationId, DateOnly? from, DateOnly? to, int page = 1, int pageSize = 50, CancellationToken ct = default) =>
        this.ToActionResult(await monitoring.ListAuditLogsAsync(new CommunicationAuditFilter(action, actorUserName, conversationId, from, to, page, pageSize), ct));
}
