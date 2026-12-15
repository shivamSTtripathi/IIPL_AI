# PHASE2_TRACKER — Project, Task, Workload & Dependency Intelligence

Additions to the completed IIPL Attendance Monitoring System. Attendance features are not changed.
Working rule for Phase 2: one step at a time; each step waits for the owner's explicit approval.

Legend: ✅ Done · 🔵 In progress · ⬜ Pending

_Last updated: 14-12-2026_

## Decisions (approved 14-12-2026)

| # | Decision | Choice |
|---|---|---|
| P1 | New project permissions | Auto-granted once: Managing Director and Administrator get all 13; Department Manager and Team Leader get View, ViewDependencies, ViewReports, ViewEmployeeWorkReports, UpdateOwnTasks; Employee gets View, UpdateOwnTasks. HR Manager / Reporting Viewer: none. |
| P2 | Report export | Excel via ClosedXML (MIT), added in Step 9 |
| P3 | Tests | Integration and web smoke tests may run (they create and drop their own test databases) |
| P4 | Sample data | 2–3 development-only sample projects (never in Production) |
| P5 | Exited employees | Flagged "needs reassignment"; assignments are not released automatically |
| P6 | Dependency blocking | A task cannot start until its prerequisites are done; the project manager can override (Step 7) |
| P7 | Migrations | One additive migration `AddProjectWorkManagement` (schema `proj`) |
| P8 | Git | Branch `phase2-projects` from `14122026`; local only, no push |

## Steps

| Step | Title | Status |
|---|---|---|
| 1 | Existing project analysis (read-only) | ✅ Approved 14-12-2026 |
| 2 | Database design and integration plan | ✅ Approved 14-12-2026 |
| 3 | Project master management | ✅ Approved 14-12-2026 (not committed, by request) |
| 4 | Project module management | ✅ Approved 14-12-2026 (not committed, by request) |
| 5 | Employee task management | ✅ Approved 15-12-2026 (not committed, by request) |
| 6 | Employee and project monitoring + dashboard | ✅ Approved 15-12-2026 (not committed, by request) |
| 7 | Dependency management | ✅ Approved 15-12-2026 (not committed, by request) |
| 8 | Interactive dependency graph | ✅ Approved 15-12-2026 (not committed, by request) |
| 9 | Workload analytics and reports | ✅ Approved 15-12-2026 (not committed, by request) |
| 10 | Final integration and testing | ✅ Done 15-12-2026 — final report sent (not committed, by request) |

## Step 3 — Project master management (14-12-2026)

- **Database:** migration `20261214172741_AddProjectWorkManagement` creates schema `proj` with 10 tables (Projects, ProjectMembers, ProjectModules,
  ModuleMembers, ProjectTasks, TaskAssignments, ModuleDependencies, TaskDependencies, EmployeeWorkUpdates, ProjectActivities). It only creates
  `proj` objects; every foreign key is NO ACTION. Backup taken before applying: `local/db-backups/IIPLAttendanceMonitoring_20261214_before-phase2-step3.bak`.
- **Permissions:** 13 `Projects.*` permissions; one-time grant to existing roles (newly inserted permissions only, in one transaction).
- **Features:** project list/search/filter, create, edit, status changes, activate/deactivate, archive/restore, project manager,
  member assignment with role/responsibility, release with history, project-scoped access, activity timeline, sample projects.
- **Not yet built (later steps):** module, task, work-update and dependency screens and services. Their tables exist and stay empty.

## Step 4 — Project module management (14-12-2026)

- **Database:** no migration (the Step 3 tables are used). Backup before seeding: `local/db-backups/IIPLAttendanceMonitoring_20261214_before-phase2-step4.bak`.
- **Features:** modules per project (create, edit, status, priority, start/due dates, responsibilities, critical flag, display order,
  completion date); module team with responsibility and module lead; release with history; a module member must be a current project
  member; one employee can be in several modules. Module progress is weighted by estimated task hours and shows "No tasks yet" until
  Step 5 adds tasks. Completing a module is refused while it has open tasks.
- **Access:** `Projects.ManageModules` (MD, Administrator) or the project's own manager can manage modules; everyone who can see the
  project can see its modules.
- **Sample data (Development only):** 11 modules and 20 module assignments for DMS, HMS and CRM.
- **Not yet built:** module dependencies (Step 7) and tasks (Step 5).

## Step 5 — Employee task management (14-12-2026)

- **Database:** no migration. Backup before seeding: `local/db-backups/IIPLAttendanceMonitoring_20261214_before-phase2-step5.bak`.
- **Tasks:** key `PROJECTCODE-N`, module, title, description, priority, start/due dates, estimated hours, actual hours (sum of
  self-reported work updates), progress %, remarks, created by, start and completion times, overdue flag.
- **Workflow:** Backlog ⇄ To do → In progress → Under review → Completed; Blocked needs a reason; Cancelled; only managers cancel,
  move to backlog/to do, or reopen. Assignees (Projects.UpdateOwnTasks) start, update progress, report blockers, submit for review,
  complete and comment. Progress never completes a task by itself.
- **Assignment:** several assignees, one primary, history kept; assignees must be current project members and are added to the
  module automatically (logged).
- **Dependency check:** starting a task with unfinished *approved* prerequisites is refused (manager can override, logged). No
  dependencies can be created until Step 7, so today the check never triggers.
- **Daily work updates:** "My work" page; today or up to 14 days back; at most 24 h per employee per day; optional task progress;
  blockers logged. Kept fully separate from attendance.
- **Progress:** module and project progress now come from real tasks (weighted by estimated hours).
- **API host:** `GET /api/v1/projects`, `GET /api/v1/my-tasks`, `POST /api/v1/my-tasks/{id}/progress`, `POST /api/v1/work-updates`.
- **Sample data (Development only):** 17 tasks, 19 assignments, 8 work updates (some overdue, blocked, completed, cancelled).

## Step 6 — Employee and project monitoring + dashboard (15-12-2026)

- **Database:** no migration, no data changes (read-only feature), so no backup was needed.
- **Employee work monitoring** (`/EmployeeWork`, Projects.ViewEmployeeWorkReports): list of employees in scope with projects, modules,
  open/overdue/blocked tasks, remaining estimated hours and hours logged in 7 days; detail page with employee info (code, department,
  designation, reporting manager), current and previous projects (role, responsibility, dates), modules (responsibility, lead, progress),
  current and completed tasks, daily work updates and workload. Exited/Suspended employees that still hold assignments are flagged
  "Needs reassignment" (never released automatically).
- **Scope:** Projects.ViewAllEmployeeTasks sees every employee; otherwise the existing attendance data scope applies (team leader: own
  team, department manager: own department). Exited employees are listed only while they still hold a project.
- **Project monitoring** (`/ProjectMonitoring`, Projects.ViewReports, or the project's own manager for the detail page): projects with
  team, modules, task totals, progress and end date; detail page with per-employee progress, module progress, module assignment table
  (employee | module | responsibility | status), overdue, blocked and due-in-14-days tasks.
- **Management dashboard:** separate "Project monitoring" panel (`_ProjectStatsPanel` + `project-stats.js`) appended below the
  attendance content, shown only with Projects.ViewReports. Attendance KPIs, charts and `management.js` are unchanged.
- **Definitions:** Pending = Backlog + To do; In progress includes Under review; Overdue = open task past its due date; remaining hours
  = estimate × (100 − progress)% for open tasks with an estimate; hours logged are self-reported work updates, never attendance.
- **Endpoints:** `web-api/project-dashboard/summary|projects|employees|tasks`; API host `GET /api/v1/projects/{id}/monitoring`.
- **Not yet built:** critical dependencies and bottlenecks (Step 7) — the panel says so instead of showing invented data.

## Step 7 — Dependency management (15-12-2026)

- **Database:** no migration. Backup before seeding: `local/db-backups/IIPLAttendanceMonitoring_20261215_before-phase2-step7.bak`.
- **Rules:** finish-to-start ("A waits for B"). Never created automatically. Managers (Projects.ManageDependencies or the project's
  manager) add them as Approved; an assignee (Projects.UpdateOwnTasks) may only propose one for their own open task, which waits for
  approval. Same project only, no self-dependency, no duplicates, nothing can be added to a completed/cancelled item.
- **Cycle check:** `DependencyGraph.WouldCreateCycle` (iterative DFS) over Approved + Proposed edges of the project, on a combined
  module/task graph, so cross-level deadlocks are refused too (a task of module A waiting for a task of module B while A waits for B).
- **Concurrency:** every change bumps `Project.GraphRevision` in the same save; a second concurrent edit of the same project's graph
  fails on the project RowVersion and returns `Data.Concurrency` ("reload and try again").
- **Start blocking:** a task cannot start (status or progress) while Approved prerequisite tasks, or prerequisite modules of its module,
  are unfinished (`Task.DependenciesIncomplete`, listing what is open). A module cannot start or complete from not-started while its
  prerequisite modules are unfinished (`Module.DependenciesIncomplete`). Managers may tick "Override dependencies"; the override is
  written to the project activity log and the audit log.
- **History:** add / propose / approve / reject / remove are in ProjectActivities and the audit log; removal is a soft delete.
- **Analysis** (Approved only): bottlenecks (blocked or overdue open items that others wait for) with their delayed chain; critical
  employees (score = open items waiting for their own open work + 3 per open module where they are the only member + 2 per open critical
  module); modules depending on one person; employees whose work others wait for; employees in several modules; employees with several
  tasks others depend on; staff of critical modules; "what if X's tasks slip N days" — held-up items, earliest start and due dates at risk.
- **Pages:** `Dependencies` (project picker, sidebar, Projects.ViewDependencies), `Projects/{id}/Dependencies` (lists, forms, analysis,
  delay impact); dependency panels on module and task pages; Step 6 placeholders now show real data (project/employee monitoring and
  the dashboard panel's critical dependencies, bottlenecks and critical employees).
- **Endpoints:** `web-api/dependencies[/projects/{id}[/analysis|/impact|/modules/{m}]|/tasks/{t}]`, POST add/approve/reject, DELETE remove;
  `web-api/project-dashboard/dependencies`; API host `GET api/v1/tasks/{id}/dependencies`, `POST api/v1/projects/{id}/task-dependencies`.
- **Sample data (Development only):** HMS Authentication → Patient Management → Appointment Management → Billing Management; DMS
  Database → Document Upload → Document Viewer; 4 approved DMS task dependencies (one behind the blocked, overdue "File type and size
  validation", giving a delayed chain) and 1 proposal awaiting approval.
- **Note:** starting the app to seed also ran the existing attendance day-close job for 14-12-2026 (18 Absent records, 3 field
  assignments marked missed). That is existing attendance behaviour, not Phase 2 code; the backup above predates it.

## Step 8 — Interactive dependency graph (15-12-2026)

- **Page:** `/DependencyGraph` (sidebar "Dependency graph", needs Projects.ViewDependencies), also linked from a project's page, its
  Dependencies page and the dependency overview. ECharts 5.6 graph, no inline scripts.
- **Data:** `GET /web-api/dependency-graph?projectId=&moduleId=&employeeId=&status=` (status: open, blocked, overdue, critical, completed).
  `DependencyGraphService` scopes projects through `ProjectAccessService` (ViewDependencies sees every visible project; otherwise only
  projects the caller manages); `DependencyGraphBuilder` (pure, unit-tested) builds nodes (project, module, task, employee), edges
  (contains, assigned, moduleDependency, taskDependency — prerequisite → dependent), longest-path layers and insights (critical
  employees, modules depending on one person, bottlenecks, delayed chains). Approved dependencies only; proposals are not drawn.
- **Filters** run on the server and keep each match's direct prerequisites and dependents for context. Above 400 nodes the plain open
  tasks are dropped first and the page asks to narrow the filter.
- **Views:** hierarchy (one band per project; columns = layers; tasks under their modules; employees underneath) and force layout;
  zoom/pan; click → side panel with links (employee work monitoring, module and task details, project monitoring); double-click or the
  panel button collapses a project or module; "Hide tasks"; legend toggles node types. Blocked/overdue = red border; blocking
  dependency = red; delayed chain = red dashed; critical employee = amber halo; employee on several modules/projects = blue ring;
  exited/suspended employee with open work = dashed red ("needs reassignment"). Follows the light/dark theme.
- **No migration, no data changes, attendance code untouched.**
- Checked in the browser against a throwaway copy of the dev DB (dropped afterwards). Tests: unit 97, architecture 5, integration 6, web 102.

## Step 9 — Workload analytics and reports (15-12-2026)

- **Workload analytics** (`/Workload`, sidebar "Workload analytics", needs Projects.ViewEmployeeWorkReports; employees limited to the
  existing data scope, or everyone with ViewAllEmployeeTasks). `WorkloadService` + pure `WorkloadRules`. Limits in `WorkloadOptions`
  (MaxActiveProjects 3, MaxOpenTasks 10, MaxPendingHours 80, UnevenCoefficientOfVariation 0.5), overridable through an optional
  `ProjectWorkload` configuration section — appsettings unchanged. Finds: too many projects, several modules, excessive pending work
  (tasks or estimated hours), no assignments, critical-module holders, exited/suspended employees with work, modules depending on one
  person, and uneven departments (coefficient of variation of open tasks). Charts (ECharts) and plain-language insights.
  Data: `GET /web-api/workload?departmentId=`.
- **Project reports** (`/ProjectReports`, sidebar "Project reports"): the 9 reports — project-wise employee, employee-wise project,
  module-wise progress, task completion, delayed task, employee workload, project dependency, employee contribution, project completion.
  Project reports need Projects.ViewReports (visible projects); employee reports need employee-work rights (data scope). Filters: project,
  department, employee, date range (each report shows which apply and what they mean). Up to 5000 rows.
  Data: `GET /web-api/project-reports`, `GET /web-api/project-reports/{report}`.
- **Export:** `/ProjectReports/Export/{report}` → `IIPL-{report}-{yyyy-MM-dd}.xlsx` (title, filters, generation time, bold frozen header
  with AutoFilter, typed date/number cells, notes) or `?format=csv` (UTF-8 BOM, formula-injection safe). `IExcelExporter` in Application,
  `ClosedXmlExcelExporter` in Infrastructure. ClosedXML 0.105.1 (MIT) added to Directory.Packages.props and IIPL.Infrastructure.csproj only.
- **Hours** are task estimates and self-reported work updates; attendance is never used and no report measures productivity.
- **No migration, no data changes, attendance code untouched.**
- Checked in the browser against a throwaway copy of the dev DB (dropped afterwards). Tests: unit 106, architecture 5, integration 6, web 114.

## Step 10 — Final integration and testing (15-12-2026)

- Clean build (warnings as errors): 0 warnings, 0 errors. Tests: unit 114, architecture 5, integration 6 — all pass; web 114 of 115 pass.
  The one failure is `TeamsTests.Employees_can_chat_and_upload_while_outsiders_and_monitoring_are_blocked` (Teams/communication work
  added outside Phase 2; `presenceStatus` enum JSON cannot be read by the test). Not changed here.
- Regression: diff against `14122026` shows no change to attendance, field, sign-in, employee, organization or shift code. Original files
  touched are only registration points (permissions, roles, DbContext, DI, layout sidebar, packages, dev seeding, tests).
- Browser regression on a throwaway database copy (dropped afterwards), as Managing Director and as Employee: attendance, history,
  live dashboard, field, employees, organization, audit and every Phase 2 page and export; the Employee is refused all management pages.
- Real database (read-only): `proj` tables present, 13 Projects permissions with 51 role grants, attendance rows unchanged.
- Deployment script: `local/deploy/phase2-AddProjectWorkManagement-idempotent.sql` (git-ignored) creates schema `proj`, its 10 tables,
  indexes and foreign keys to `org.Employees`/`org.Departments` only.
- README: section "Phase 2: Projects & Work Intelligence".
