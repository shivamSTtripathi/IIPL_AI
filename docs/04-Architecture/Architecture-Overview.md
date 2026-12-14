# Architecture overview — IIPL Attendance Monitoring System

_Version 1.0 · 14-12-2026 · describes the MVP as implemented. Detailed design: [SDD](../03-SDD/SDD-v1.md). Database: [Database design](../09-Database/Database-Design.md)._

## 1. Style

A **modular monolith** with Clean Architecture layers. One deployable Web app and one optional REST API share the same
Application and Infrastructure code and one SQL Server database. Modules (Organization, Scheduling, Attendance, Field, Audit,
Identity) are separated by namespace and by database schema, so they can be split into services later without redesign.

```mermaid
flowchart LR
    subgraph Clients
        B[Browser - Razor pages, ECharts, Leaflet]
        M[Mobile / integrations]
    end
    subgraph Hosts
        W[IIPL.Web\nMVC + cookie auth\nSignalR hub\nDaily close job]
        A[IIPL.API\nREST + JWT\nOpenAPI / Scalar]
    end
    subgraph Core
        APP[IIPL.Application\nuse-case services, validation, permissions]
        DOM[IIPL.Domain\nentities + pure rules]
        SH[IIPL.Shared\nResult, paging, IST time]
    end
    INF[IIPL.Infrastructure\nEF Core, Identity, JWT, audit, seeding]
    DB[(SQL Server\nIIPLAttendanceMonitoring)]
    B -- HTTPS + cookie --> W
    B -- WebSocket --> W
    M -- HTTPS + Bearer --> A
    W --> APP
    A --> APP
    W --> INF
    A --> INF
    APP --> DOM
    DOM --> SH
    INF --> APP
    INF --> DB
```

Dependency rules (enforced by `tests/IIPL.ArchitectureTests`): Domain depends on nothing but Shared; Application does not
reference Infrastructure, ASP.NET Core or SQL client; Infrastructure does not reference the hosts.

## 2. Key decisions

| Decision | Choice | Reason |
|---|---|---|
| Request handling | Plain application services returning `Result<T>` | MediatR and AutoMapper are now commercially licensed; services keep the code simple and testable |
| Validation | FluentValidation in the Application layer | One source of rules for Web and API |
| Persistence | EF Core 10, code-first migrations, schemas per module | Typed queries, migrations reviewed as code |
| Attendance model | Append-only `AttendanceEvents` + recalculated `AttendanceRecords` | Full history for audits and disputes; daily figures are reproducible from events |
| Rules | Pure static functions (`AttendanceCalculator`, `GeofenceEvaluator`, `RiskEvaluator`) | Deterministic and unit-tested without a database |
| Authentication | Cookies for the web app; JWT + rotating refresh tokens for the API | Each client type uses its safest standard option |
| Authorization | Permissions stored in the database, checked by a dynamic policy provider; data scopes (organization, department, team, self) | Role rights can change without a release; managers see only their people |
| Real time | SignalR groups per organization, department, team and employee | Live dashboards without polling; users only join groups their scope allows |
| Background work | `BackgroundService` daily close at 00:10 IST with 7-day catch-up | No extra infrastructure for the MVP; Hangfire can replace it later |
| Time | UTC in storage, `Asia/Kolkata` for display and for the attendance date | Correct ordering and reporting regardless of server time zone |

## 3. Main flow: office punch-in

```mermaid
sequenceDiagram
    actor E as Employee
    participant P as Browser
    participant W as IIPL.Web
    participant S as AttendanceService
    participant D as SQL Server
    participant H as SignalR hub
    E->>P: Press "Punch in"
    P->>P: One-shot geolocation (high accuracy)
    P->>W: POST /web-api/attendance/check-in (antiforgery, idempotency key)
    W->>S: CheckInAsync
    S->>D: Load employee, policy, shift, office, consent, open session
    S->>S: Geofence + risk evaluation
    alt outside geofence and policy = Reject
        S-->>W: Validation error (distance, radius)
    else accepted
        S->>D: Insert event, recalculate daily record (one transaction)
        S->>H: attendanceChanged to scoped groups
        S-->>W: Result with status and message
    end
    W-->>P: JSON
```

## 4. Security and privacy controls

- HTTPS only, HSTS outside Development, security headers with a strict Content-Security-Policy (no inline scripts).
- Antiforgery on all web form and JSON posts; rate limiting on sign-in and punches.
- Lockout after 5 failed sign-ins; forced password change for accounts created by HR; password hashing by ASP.NET Core Identity.
- Refresh tokens stored only as hashes; reuse of an old token revokes the whole token family.
- Location read only on a button press; consent notice before the first punch; coordinate views audited.
- Secrets only in user secrets (development) or environment variables / a vault (production).

## 5. Future service boundaries

If load or team size requires it, the modules map to services as follows: Identity & Access, Organization, Attendance
(events + calculator + close job), Field Operations, Reporting (read models), Notifications and Integration (biometric import, payroll export).
The current schemas already follow these boundaries. Cross-module calls would move to an outbox + message broker.

## 6. Deployment (target)

Windows Server with IIS (ASP.NET Core Module, in-process) and SQL Server 2019+ on the company network, HTTPS certificate
from IIPL's domain. Development uses SQL Server LocalDB. Details are planned for Milestone 10 (`TASK_TRACKER.md`).
