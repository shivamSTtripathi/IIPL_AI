using IIPL.Application.ProjectReports;

namespace IIPL.Web.Models;

/// <summary>Phase 2 Step 9 — one report page: its definition, the filters as entered, the filter choices and the result.</summary>
public sealed record ReportPageModel(
    ProjectReportDefinition Definition, ProjectReportFilter Filter, ReportFilterOptions Options, ReportTable? Table, string? Error);
