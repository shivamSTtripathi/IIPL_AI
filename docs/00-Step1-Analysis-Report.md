# IIPL Attendance Monitoring System — Step 1 Analysis Report

**Step:** 1 — Project analysis, environment verification and implementation plan
**Date:** 14 December 2026
**Status:** Approved by the project owner on 14 December 2026 and saved in Step 2. Analysis only: no solution, source code, database, migration, package install, git change or commit was made during Step 1.

---

## 1. Environment verification (read-only)

| Item | Finding | Verdict |
|---|---|---|
| Working directory | `D:\Developments\IIPLAttendanceIntelligence` | OK |
| Folder contents | `.git`, `.vs`, `.gitattributes`, `.gitignore` (standard VisualStudio.gitignore, 363 lines) | Empty project, safe to build into |
| Git branch | **Currently on `14122026`**, not `master`. Branches: `14122026`, `master`, `origin/master` | ⚠ Confirm which branch to build on |
| Git status | Clean working tree; one commit `0b1d6e7 Add .gitattributes and .gitignore.` | OK |
| Remote | `origin` → `github.com/shivamSTtripathi/IIPL_AI.git` | OK |
| .NET SDKs | 10.0.302, 10.0.401 | OK for .NET 10 |
| Runtimes | .NET / ASP.NET Core 8.0.31, 9.0.20, 10.0.10, 10.0.12 | OK |
| Global tools | `dotnet-ef` 10.0.16, `dotnet-scaffold` 20.0.0 | OK, migrations tooling present |
| IDE | Visual Studio Community 2026 (v18) | OK |
| Git | 2.55.0 | OK |
| Node.js | v20.18.0 | OK for TypeScript/front-end build if needed |
| Docker | **Not installed** | Docker/Compose/Redis deferred (not needed for MVP) |

### SQL Server

| Item | Finding |
|---|---|
| Windows SQL Server services | Only `SQLWriter` (VSS Writer). **No full SQL Server instance (no MSSQLSERVER / SQLEXPRESS service).** |
| LocalDB | Instance `MSSQLLocalDB`, version 17.0.4025.3, **SQL Server 2025 RTM-CU3 Express Edition (64-bit)**, state Running, owner `SHIVAM\Admin` |
| Server collation | `SQL_Latin1_General_CP1_CI_AS` |
| Your login | Windows Integrated Security, member of `sysadmin` |
| Connectivity | ✅ Verified: connected to `(localdb)\MSSQLLocalDB` and ran read-only `SELECT` queries |
| `sqlcmd` | Present (ODBC 17 tools) but **fails: ODBC Driver 17 is not installed**. I used .NET SqlClient from PowerShell instead. Not a blocker; EF Core uses Microsoft.Data.SqlClient, not ODBC |
| `IIPLAttendanceMonitoring` | **Does not exist** (good, nothing to overwrite) |
| `IIPLAttendanceDB` | ⚠ **Exists, created today 14-12-2026 13:31 IST, completely empty** (0 tables, 0 views, 0 procedures). Not created by me. |
| Other databases (unrelated, will not be touched) | DataTypeDB, DCLPracticeDB, dms_pcdf, DMSMahila, HMS, HospitalManagementDb, MyTutorial2026, PmsInnovador, PmsInnovadorLive |

**Verified connection string for local development** (to go in `appsettings.Development.json` / user secrets, never committed with credentials):

```
Server=(localdb)\MSSQLLocalDB;Database=IIPLAttendanceMonitoring;Integrated Security=True;TrustServerCertificate=True;Encrypt=False;MultipleActiveResultSets=False
```

The proposed connection string is valid for this machine. No credentials are involved (Windows auth).

---

## 2. Business problem summary

IIPL runs a 10:00–18:00 office day (8 hours less approved breaks). Attendance today is split between a biometric punch machine and free-text IN/OUT messages in a WhatsApp group. That gives:

- **No verifiability:** a WhatsApp "IN" can be sent while still travelling.
- **No coverage for field staff:** auditors, sales and developers at client sites can't punch a machine.
- **No single view:** managers and the MD have no live or consolidated dashboard.
- **Manual arithmetic:** late, early-leave, overtime and missing-punch calculations are done by hand.
- **Disconnected sources:** biometric and WhatsApp data never meet.

The system must replace WhatsApp reporting with a server-timestamped, GPS-assisted, policy-driven check-in/out, cover field work with assignment-based visits and transparent tracking, reconcile with the biometric machine, and give role-appropriate dashboards and payroll-ready reports, while staying lawful and transparent under the DPDP Act, 2023.

---

## 3. Missing business information, assumptions and dependencies

### 3.1 Information I need from you (blocking items marked ★)

| # | Question | Why it matters |
|---|---|---|
| ★1 | Office address(es) and exact GPS coordinates; how many branches/offices? | Geofences, seed data |
| ★2 | Biometric machine **brand, model, firmware, and the software it uses** (e.g. eSSL/ZKTeco eTimeTrackLite, Realtime, Matrix COSEC). Can it export CSV/Excel? | Decides API vs file import vs DB sync |
| ★3 | Approx. headcount now and in 2 years; how many field staff? | Sizing, tracking volume, MVP seed |
| ★4 | Is the empty `IIPLAttendanceDB` meant for this project, or should I use the proposed `IIPLAttendanceMonitoring`? | Avoid two databases |
| ★5 | Which git branch should development happen on: `14122026` or a new feature branch off `master`? | Commit hygiene |
| 6 | Grace period for late arrival (e.g. 10 min?) and the half-day rule (e.g. < 4 h worked, or arrival after 14:00?) | Status engine |
| 7 | Break policy: fixed lunch window? paid/unpaid? max duration? | Working-hour calc |
| 8 | Weekly offs: Sunday only, or 2nd/4th Saturday? Holiday list source? | Calendar |
| 9 | Overtime: counted? Needs approval? | Reports |
| 10 | Leave types and annual entitlements (CL/SL/EL counts, carry-forward, accrual) | Leave module |
| 11 | Is remote work (WFH) allowed by default for developers, or only on approval per day? | Attendance methods |
| 12 | Employee ID format (e.g. `IIPL-0001`) | ID generation |
| 13 | Will employees use personal phones? Company phones? Both? | Device policy, privacy notice |
| 14 | Email server for notifications (Office 365, Gmail Workspace, SMTP)? SMS gateway needed in v1? | Notifications |
| 15 | Hosting target: on-premise IIS server, Windows VPS, or cloud? Public HTTPS domain? | Deployment; **browser GPS requires HTTPS** |
| 16 | Location data retention period (e.g. 90 days) and who approves the employee privacy notice (HR/legal)? | DPDP compliance |
| 17 | Payroll software in use (Tally, Excel, other)? Export format wanted? | Payroll export |

### 3.2 Working assumptions (until you correct them)

- Single company, one main office initially; multi-branch supported in the schema.
- Time zone Asia/Kolkata only for presentation; storage in UTC.
- Default policy: 10:00–18:00, 10-minute grace, 60-minute unpaid lunch break, Sunday weekly off, half day if worked < 4 h.
- Office geofence default radius 100 m; GPS accuracy threshold 50 m.
- Browser web app first (responsive, works on phone browsers); native mobile app is a later phase.
- Headcount under ~500; a single modular monolith on one server is ample.
- Biometric integration starts as **CSV/Excel import** until the machine is identified.

### 3.3 External dependencies

- HTTPS certificate and host (Geolocation API is blocked on plain HTTP except `localhost`).
- Map tiles: OpenStreetMap public tiles have a fair-use policy; production may need a tile provider (MapTiler, Stadia, self-hosted) — small cost decision later.
- SMTP account for email.
- Biometric vendor documentation/software.
- HR/legal sign-off on the location-tracking policy and privacy notice.

---

## 4. Technology stack review

The proposed stack is sound. My recommendations, with reasons:

| Area | Proposed | Recommendation |
|---|---|---|
| Runtime | .NET 10 / ASP.NET Core 10 | ✅ Keep. SDK 10.0.401 installed. Pin with `global.json`. |
| Architecture | Clean Architecture + DDD | ✅ Keep, applied as a **modular monolith** (section 5) |
| ORM | EF Core 10 + Dapper for reports | ✅ Keep. Dapper only for heavy report queries. |
| CQRS | MediatR where useful | ⚠ **MediatR is now commercially licensed (v13+).** Free for small companies under its community licence but needs registration. Alternatives: a thin in-house command/query dispatcher, or `Mediator` (source-generated, MIT). I recommend a small in-house dispatcher or plain application services. Your decision. |
| Mapping | AutoMapper or manual | ⚠ **AutoMapper is also commercially licensed now.** Recommend **manual mapping / Mapperly (MIT, source-generated)**. |
| Validation | FluentValidation | ✅ Keep (Apache 2.0). |
| Identity | ASP.NET Core Identity + JWT + refresh rotation | ✅ Keep. Web (MVC) uses **cookie auth**; API uses **JWT** for future mobile app. Same Identity store. |
| Real time | SignalR | ✅ Keep. Redis backplane only when scaling out. |
| Jobs | Hangfire + hosted services | ✅ Hangfire with SQL Server storage (LGPL, free tier fine). |
| API docs | Swagger | ⚠ .NET 10 ships `Microsoft.AspNetCore.OpenApi` built in; pair with **Scalar** or Swashbuckle UI. Recommend built-in OpenAPI + Scalar. |
| Logging | Serilog + OpenTelemetry | ✅ Serilog to console + rolling file + SQL (optional). OpenTelemetry later milestone. |
| UI | MVC + Razor + Bootstrap 5 | ✅ Keep. Charts: **Apache ECharts** (richer dashboards). Maps: **Leaflet + OSM**. Icons: **Lucide**. Three.js only for one small executive visual. |
| Infra | Docker, Redis, Compose | ⏸ Defer. Docker isn't installed; not needed for MVP. IIS first. |
| CI | GitHub Actions | ✅ Add a build + test workflow early (cheap). |
| Database | SQL Server | ✅ LocalDB (SQL Server 2025) verified for dev. Production needs SQL Server Express/Standard on the server. Use `geography` type? See note. |

**Geography note:** store latitude/longitude as `decimal(9,6)` plus computed distance in the app (Haversine). SQL `geography` is optional and adds NetTopologySuite; I recommend plain decimals for MVP for simplicity and portability.

**Package licences to confirm with you before install:** MediatR and AutoMapper (commercial). Everything else is open source.

---

## 5. Recommended system architecture

**Pattern:** Modular monolith using Clean Architecture, with each business module isolated behind its own contracts so it can be lifted into a microservice later. One deployable web host for v1 (MVC UI + REST API + SignalR hub), one SQL Server database with **one schema per module**.

```
Browser (MVC/Razor + JS)  ──cookie──►  IIPL.Web  (MVC, SignalR hubs, BFF)
Future mobile app         ──JWT────►  IIPL.API (REST /api/v1)
                                         │
                       IIPL.Application  (use cases, validation, policies)
                                         │
                       IIPL.Domain       (entities, value objects, rules)
                                         ▲
                       IIPL.Infrastructure (EF Core, Dapper, Identity, Hangfire, email, file import)
                                         │
                                  SQL Server (schemas per module)
```

**Recommendation on Web vs API:** two host projects (`IIPL.Web`, `IIPL.API`) sharing Application/Infrastructure. For the MVP I recommend the Web project calls the Application layer **in-process** (not over HTTP to the API) — faster to build, one fewer network hop, simpler auth. The API host exposes the same use cases for mobile/integrations.

### Recommended solution structure

```
IIPL.AttendanceMonitoring.slnx          (.NET 10 default solution format; .sln also possible)
global.json                              (pin SDK 10.0.401)
Directory.Build.props                    (nullable, warnings-as-errors, analyzers, LangVersion)
Directory.Packages.props                 (central package versions)
.editorconfig
/src
  /IIPL.Domain                 entities, value objects, domain events, enums, domain services (no dependencies)
  /IIPL.Application            use cases (commands/queries), DTOs, validators, interfaces, policies
  /IIPL.Infrastructure         EF Core DbContext + configurations + migrations, Identity, Dapper queries,
                               Hangfire jobs, email, biometric import, clock, geo calc
  /IIPL.API                    REST controllers (thin), JWT, OpenAPI, rate limiting, health checks
  /IIPL.Web                    MVC + Razor views, cookie auth, SignalR hubs, static assets
  /IIPL.Shared                 cross-cutting primitives: Result<T>, error codes, paging, constants, contracts
/tests
  /IIPL.UnitTests              domain + application (xUnit)
  /IIPL.IntegrationTests       API + DB (WebApplicationFactory + LocalDB / Testcontainers later)
  /IIPL.ArchitectureTests      layer dependency rules (NetArchTest)
/docs/01-Project-Overview … /12-User-Manual
DEVELOPMENT_PROGRESS.md
TASK_TRACKER.md
README.md
```

Inside Domain/Application/Infrastructure, code is foldered **by module** (`Identity`, `Organization`, `Attendance`, `Field`, `Leave`, `Notifications`, `Reporting`, `Audit`, `Integration`) so module boundaries are visible and testable. Architecture tests will forbid cross-module access except through the module's public contracts.

Dependency rule: Domain ← Application ← Infrastructure ← API/Web. Domain references nothing. Shared is referenced by all.

---

## 6. Bounded contexts, microservice boundaries and deployment strategy

| # | Bounded context | Responsibilities | Owns data (schema) | Publishes events | Consumes |
|---|---|---|---|---|---|
| 1 | Identity & Access | Users, login, JWT/refresh tokens, roles, permissions, lockout | `identity` (AspNet*, RefreshTokens, Permissions, RolePermissions) | UserCreated, RoleChanged | EmployeeOnboarded |
| 2 | Organization & Employee | Employees, departments, branches, designations, hierarchy, office locations, geofences | `org` | EmployeeOnboarded, EmployeeTransferred, EmployeeExited | — |
| 3 | Attendance | Check-in/out, events, daily records, status engine, breaks, regularization | `att` | CheckedIn, CheckedOut, LateArrivalDetected, AttendanceCorrected | ShiftAssigned, LeaveApproved, BiometricPunchImported, FieldVisitCheckedIn |
| 4 | Field & Location | Assignments, visits, tracking sessions, location points, retention | `field` | FieldVisitCheckedIn/Out, TrackingStarted/Stopped | CheckedOut (to stop tracking) |
| 5 | Leave & Shift | Shifts, schedules, holidays, weekly offs, leave types, balances, applications | `leave` | LeaveApproved, ShiftAssigned | EmployeeOnboarded |
| 6 | Notification | In-app, email, SignalR push, optional SMS | `notify` | — | almost all events |
| 7 | Reporting & Analytics | Read models, dashboards, exports | read-only views/queries (no owned writes) | — | all events (for live dashboard) |
| 8 | Audit & Compliance | Audit trail, location-access log, retention policies | `audit` | — | all domain events + access events |
| 9 | Integration (Biometric) | Devices, import jobs, punch records, ID mapping, reconciliation | `bio` | BiometricPunchImported | — |

**Initial deployment (v1):** one process. Events are dispatched **in-process** after the transaction commits, using a transactional **outbox table** so no event is lost. This keeps consistency simple (single DB transaction per use case) while proving the boundaries.

**Communication rules now:** modules never query another module's tables directly; they call its public application interface or react to its events. Reporting is the one exception, reading via dedicated SQL views.

**Path to microservices later (only when justified by scale or team size):**
- Extract a module by moving its schema to its own database and replacing the in-process bus with a broker (RabbitMQ or Azure Service Bus) reading the same outbox.
- Service-to-service auth: OAuth2 client-credentials JWT with audience per service.
- Discovery: reverse proxy (YARP) or container orchestrator DNS; no Consul needed.
- Failure handling: outbox + idempotent consumers + retries with Polly; dead-letter queue.
- Consistency: eventual between services; strong within a service.
- Likely first extraction candidates: Biometric Integration and Location Tracking (highest load / most isolated).

I don't recommend splitting into microservices for the first release: one team, under ~500 users, and it would multiply deployment and debugging cost with no benefit.

---

## 7. Application modules

| Module | Key features | Release |
|---|---|---|
| Identity & Access | Login, logout, refresh rotation/revocation, password policy, lockout, roles, configurable permissions UI | MVP |
| Organization | Departments, branches, designations, office locations, geofences, reporting hierarchy | MVP |
| Employee management | Onboarding, ID generation, profile, employment status, manager, shift and location assignment | MVP |
| Attendance core | Office GPS check-in/out, server timestamps, geofence validation, risk flags, daily status engine, history | MVP |
| Shift & calendar | Standard 10–6 shift, grace, weekly off, holidays | MVP (basic) |
| Employee dashboard | Punch UI, timer, today status, calendar, monthly summary | MVP |
| MD / manager dashboard | KPI cards, live activity list (SignalR), department chart, trend chart | MVP |
| Field attendance | Assignments, accept, field check-in/out, visit review | MVP (core) |
| Location tracking | Consent, sessions, watchPosition capture, indicator, history, access audit, retention | Release 2 |
| Live map | Office + field markers, role-filtered | Release 2 |
| Break management | Start/end, policy, history | Release 2 |
| Regularization | Requests, approvals, preserved original events | Release 2 |
| Leave management | Types, balances, apply/approve, history | Release 2 |
| Notifications | In-app + SignalR, email | Release 2 |
| Reports & exports | Daily, monthly, late, early, working hours, field, leave, overtime; Excel/CSV/PDF | Release 2–3 |
| Audit & compliance | Audit log viewer, location-access log, retention jobs | MVP (logging) / R2 (UI) |
| Biometric integration | Device registry, CSV/Excel import, ID mapping, dedupe, reconciliation report | Release 3 |
| Remote work | WFH request/approval, WFH check-in | Release 2 |
| Observability & deployment | Health checks, OpenTelemetry, IIS deploy, CI | Ongoing / Release 3 |

---

## 8. Role and permission matrix

Permissions are stored in the database (`Permissions`, `RolePermissions`) and enforced server-side with policy-based authorization (`[Authorize(Policy = "Attendance.ViewDepartment")]`). Data scope is a separate axis: **Self / Team / Department / Organization**.

Legend: ✅ full · 👁 view only · 🔹 own data only · 👥 team/department scope · — none

| Permission group | Super Admin | MD | Admin | HR Mgr | Dept Mgr | Team Lead | Auditor | Sales | Developer | Employee | Field Emp | Accounts | Report Viewer |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| System settings, roles, permissions | ✅ | — | ✅ (no Super Admin mgmt) | — | — | — | — | — | — | — | — | — | — |
| Departments / branches / designations | ✅ | 👁 | ✅ | ✅ | 👁 | — | — | — | — | — | — | — | — |
| Office locations & geofences | ✅ | 👁 | ✅ | 👁 | — | — | — | — | — | — | — | — | — |
| Shifts, holidays, policies | ✅ | 👁 | ✅ | ✅ | 👁 | — | — | — | — | — | — | — | — |
| Employee onboarding / profiles | ✅ | 👁 | ✅ | ✅ | 👁👥 | 👁👥 | 🔹 | 🔹 | 🔹 | 🔹 | 🔹 | 👁 (pay-related) | — |
| Own check-in/out, breaks, history | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | — |
| View attendance of others | ✅ org | ✅ org | ✅ org | ✅ org | 👥 dept | 👥 team | — | — | — | — | — | 👁 org | 👁 org |
| Approve regularization | ✅ | ✅ | ✅ | ✅ | 👥 | 👥 (if delegated) | — | — | — | — | — | — | — |
| Edit attendance directly | — (only via regularization workflow, audited) | | | | | | | | | | | | |
| Leave apply | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | — |
| Leave approve | ✅ | ✅ | ✅ | ✅ | 👥 | 👥 (if delegated) | — | — | — | — | — | — | — |
| Create field assignments | ✅ | ✅ | ✅ | — | 👥 | 👥 | — | — | — | — | — | — | — |
| Field check-in/out, visit report | — | — | — | — | — | — | ✅ | ✅ | ✅ (client site) | — | ✅ | — | — |
| View live map / location history | ✅ | ✅ org | ✅ | — (by default) | 👥 dept | 👥 team | 🔹 | 🔹 | 🔹 | 🔹 | 🔹 | — | — |
| Remote-work (WFH) check-in | — | — | — | — | — | — | — | — | ✅ (approved) | ✅ (approved) | — | ✅ (approved) | — |
| Dashboards | Org | Executive org | Org | Org | Dept | Team | Personal | Personal | Personal | Personal | Personal | Personal + reports | Org (read-only) |
| Reports & exports | ✅ | ✅ | ✅ | ✅ (payroll export) | 👥 | 👥 | 🔹 | 🔹 | 🔹 | 🔹 | 🔹 | ✅ payroll export | 👁 |
| Audit logs | ✅ | 👁 | 👁 | — | — | — | — | — | — | — | — | — | — |
| Biometric import | ✅ | — | ✅ | ✅ | — | — | — | — | — | — | — | — | — |

Notes:
- A user can hold several roles; effective permissions are the union, and scope is the widest granted.
- Every location-history view by someone other than the employee is written to the audit log.
- Roles like Auditor/Sales/Developer are **job roles** layered on top of the base Employee role.

---

## 9. Proposed database entities and relationships

Conventions: `int`/`bigint` identity PKs internally plus a `uniqueidentifier PublicId` where exposed in URLs; all mutable tables carry `CreatedAtUtc, CreatedBy, UpdatedAtUtc, UpdatedBy, IsDeleted, RowVersion`. All times `datetime2(3)` UTC. Coordinates `decimal(9,6)`.

| Schema | Entity | Purpose | Key relationships |
|---|---|---|---|
| identity | Users (AspNetUsers) | Login account | 1–1 Employee |
| identity | Roles, UserRoles | Roles, many-to-many | Users ⟷ Roles |
| identity | Permissions, RolePermissions | Configurable permissions | Roles ⟷ Permissions |
| identity | RefreshTokens | Rotation + revocation (token family, hashed) | N–1 User |
| org | Branches | Company branches | 1–N OfficeLocations, Departments |
| org | Departments | Departments (self-ref for sub-departments optional) | 1–N Employees; HeadEmployeeId |
| org | Designations | Job titles | 1–N Employees |
| org | Employees | Employee master (code, name, contact, join date, status) | N–1 Department, Designation, Branch; ManagerId self-ref; 1–1 User |
| org | OfficeLocations | Physical office with lat/long | N–1 Branch; 1–N Geofences |
| org | Geofences | Radius, accuracy threshold, active flag | N–1 OfficeLocation |
| org | EmployeeDeviceRegistrations | Privacy-conscious device reference (hashed id, label, first/last seen) | N–1 Employee |
| leave | Shifts | Start/end, grace, half-day threshold, break minutes | 1–N WorkSchedules |
| leave | WorkSchedules | Employee ↔ Shift over a date range, weekly offs | N–1 Employee, Shift |
| leave | AttendancePolicies | Allowed methods, geofence rules, WFH allowed, tracking interval | assigned to Department/Employee |
| leave | Holidays | Holiday calendar per branch | N–1 Branch |
| leave | LeaveTypes, LeaveBalances, LeaveApplications | Leave config, per-employee per-year balance, requests with approver | Employee 1–N |
| att | AttendanceEvents | **Immutable** raw events: CheckIn, CheckOut, BreakStart/End, Correction, BiometricPunch; server time, client time, coords, accuracy, distance, geofence status, method, device ref, risk flags | N–1 Employee; optional N–1 FieldVisit, BiometricPunchRecord, RegularizationRequest |
| att | AttendanceRecords | **Derived** daily summary: date, first in, last out, worked minutes, break minutes, status, late/early minutes, overtime, IsRegularized | unique (EmployeeId, AttendanceDate) |
| att | BreakRecords | Break intervals | N–1 AttendanceRecord |
| att | AttendanceRegularizationRequests | Request type, reason, proposed times, status, approver, decision time | N–1 Employee, AttendanceRecord |
| field | FieldAssignments | Destination, lat/long, purpose, expected window, assigned by, status | N–1 Employee (assignee), Employee (assigner) |
| field | FieldVisits | Check-in/out coords and times, duration, notes, manager approval | N–1 FieldAssignment |
| field | LocationTrackingSessions | Consent time, start/stop, reason, interval, ended-by | N–1 Employee; optional N–1 FieldAssignment |
| field | LocationHistory | Points: time, lat/long, accuracy, speed, source | N–1 Session (high volume, indexed by SessionId, CapturedAtUtc) |
| notify | Notifications | In-app notifications, read state | N–1 User |
| audit | AuditLogs | Who did what, entity, old/new values (JSON), IP, user agent | N–1 User |
| audit | LocationAccessLogs | Who viewed whose location and why | N–1 User, Employee |
| bio | BiometricDevices | Brand, model, serial, location | N–1 OfficeLocation |
| bio | BiometricImportJobs | File name, hash, rows, status, errors | N–1 Device |
| bio | BiometricPunchRecords | Device user id, punch time, direction, dedupe hash, mapped employee | N–1 ImportJob; optional N–1 Employee |
| bio | BiometricEmployeeMappings | Device user id ↔ Employee | N–1 Employee, Device |
| infra | OutboxMessages | Reliable event dispatch | — |

Key design decisions:
- **Events vs records:** `AttendanceEvents` is append-only and never edited; `AttendanceRecords` is recomputed from events. Corrections add a new Correction event linked to an approved regularization request. This preserves history as you require.
- **Unique constraints:** one `AttendanceRecord` per employee per date; one open check-in per employee (filtered unique index); dedupe hash on biometric punches.
- **Indexes:** `(EmployeeId, AttendanceDate)`, `(AttendanceDate, Status)`, `(SessionId, CapturedAtUtc)`, `(DepartmentId)` etc.
- **Payroll-ready:** monthly summary view derived from AttendanceRecords + Leave; no payroll tables in v1.
- **Minimal personal data:** no Aadhaar/PAN, no photos in v1; device id stored hashed.

Full column-level data dictionary and the Mermaid ERD come in the documentation step (Step 2.x), not now.

---

## 10. Security and privacy requirements

### Security
- ASP.NET Core Identity password hashing (PBKDF2), strong password policy, lockout after failed attempts.
- Web: cookie auth with `HttpOnly`, `Secure`, `SameSite=Strict`, anti-forgery tokens on all forms/AJAX POSTs.
- API: short-lived JWT access token (≈15 min) + refresh token rotation with reuse detection (revoke whole family), stored hashed.
- Server-side authorization on every endpoint and every query (data scope filter), never UI-only.
- **Server-generated timestamps only**; client time stored for diagnostics.
- FluentValidation on every request; EF Core parameterized queries; Dapper only with parameters.
- Output encoding (Razor), Content-Security-Policy, X-Content-Type-Options, Referrer-Policy, Permissions-Policy (geolocation=self), HSTS.
- Rate limiting on login, refresh and check-in endpoints.
- Secrets via user-secrets in dev and environment variables / protected config in production; nothing in git.
- Structured security logging (login success/fail, lockouts, permission denials, token reuse).
- Audit trail for all admin and attendance-changing actions; location access logged.
- Optimistic concurrency (`RowVersion`) to stop double-processing.

### Privacy (DPDP Act, 2023 and DPDP Rules, 2025)
- Clear **privacy notice** shown before first location capture; record consent/acknowledgement with timestamp and notice version.
- Purpose limitation: location only at check-in/out and during active approved field sessions or working hours; **no tracking outside those**.
- Always-visible "Location tracking active" indicator; employee can see their own history.
- Access to others' locations restricted by role and scope, and audited.
- Data minimisation: no continuous tracking for office staff; configurable retention (e.g. 90 days for raw points) with automatic purge job.
- Employee right to access their data; correction through regularization.
- Breach handling procedure documented.
- **I am not a lawyer.** Consent or a notice is not a substitute for HR/legal reviewing IIPL's actual obligations under the DPDP Act and Rules. This must be reviewed before production use.

### What the system will NOT do
No covert tracking, no background tracking when the browser is closed, no keylogging, webcam or screen capture.

---

## 11. Dependency-based roadmap and numbered approval steps

Each step below is small, ends with a build/test report, and waits for your approval.

### Milestone 1 — Requirements and architecture (documentation)
| Step | Deliverable |
|---|---|
| 1 | ✅ This analysis report (approved 14-12-2026) |
| 2 | Save approved planning files: `TASK_TRACKER.md`, `DEVELOPMENT_PROGRESS.md`, `docs/01-Project-Overview/` (charter, problem statement, scope, stakeholders, feasibility) |
| 3 | SRS v1 (`docs/02-SRS`) with FR-xxx / NFR-xxx IDs for MVP scope |
| 4 | Architecture + SDD (`docs/03-SDD`, `docs/04-Architecture`) incl. component and deployment diagrams |
| 5 | Database design: data dictionary + Mermaid ERD (`docs/07-ERD`, `docs/09-Database`) |
| 6 | DFD L0/L1/L2 (`docs/05-DFD`) |
| 7 | UML: use cases, class, key sequence and activity diagrams (`docs/06-UML`) |

*Option to go faster:* steps 3–7 can be cut to "MVP-scope only" and expanded later, so coding starts sooner.

### Milestone 2 — Solution foundation
| Step | Deliverable |
|---|---|
| 8 | Create solution, 6 src + 3 test projects, references, `global.json`, `Directory.Build.props`, central packages. Build + empty tests pass. |
| 9 | Cross-cutting: Serilog, global exception handling (ProblemDetails), configuration, health checks, OpenAPI + Scalar, security headers |
| 10 | EF Core DbContext, audit-field interceptor, soft-delete filter, outbox table; verify LocalDB connectivity; **first migration and DB creation (needs your explicit approval)** |
| 11 | Architecture tests + GitHub Actions build/test workflow |

### Milestone 3 — Identity and organization
| Step | Deliverable |
|---|---|
| 12 | Identity: users, roles, seeded Super Admin (password from user secrets), cookie login for Web |
| 13 | JWT + refresh-token rotation for API; auth tests |
| 14 | Permissions model + policy-based authorization + data scopes; permissions admin UI |
| 15 | Departments, branches, designations CRUD (API + UI) |
| 16 | Employee onboarding, ID generation, hierarchy, user-employee link |
| 17 | Office locations and geofence configuration UI (Leaflet map picker) |

### Milestone 4 — Core attendance
| Step | Deliverable |
|---|---|
| 18 | Domain: shift, policy, attendance event/record, status engine + unit tests (the 12 business scenarios) |
| 19 | Geofence/distance service + risk flags + tests |
| 20 | Check-in/out API (server time, duplicate prevention, transactions) + integration tests |
| 21 | Employee punch UI (geolocation, permission handling, timer) |
| 22 | Attendance history + monthly calendar for employee; daily record recomputation job |

### Milestone 5 — Field attendance and GPS
| 23 | Field assignments (create, accept) |
| 24 | Field visit check-in/out + manager review |
| 25 | Consent + tracking sessions + watchPosition capture + visible indicator |
| 26 | Location history view, access audit, retention purge job |

### Milestone 6 — Dashboards and real time
| 27 | SignalR hub + live attendance events |
| 28 | MD dashboard: KPI cards, department and trend charts |
| 29 | Manager dashboard (scoped) + live activity table + filters |
| 30 | Live map (role-filtered) |
| 31 | UI polish pass: theme (dark/light), responsive, small Three.js visual |

### Milestone 7 — Supporting modules
| 32 | Breaks | 33 | Regularization workflow | 34 | Leave types, balances, apply/approve | 35 | Holidays + weekly offs + flexible shifts | 36 | Notifications (in-app + email) | 37 | WFH approval |

### Milestone 8 — Reporting and integration
| 38 | Daily/monthly/late/early/working-hour reports (Dapper) | 39 | Excel/CSV/PDF export | 40 | Audit log viewer | 41 | Biometric: CSV import, mapping, dedupe | 42 | Reconciliation report |

### Milestone 9 — Testing and security
| 43 | Test coverage gaps, SignalR tests | 44 | Security review + OWASP checklist | 45 | Performance (indexes, query plans, caching) |

### Milestone 10 — Deployment and delivery
| 46 | IIS deployment guide + publish profile | 47 | Backup/restore + migration scripts | 48 | Production configuration + HTTPS | 49 | UAT checklist + user/admin manuals | 50 | MD demo script and presentation |

Steps may be split further if any turns out larger than expected.

### Milestone acceptance criteria

| Milestone | Accepted when |
|---|---|
| M1 | Docs in `/docs` reviewed by you; every MVP requirement has an ID; ERD covers all MVP entities |
| M2 | `dotnet build` 0 errors/0 warnings; all test projects run; app starts in VS 2026; `/health` returns Healthy; DB created via migration only after approval |
| M3 | Login works for seeded roles; unauthorized endpoints return 401/403 in tests; employee + department CRUD works; permission changes take effect without code change |
| M4 | Scenarios 1, 2, 3, 4, 6, 7, 10 pass as automated tests; check-in inside geofence = Office, outside is rejected or routed to Field; server time only; duplicate punch blocked |
| M5 | Field visit end-to-end works on a phone browser over HTTPS; tracking only during active session; indicator visible; location views audited; scenario 5, 9 pass |
| M6 | MD dashboard updates live within ~2 s of a check-in; manager sees only own department; map shows only permitted markers |
| M7 | Leave, break, regularization flows approved end-to-end with original events preserved (scenario 8) |
| M8 | Reports match hand-calculated sample month; exports open in Excel; biometric sample file imports with dedupe and reconciliation (scenario 12) |
| M9 | All tests green; security checklist complete; key pages load < 2 s on office PC |
| M10 | Deployed to IIS with HTTPS; backup/restore tested; UAT signed off |

---

## 12. Technical risks and limitations

| Risk | Impact | Mitigation |
|---|---|---|
| **Browser GPS is spoofable** (mock-location apps, devtools) | False office check-ins | Risk flags (accuracy, impossible travel, device change, mock indicators), biometric reconciliation; never auto-accuse; native app later for stronger checks |
| **Browser cannot track in background** (tab closed, screen locked, iOS suspends JS) | Field tracking gaps | Be honest in UI: show last update time; record gaps; plan native Android/iOS app for background tracking |
| Indoor GPS accuracy poor (50–500 m) | Valid employees rejected | Accuracy threshold + configurable radius + exception/regularization path; consider office Wi-Fi/IP as secondary signal |
| **Geolocation needs HTTPS** | Won't work on LAN HTTP | HTTPS on IIS with valid cert; `localhost` fine for dev |
| Biometric machine unknown | Integration may only be file-based | CSV import first; investigate vendor SDK after model known |
| Commercial licences (MediatR, AutoMapper) | Cost/compliance | Use MIT alternatives or in-house code |
| LocalDB ≠ production SQL Server | Surprises in deploy | Deploy-time test on SQL Server Express/Standard; avoid LocalDB-only features |
| Docker not installed | Can't run Redis/Compose locally | Not needed until scale-out |
| ODBC driver missing for `sqlcmd` | Minor tooling friction | Use SSMS / VS SQL Server Object Explorer; optional install later (your approval) |
| DPDP compliance is a legal question | Regulatory exposure | HR/legal review of notice, retention and purpose before go-live |
| Scope size (50 steps) | Long timeline | MVP-first slice (section 13); defer advanced features |
| OSM tile usage policy | Tiles blocked at scale | Switch to a tile provider for production |

---

## 13. Fastest reliable path to a demonstrable MVP

**MVP goal:** an employee logs in on a phone browser at the office, checks in inside the geofence with server time, and the MD sees it appear live on the dashboard; a field employee checks in at an assigned visit; late arrivals and working hours are calculated correctly.

**MVP scope (Steps 2–31, trimmed):**
1. Light documentation (charter, MVP-scope SRS, ERD) — Steps 2, 3, 5.
2. Foundation — Steps 8–11.
3. Identity with cookie login + roles/permissions — Steps 12, 14 (JWT Step 13 can follow).
4. Org + employees + geofence — Steps 15–17.
5. Attendance core — Steps 18–22.
6. Field visits (without continuous tracking) — Steps 23–24.
7. SignalR + MD dashboard + live list — Steps 27–28.
8. Seed data clearly marked as **sample**: 3 departments, ~20 sample employees, 1 office.

**Deferred past MVP:** continuous tracking, live map, leave, breaks, regularization, notifications, exports, biometric, Docker/Redis, OpenTelemetry, Three.js.

This is roughly 20 approval steps to a demo, rather than 50.

---

## 14. Proposed planning files (need your approval) and decisions

Step 2 (approved 14-12-2026) created exactly:

- `TASK_TRACKER.md` (root)
- `DEVELOPMENT_PROGRESS.md` (root)
- `docs/00-Step1-Analysis-Report.md` (this report)
- `docs/01-Project-Overview/Project-Charter.md`
- `docs/01-Project-Overview/Problem-Statement-and-Scope.md`
- `docs/01-Project-Overview/Stakeholders-and-Feasibility.md`

### Decisions I need from you
1. **Git branch:** continue on `14122026`, or create `feature/foundation` from `master`?
2. **Database name:** use the proposed `IIPLAttendanceMonitoring` (new, created only in Step 10 with approval), or the existing empty `IIPLAttendanceDB`?
3. **MediatR / AutoMapper:** use MIT alternatives (my recommendation) or the commercial libraries?
4. **Documentation depth:** full docs before coding (Steps 2–7), or MVP-scope docs then code (my recommendation for speed)?
5. Answers to the ★ questions in section 3.1 when available (biometric model and office coordinates are the most important; they don't block Steps 2–11).

---

*Step 1 approved 14-12-2026. The four decisions above remain open; see TASK_TRACKER.md.*
