# Software Design Document (SDD) — IIPL Attendance Monitoring System v1

| Field | Value |
|---|---|
| Document ID | IIPL-AMS-SDD-001 |
| Version | 1.0 |
| Date | 14-12-2026 |
| Related | `docs/02-SRS/SRS-v1-MVP.md`, `docs/04-Architecture/Architecture-Overview.md` |

This document describes how the MVP (Release 1) is designed. Items marked **(planned)** are designed but not part of R1 code.

## 1. Design goals
1. Correct, auditable attendance with server-authoritative time.
2. Clear module boundaries inside one deployable (modular monolith) so modules can be extracted later.
3. Thin controllers; business rules in Domain/Application; infrastructure behind interfaces.
4. Simple enough for a small team to maintain: no unnecessary abstractions.

## 2. Layers and dependency flow

```mermaid
flowchart TB
    Web["IIPL.Web<br/>MVC + Razor + SignalR hub<br/>cookie auth"] --> App
    API["IIPL.API<br/>REST /api/v1<br/>JWT auth + OpenAPI"] --> App
    Web --> Infra
    API --> Infra
    Infra["IIPL.Infrastructure<br/>EF Core, Identity, JWT, Dapper,<br/>background jobs, audit"] --> App
    App["IIPL.Application<br/>use-case services, DTOs,<br/>validators, interfaces"] --> Domain
    Domain["IIPL.Domain<br/>entities, enums,<br/>domain services (calculators)"] --> Shared
    App --> Shared
    Shared["IIPL.Shared<br/>Result, Error, paging,<br/>time zone helpers"]
```

Rules (enforced by `IIPL.ArchitectureTests`):
- Domain depends only on Shared.
- Application depends on Domain and Shared (and EF Core abstractions for `IApplicationDbContext`, a deliberate pragmatic choice to avoid a repository layer over EF Core).
- Infrastructure implements Application interfaces.
- Web and API are composition roots; they reference Infrastructure only for DI registration.

## 3. Modules (bounded contexts) in R1

| Module | Domain folder | Application services | Main tables (schema) |
|---|---|---|---|
| Identity & Access | — (Identity types live in Infrastructure) | `IIdentityService`, `IPermissionService`, `IAuthTokenService` | `identity.*` |
| Organization | `Organization/` | `OrganizationService`, `EmployeeService`, `OfficeLocationService` | `org.*` |
| Scheduling | `Scheduling/` | `ShiftService` | `sched.*` |
| Attendance | `Attendance/` | `AttendanceService`, `DailyAttendanceProcessor` | `att.*` |
| Field | `Field/` | `FieldService` | `field.*` |
| Dashboard / Reporting | — (read models) | `DashboardService` | reads `org`, `att`, `field` |
| Audit | `Audit/` | `IAuditService` | `audit.*` |

Cross-module rule: a module's service may read another module's tables through `IApplicationDbContext` for read-only lookups (pragmatic in a monolith) but must not write them.

## 4. Key design patterns
| Pattern | Where | Why |
|---|---|---|
| Clean Architecture | Solution structure | Testability, separation |
| Application services (not MediatR) | Application layer | Fewer abstractions, no commercial licence |
| Result pattern (`Result<T>`, `Error`) | Application → controllers | Expected failures without exceptions |
| Domain service (pure functions) | `AttendanceCalculator`, `GeoCalculator`, `RiskEvaluator` | Deterministic, unit-testable rules |
| Append-only event log | `AttendanceEvent` | Preserve original history |
| Derived read model | `AttendanceRecord` | Fast daily queries; recomputable |
| Policy-based authorization | `PermissionPolicyProvider` + handler | Configurable permissions without code changes |
| Interceptor | `AuditableEntityInterceptor` | Automatic audit columns |
| Global query filter | soft delete | Hide deleted rows |
| Options pattern | `AttendanceOptions`, `JwtOptions` | Typed config |
| Hosted service | `DailyAttendanceCloseJob` | End-of-day processing without extra infrastructure |

## 5. Attendance design

### 5.1 Check-in sequence
```mermaid
sequenceDiagram
    actor E as Employee (browser)
    participant UI as Employee dashboard JS
    participant C as AttendanceController (Web/API)
    participant S as AttendanceService
    participant G as GeoCalculator / RiskEvaluator
    participant DB as SQL Server
    participant H as SignalR AttendanceHub
    E->>UI: Click "Check in"
    UI->>UI: navigator.geolocation.getCurrentPosition(highAccuracy, 20s)
    UI->>C: POST check-in {lat, lng, accuracy, clientTime, deviceRef, idempotencyKey}
    C->>S: CheckInAsync(command) (current user from auth)
    S->>DB: load employee, office, shift, policy, open session, last event
    S->>G: distance, geofence status, risk flags
    alt outside geofence and policy = Reject
        S-->>C: Result.Failure(Attendance.OutsideGeofence)
    else accepted
        S->>DB: INSERT AttendanceEvent + UPSERT AttendanceRecord (one transaction)
        S-->>C: Result.Success(CheckInResult)
        C->>H: broadcast AttendanceChanged (scoped groups)
    end
    C-->>UI: 200 / 4xx ProblemDetails
```

- Server time from `TimeProvider` (UTC). Client time stored as `ClientTimeUtc` only.
- Idempotency: unique index on `(EmployeeId, IdempotencyKey)`; a replay returns the original result.
- Duplicate protection: the service refuses a second check-in while a session is open (`Attendance.AlreadyCheckedIn`, HTTP 409). The database backs this with a filtered unique index `UX_AttendanceRecords_OneOpenSession` on `AttendanceRecords(EmployeeId) WHERE OpenSessionStartUtc IS NOT NULL AND IsClosed = 0`, plus `RowVersion` concurrency on the record. Client retries are made safe by a per-employee unique `IdempotencyKey` on `AttendanceEvents`: a repeated key returns the original result.
- Attendance date = IST calendar date of the server time.

### 5.2 Status calculation (`AttendanceCalculator`)
Input: shift, IST date, ordered events of that day, whether day is a weekly off, whether day is closed. Output: first in, last out, worked/break/late/early/overtime minutes, status.

Rules (SRS FR-130–FR-141):
- Pair check-in/check-out events in order → intervals. Worked = Σ intervals.
- If total span > 5 h, deduct shift break allowance (R1 until break module).
- Late if first in > start + grace; late minutes = first in − start.
- Early leave if last out < end; early minutes = end − last out.
- Status precedence after check-out: Half Day (worked < threshold) → Late → Present. While checked in: Late or Present. Field method with no office event → Field Duty.
- End-of-day close: open session → Incomplete Attendance; no events on working day → Absent; weekly off without events → Weekly Off.

### 5.3 Geofence and risk
- Haversine distance on WGS-84 mean radius 6,371,008.8 m.
- Inside if distance ≤ radius; accuracy above threshold → `LowAccuracy` flag.
- Risk flags (bit flags): `LowAccuracy`, `OutsideGeofence`, `ImplausibleSpeed` (>150 km/h from previous located event), `DeviceChanged`, `ClockSkew` (|client−server| > 5 min), `NoLocation`.
- Flags are indicators; they never block on their own except policy-driven outside-geofence rejection.

## 6. Authentication architecture
| Client | Scheme | Details |
|---|---|---|
| Web (MVC) | Identity application cookie | HttpOnly, Secure, SameSite=Strict, 8 h sliding; antiforgery on POST |
| API | JWT bearer | 15-min access token (HS256, key from secrets), refresh token 14 days, rotation + reuse detection by token family; tokens stored SHA-256 hashed |

Lockout: 5 attempts → 15 min. Password policy per FR-003. Inactive/exited users blocked by a `UserStatusValidator` on sign-in and on each refresh.

## 7. Authorization architecture
- Permissions are string constants (`Permissions.Attendance.ViewAll`, …) seeded into `identity.Permissions` and assigned to roles in `identity.RolePermissions`.
- `[HasPermission(Permissions.X)]` attribute → policy `perm:X` → `PermissionAuthorizationHandler` checks `IPermissionService.GetPermissionsAsync(userId)` (memory-cached 60 s, invalidated on role/permission change) so changes apply on the next request.
- Data scope: `IDataScopeService` resolves Organization / Department / Team / Self from permissions and returns an employee-id filter used by every query that returns other employees' data.
- Location visibility: viewing another employee's coordinates requires `Location.View*` permission and writes a `LocationAccess` audit entry.

## 8. Real-time architecture
- `AttendanceHub` (SignalR) in Web; authorized users join groups: `org`, `dept:{id}`, `team:{managerEmployeeId}`.
- After a successful check-in/out or field event, the app publishes an `AttendanceChanged` message to `org`, the employee's `dept` and their manager's `team` group.
- Clients refresh KPIs and update the live table; automatic reconnect with back-off.
- Scale-out (planned): Redis backplane.

## 9. Geolocation architecture (browser)
- `navigator.geolocation.getCurrentPosition` with `enableHighAccuracy: true, timeout: 20000, maximumAge: 0` at the moment of check-in/out only (R1).
- Permission state shown using the Permissions API where supported.
- Privacy notice acknowledgement required before first capture (`LocationConsent`).
- Device reference: random UUID kept in `localStorage`, sent with requests, stored SHA-256 hashed.
- Continuous tracking with `watchPosition` and tracking sessions is **planned (R2)**; browsers stop executing when closed or suspended, so background tracking requires a future native app.

## 10. Data design summary
See `docs/07-ERD` and `docs/09-Database` for the implemented schema. Highlights:
- Schemas: `identity`, `org`, `sched`, `att`, `field`, `audit`.
- Audit columns and soft delete on mutable entities; `rowversion` concurrency.
- UTC `datetime2(3)`; coordinates `decimal(9,6)`.

## 11. Error handling and logging
- Expected failures: `Result` → `ProblemDetails` (400/403/404/409/422) with an error code.
- Unexpected: global exception handler → 500 ProblemDetails with `traceId`; details only in logs.
- Serilog: console + rolling file `logs/iipl-.log`, enriched with `TraceId`, `UserId`, request path.
- Health checks: `/health` (app + SQL Server).

## 12. Background processing
- `DailyAttendanceCloseJob` (hosted service) runs shortly after 23:59 IST and on startup for missed days: closes open sessions as Incomplete, marks Absent / Weekly Off.
- Hangfire is **planned** for R2 when more recurring jobs (reminders, retention purge, imports) exist.

## 13. Integration architecture (planned)
- Biometric: file import (CSV/Excel) → staging → mapping → `BiometricPunch` events → reconciliation report (R3).
- Email: SMTP via `IEmailSender` (R2).
- Mobile app: uses the same REST API with JWT.

## 14. Deployment architecture
```mermaid
flowchart LR
    U[Users' browsers] -- HTTPS --> IIS
    subgraph Server[Windows Server]
      IIS[IIS + ASP.NET Core Module] --> WEB[IIPL.Web]
      IIS --> APIH[IIPL.API]
      WEB --> SQL[(SQL Server<br/>IIPLAttendanceMonitoring)]
      APIH --> SQL
    end
```
Development: Visual Studio 2026, LocalDB `(localdb)\MSSQLLocalDB`, Kestrel HTTPS dev certificate.
