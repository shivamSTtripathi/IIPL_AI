# IIPL Attendance Monitoring System

Workforce attendance, geofenced punch-in and field-visit tracking for IIPL, with live dashboards for management.

Built with .NET 10, ASP.NET Core MVC (Razor) + Web API, EF Core 10 on SQL Server, ASP.NET Core Identity, JWT, SignalR, Bootstrap 5, ECharts and Leaflet/OpenStreetMap.

> **Status:** MVP (Release 1). See [What is implemented](#what-is-implemented) and [Known limitations](#known-limitations). Planning documents are in [docs/](docs).

## Solution layout

| Project | Purpose |
|---|---|
| `src/IIPL.Shared` | Result/Error types, paging, India time helpers |
| `src/IIPL.Domain` | Entities and pure business rules (attendance calculator, geofence, risk signals) |
| `src/IIPL.Application` | Use-case services, DTOs, validation, permission names |
| `src/IIPL.Infrastructure` | EF Core, Identity, JWT, permissions, audit, daily close job, seeding, migrations |
| `src/IIPL.Web` | Razor MVC web app (cookie sign-in), SignalR hub, JSON endpoints used by the pages |
| `src/IIPL.API` | REST API for mobile/integrations (JWT), OpenAPI + Scalar docs |
| `tests/*` | Unit, architecture, API integration and web smoke tests |

## Prerequisites

- .NET SDK 10.0.4xx (pinned in `global.json`)
- SQL Server LocalDB (installed with Visual Studio) or SQL Server 2019+
- Visual Studio 2026 (or `dotnet` CLI). Optional: `dotnet tool install -g dotnet-ef`

## First run (development)

1. **Secrets.** Nothing secret is stored in the repository. Both hosts share one user-secrets store:

   ```powershell
   dotnet user-secrets set "Seed:SuperAdmin:Password" "<a strong password>" --project src/IIPL.Web
   dotnet user-secrets set "Seed:SamplePassword" "<a strong password>" --project src/IIPL.Web
   dotnet user-secrets set "Jwt:SigningKey" "<at least 32 random characters>" --project src/IIPL.Web
   ```

   To see what is already set on this machine: `dotnet user-secrets list --project src/IIPL.Web`.

2. **Database.** `appsettings.Development.json` points at `(localdb)\MSSQLLocalDB`, database `IIPLAttendanceMonitoring`.
   In Development the web app applies migrations and seeds on start-up. To do it by hand:

   ```powershell
   dotnet ef database update -p src/IIPL.Infrastructure -s src/IIPL.Web
   ```

3. **Run.** In Visual Studio set `IIPL.Web` (and optionally `IIPL.API`) as start-up projects and press F5, or:

   ```powershell
   dotnet run --project src/IIPL.Web --launch-profile https
   dotnet run --project src/IIPL.API --launch-profile https
   ```

   - Web: https://localhost:7029 — sign in as `superadmin@iipl.local` with the password you set.
   - API docs (Development only): https://localhost:7177/scalar/v1

### Sample data

With `Seed:SampleData = true` (Development only, never in Production) the first start creates **clearly marked sample data**:
a head office geofence at placeholder coordinates in New Delhi, 7 departments, 18 employees (`first.last@sample.iipl.local`,
all using `Seed:SamplePassword`), 30 days of generated attendance, today's punches up to the current time (except the Managing
Director, so you can try punching in) and a few field assignments. Sample employees show a **Sample** badge. Replace the office
coordinates with the real ones under **Office geofences** before any pilot.

Useful sample accounts: `rajesh.kumar@…` (Managing Director), `priya.sharma@…` (HR Manager), `ankit.verma@…` (Department Manager),
`neha.gupta@…` (Team Leader), `farhan.ali@…` (Field Employee), `sanjay.bhatt@…` (Employee).

## Tests

```powershell
dotnet test IIPL.AttendanceMonitoring.slnx
```

Integration and web tests create their own LocalDB databases (`IIPLAttendanceMonitoring_Tests`, `IIPLAttendanceMonitoring_WebTests`),
generate their own passwords and drop the databases afterwards. They never touch `IIPLAttendanceMonitoring`.

## What is implemented

| Area | Implemented in MVP |
|---|---|
| Sign-in | Cookie sign-in (web), JWT + rotating refresh tokens with reuse detection (API), lockout after 5 failures, forced password change for new accounts, rate limiting |
| Authorization | 13 seeded roles, permission matrix editable in the UI, data scopes (organization / department / team / self) |
| Organization | Branches, departments, designations, employees with generated codes (`IIPL-0001`), reporting hierarchy with cycle checks |
| Attendance | Office punch in/out with one-shot browser GPS, circular geofence, accuracy threshold, consent notice, idempotent requests, multiple sessions per day, late / half day / early leave / overtime, daily close job (marks absent / incomplete) |
| Risk signals | Outside geofence, low accuracy, no location, clock skew, device change, implausible travel speed. Signals are flags for review, not accusations |
| Field work | Assign visits with a destination geofence, accept/decline, check in/out at the destination, manager review |
| Dashboards | Personal dashboard (punch, timeline, month calendar), management dashboard (KPIs, trend, department chart, live activity table) with SignalR live updates |
| Audit | Sign-ins, changes, and every view of another person's coordinates; viewer in the UI |
| API | `/api/v1/auth`, `/attendance`, `/employees`, `/departments`, `/field-assignments`, `/dashboard` |

## Phase 2: Projects & Work Intelligence

An addition to the attendance system (attendance, field work, sign-in and organization features are unchanged). Details and
decisions: `PHASE2_TRACKER.md`.

| Area | What it does |
|---|---|
| Project master | Projects with code, client, department, manager, dates, priority, status, members and roles; archive instead of delete |
| Modules | Modules per project with lead, members, estimates, priority, criticality and weighted progress |
| Tasks | Tasks per module with assignees, estimates, due dates, status flow, blocked reasons; "My work" page with self-reported work updates |
| Monitoring | Project and employee work monitoring, project dashboard (KPIs, charts, overdue and blocked work), activity history |
| Dependencies | Module and task dependencies created or approved by authorized users only, circular dependencies refused, hard blocking with a project-manager override |
| Dependency graph | Interactive graph of projects, modules, tasks, employees and dependencies, with filters |
| Workload analytics | Load per employee against limits (3 active projects, 10 open tasks, 80 estimated hours; optional `ProjectWorkload` config section), single-owner modules, uneven departments, plain-language insights |
| Reports | 9 project and employee reports with filters, Excel (.xlsx, ClosedXML) and CSV export |

Hours in Phase 2 are task estimates and self-reported work updates. They are kept separate from attendance and are never used to
measure productivity.

**Permissions** (group `Projects`, 13 permissions, granted once at start-up to built-in roles): Managing Director and Administrator get all;
Department Manager and Team Leader get View, ViewDependencies, ViewReports, ViewEmployeeWorkReports and UpdateOwnTasks; Employee gets
View and UpdateOwnTasks; other roles get none. Change them in Roles & permissions.

**Deploying the database change:** the additive migration `AddProjectWorkManagement` creates schema `proj` and its tables only.
Back up the database, then either let the app apply migrations at start-up as before, or generate a reviewable script:

```
dotnet ef migrations script InitialCreate AddProjectWorkManagement --idempotent -p src/IIPL.Infrastructure -s src/IIPL.Web -o local/deploy/phase2.sql
```

Sample projects are seeded in Development only.

## Privacy by design

- Location is read **only when the employee presses a button**. There is no background or continuous tracking, no camera,
  microphone, keystroke or screen capture.
- Employees acknowledge a location notice before their first punch.
- Coordinates of other people are visible only to roles with `Attendance.ViewOthersLocation`, and every view is audited.
- All timestamps are stored in UTC and shown in India Standard Time.

## Known limitations

- Front-end libraries (Lucide, ECharts, Leaflet, SignalR client) load from the jsDelivr CDN; Bootstrap is local. Offline intranet use needs them copied into `wwwroot/lib`.
- Punches made through the REST API are not pushed to the web dashboards' live feed (the API host has no SignalR hub); dashboards still show them on refresh.
- Browsers cannot track location in the background; field visits record check-in and check-out positions only.
- Overnight shifts, leave, holidays, regularization, breaks, reports/exports, biometric import and notifications are planned for later releases (see `TASK_TRACKER.md`).
- Access tokens stay valid for up to 15 minutes after a user is deactivated (refresh is refused immediately).
- No transactional outbox yet: a live update can be missed if the process stops right after saving; dashboards self-correct on refresh.
