# IIPL Phase 2 — Step 9: Workload Analytics and Reports (report)

Branch `phase2-projects`, uncommitted on top of your own commit "Phase 2 Added" (0b58de9). Nothing pushed. Attendance code untouched.

## 1. What was implemented
- **Workload analytics** (Projects → Workload analytics), scoped to who you may monitor. Finds: too many projects, several modules, too much pending work (open tasks or estimated hours left), no assignments, critical-module owners, exited/suspended staff still holding work, single-person modules, uneven spread per department. KPI tiles, plain-language insights, load-per-employee chart with limits, workload levels, department spread, tables, department filter.
- Default limits: 3 active projects, 10 open tasks, 80 estimated hours left (overridable later via optional "ProjectWorkload" config; appsettings untouched).
- **Project reports** (Projects → Project reports), 9 reports: project-wise employee, employee-wise project, module-wise progress, task completion, delayed tasks, employee workload, project dependencies, employee contribution, project completion. Filters: project, department, employee, date range.
- **Export**: Excel (e.g. IIPL-delayed-tasks-2026-12-15.xlsx) with title, filters, generated time, bold frozen filterable header, typed dates/numbers, notes. CSV too.
- Hours come only from estimates or self-reported work updates — never attendance; no productivity claims.

## 2. Files created
- Application: Abstractions/IExcelExporter.cs; Workload/WorkloadRules.cs, WorkloadService.cs; ProjectReports/ReportTable.cs, ProjectReportDefinitions.cs, ReportCalculations.cs, ProjectReportService.cs; ProjectMonitoring/EmployeeScope.cs
- Infrastructure: Reports/ClosedXmlExcelExporter.cs
- Web: ProjectReportsController.cs, WorkloadController.cs, Models/ReportPageModel.cs, Views/ProjectReports (Index, Report), Views/Workload/Index, wwwroot/js/pages/workload.js
- tests/IIPL.UnitTests/Projects/WorkloadAndReportTests.cs

## 3. Existing files modified
- Directory.Packages.props, IIPL.Infrastructure.csproj: ClosedXML
- Infrastructure DependencyInjection.cs: workload settings + Excel exporter
- _Layout.cshtml: 2 sidebar items
- Phase 2 files: Application DependencyInjection.cs, ProjectMonitoringService.cs (scope check moved to shared helper, same behaviour), projects.css, WebSmokeTests.cs, PHASE2_TRACKER.md
- Login.cshtml, _AuthLayout.cshtml, site.css, dependency-graph.js show as modified from your own edits; left alone.

## 4. Database
None.

## 5. APIs
- GET /web-api/workload?departmentId=
- GET /web-api/project-reports, /web-api/project-reports/{report}?projectId=&departmentId=&employeeId=&from=&to=
- Downloads: /ProjectReports/Export/{report} (xlsx) or ?format=csv
- Not added to the JWT API (no client needs it yet).

## 6. Build
0 warnings, 0 errors (temp output folder; Visual Studio locks bin).

## 7. Tests (all passing)
- Unit 106 (9 new), Architecture 5 (ClosedXML stays out of Application), Integration 6, Web 114 (12 new: all 9 reports + valid .xlsx exports, CSV/JSON, date validation, workload page, Employee/HR refused, team leader scope)
- Browser-checked on a throwaway DB copy (deleted after); widened date filters and moved one chart legend.

## 8. Notes
- Database unchanged by this step; only 38 audit rows from your own use (10:31–13:04 IST).

## 9. How to verify
- Restart IIPL.Web.
- rajesh.kumar (MD): Projects → Workload analytics; Projects → Project reports → Delayed task report → Export Excel.
- neha.gupta: only her team. Employee account: neither menu item.
