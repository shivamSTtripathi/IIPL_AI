# IIPL – Leave, Holiday & Birthday Management
## Phase 1: Existing Project Analysis & Database Design

**Date:** 16 December 2026 · **Branch inspected:** `phase2-projects` (HEAD `bd00177`) · **Status:** Analysis only. No implementation code was written and no existing file was changed.

---

## 0. Summary

The module fits cleanly into the existing Clean Architecture. It becomes a new **`leave` schema** (already reserved for "Release 2" in the original Step 1 design), plus one new nullable column, **`org.Employees.DateOfBirth`**. Everything else in the existing database stays as it is.

Five things in the current app shape the design. Each is explained in Section 8.

1. **There is no notification system yet.** The app has SignalR (live attendance, Teams chat) and toast messages, but no notification table or bell. A small in-app notification store is proposed (schema `notify`).
2. **The Super Administrator login has no employee record** (`identity.Users` row with no `org.Employees` link). Approvals must therefore be recorded against the **user id**, with the employee id optional.
3. **Attendance already has `OnLeave` and `Holiday` statuses, but nothing sets them.** The nightly close job marks a day with no punches as *Absent*. Linking approved leave and holidays into attendance would change existing attendance behaviour, so it is kept out of scope until you approve it separately.
4. **Approval routing must be permission-driven**, not role-name driven. The app grants rights through `identity.Permissions`/`RolePermissions`, editable in *Roles & permissions*. "Employee → HR" and "HR → Super Admin" are expressed as two approval permissions.
5. **Full date of birth must stay private.** Department Managers, Team Leaders, the MD and Administrators can open employee profiles today (`Employees.View`). The birth date will only be shown to `Employees.Manage` holders (HR, Super Admin, Administrator) and to the employee themself.

---

## 1. Architecture analysis

### 1.1 Solution layout (`IIPL.AttendanceMonitoring.slnx`, .NET 10)

| Project | Role | Conventions the leave module will follow |
|---|---|---|
| `IIPL.Shared` | `Result`/`Error`, paging, `IndiaTime` (Asia/Kolkata) | All dates are evaluated in IST through `IndiaTime`. Timestamps are stored in UTC. |
| `IIPL.Domain` | Entities with private setters and behaviour methods; `AuditableEntity` (audit columns, soft delete, `RowVersion`); `Guard`; `DomainException` | Leave entities live in `Domain/Leave/`. Status changes are domain methods (`Approve`, `Reject`, `Cancel`). Architecture tests forbid public setters. |
| `IIPL.Application` | Feature folders with a sealed `*Service` and `I*Service`, DTO records, FluentValidation validators, `IApplicationDbContext` (EF DbSets act as repositories; there is no extra repository layer) | New `Application/Leave/` and `Application/Notifications/`. No business logic in controllers. |
| `IIPL.Infrastructure` | `AppDbContext`, one `IEntityTypeConfiguration` file per feature, `AuditableEntityInterceptor`, `DbSeeder` (idempotent), background jobs (`DailyAttendanceCloseJob` as a `BackgroundService`), file storage, ClosedXML exporter | `LeaveConfigurations.cs`, one migration, `LocalLeaveFileStorage`, `BirthdayGreetingJob`, leave seeding inside `DbSeeder`. |
| `IIPL.Web` | MVC and Razor views, `[HasPermission(...)]` on controllers, JSON endpoints under `/web-api/...`, SignalR hubs, vanilla JS per page (`wwwroot/js/pages/*.js`), per-feature CSS (`projects.css`, `teams.css`) | `leave.css` and `leave-*.js`. The calendar reuses the existing `.cal-grid` / `.cal-day` styles from the *My attendance* calendar. No new JS library is needed. |
| `IIPL.API` | JWT REST API (Employees, Attendance, Dashboard…) | Not extended in this module unless you ask. Its `EmployeeInput` contract stays backward compatible (see 3.3). |
| `tests/*` | Unit, Architecture (NetArchTest), Integration (WebApplicationFactory), Web smoke | Each phase adds tests. |

### 1.2 Database (LocalDB `IIPLAttendanceMonitoring`, inspected read-only)

Applied migrations: `InitialCreate`, `AddProjectWorkManagement`, `AddTeamsCommunication`. Schemas: `identity`, `org`, `sched`, `att`, `field`, `audit`, `proj`, `comm`.

Data today: 18 employees (all sample data, all with logins), 19 users, 13 roles, 45 permissions, 1 shift ("General Shift 10–6", weekly off = Sunday). The Super Administrator user has no employee record. The *HR Manager* role is held by IIPL-0002 and *Administrator* by IIPL-0003.

### 1.3 Building blocks that will be reused (not duplicated)

| Need | Existing piece reused |
|---|---|
| Employee, department, branch, manager | `org.Employees`, `org.Departments`, `org.Branches`. There is no new employee table. Leave rows reference `EmployeeId`. |
| Users and roles | ASP.NET Identity (`identity.Users`, `identity.Roles`, `identity.UserRoles`). `Employee.UserId` links the two. |
| Permissions | `Permissions.cs` (names and descriptions) → seeded into `identity.Permissions`. `SystemRoles.Defaults` gives the starting grants. `DbSeeder` grants **new** permissions once to existing roles whose defaults include them, so later admin edits are preserved. The Super Administrator always gets every permission. |
| Authorization | `[HasPermission]` attribute with `PermissionAuthorizationHandler` (DB-backed, cached 60 s); `UserContext.CanAsync` in views; `IDataScopeService` for record scoping. |
| Audit trail | `audit.AuditLogs` through `IAuditService.Add(...)` (saved in the same unit of work, secrets masked). The interceptor fills `CreatedBy/UpdatedBy`. |
| Concurrency | `RowVersion` on `AuditableEntity` (optimistic concurrency) and `ExecuteInTransactionAsync` (transaction with retry strategy). |
| Secure uploads | `FileSignatureValidator` (extension, size and magic-byte checks; blocks executables); `IMalwareScanner`; storage outside `wwwroot` under opaque GUID keys (pattern of `LocalChatFileStorage`). |
| Weekly off | `WeekDays` flags enum and `Shift.WeeklyOffDays` (default Sunday). |
| Time zone | `IndiaTime` (the organization's configured zone). |
| Excel/CSV export | `IExcelExporter` (ClosedXML) and `ReportTable`, as used by Project Reports. There is no PDF library in the project. |
| Live push | SignalR (`AttendanceHub`, `TeamsHub`) and `site.js` toasts. |
| Background jobs | `BackgroundService` pattern (`DailyAttendanceCloseJob`). |

---

## 2. Role mapping and approval routing

| Your term | Role in this app |
|---|---|
| Employee | *Employee* (and every other staff role: Developer, Sales Executive, …) |
| HR | *HR Manager* |
| Administrator | *Administrator* |
| Super Admin | *Super Administrator* |

**Routing rule (permission-driven):** when an application is submitted, the service checks the **applicant's** permissions.

| Applicant holds… | Route tier | Who can decide |
|---|---|---|
| neither approval permission (ordinary employee) | **Standard** | anyone with `Leave.ApproveStandard` (HR Manager, Super Administrator) |
| `Leave.ApproveStandard` (HR, or anyone later granted it) | **Escalated** | anyone with `Leave.ApproveEscalated` (Super Administrator) |

Hard rules, enforced in the domain and service layer and tested in Phase 4:

- **Nobody can decide their own application.** The approver's `UserId` must differ from the applicant's login.
- An HR applicant's leave can never be approved by HR, because only `ApproveEscalated` can decide Escalated applications.
- The tier is stored on the application at submit time, so a later permission change cannot strand or re-route it silently. Super Admin can re-route it with `Leave.Override`, and that action is audited.
- If the Super Administrator is ever given an employee record and applies for leave, the application is Escalated and needs a **different** `ApproveEscalated` holder (see open question Q10).

This uses the existing permission system. Because the rules are permissions, Super Admin can later change who approves in *Roles & permissions* without any code change. That is the "approval configuration" requested.

---

## 3. Date of Birth placement

### 3.1 Where

`org.Employees.DateOfBirth date NULL`, a new property `Employee.DateOfBirth` (`DateOnly?`) with a domain method `SetDateOfBirth(DateOnly?)`. It sits beside `DateOfJoining`. The column is nullable because the 18 existing employees have no DOB. A new table was not needed.

### 3.2 Validation

- The DOB must be in the past and after 01-01-1940.
- The employee must be at least 18 on the date of joining. This is configurable; it is open question Q14.
- DB check constraint: `DateOfBirth IS NULL OR DateOfBirth < DateOfJoining`.

### 3.3 Touch points (additive only)

| File | Change |
|---|---|
| `Domain/Organization/Employee.cs` | Property and setter method |
| `Infrastructure/.../OrganizationConfigurations.cs` | Column, check constraint, and an index on `(MONTH, DAY)`-friendly computed columns `BirthMonth`, `BirthDay` (persisted) for fast birthday lookup |
| `Application/Employees/EmployeeService.cs` | `EmployeeInput` gets a trailing optional `DateOfBirth = null`. The parameter is optional so existing API clients compile and send the same JSON, and an API update that omits it keeps the stored value. Also adds the validator rule, create/update handling, the `EmployeeDetailDto` field, and an audit entry. |
| `Web/Models/EmployeeFormModel.cs`, `Views/Employees/Edit.cshtml` | Date picker (`type="date"`) next to *Date of joining*, in the same grid |
| `Views/Employees/Details.cshtml` | Shown **only** with `Employees.Manage` |
| `Views/Account/Profile.cshtml` | The employee sees their own DOB (read-only) |

### 3.4 Birthday privacy

Every birthday query returns only `{EmployeeId, Name, Department, Month, Day}`, never the year or the full date. This rule sits in one place (`BirthdayService`) and has its own test.

**29 February birthdays** are celebrated on 28 February in non-leap years (open question Q15).

---

## 4. Proposed database design

### 4.1 Schema `leave`

All tables below are new. "Auditable" means they inherit `AuditableEntity` (CreatedAt/By, UpdatedAt/By, soft delete, RowVersion), exactly like existing master data.

| # | Table | Purpose | Key columns | Keys and constraints |
|---|---|---|---|---|
| 1 | **LeaveTypes** (auditable) | Configurable leave types | Code, Name, Description, ColorHex, DisplayOrder, IsActive, **IsPaid**, **TracksBalance** (false for Unpaid), **AllowHalfDay**, **ExcludeWeeklyOffs**, **ExcludeHolidays** (the sandwich rule, configured per type), **RequiresAttachment** + `AttachmentRequiredAfterDays`, **MaxBackdatedDays**, **MinNoticeDays**, MaxConsecutiveDays, AllowNegativeBalance | Unique `Code` and `Name` (not deleted) |
| 2 | **LeavePolicies** (auditable) | A named entitlement set | Name, Description, IsDefault, IsActive, ProrateForNewJoiners | One default (filtered unique) |
| 3 | **LeavePolicyEntitlements** (auditable) | Days per type per policy | PolicyId, LeaveTypeId, **AnnualDays** decimal(5,1), AccrualMethod (Upfront/Monthly), MaxCarryForwardDays | Unique (PolicyId, LeaveTypeId) |
| 4 | **EmployeeLeavePolicies** | Which policy applies to whom (employees without a row get the default) | EmployeeId, PolicyId, EffectiveFrom, EffectiveTo | FK `org.Employees`. No overlapping ranges (service check) |
| 5 | **LeaveBalances** | Running totals per employee, type and year | EmployeeId, LeaveTypeId, Year, Allocated, CarriedForward, Adjusted, Used, Pending, RowVersion. Remaining is computed and not stored. | Unique (EmployeeId, LeaveTypeId, Year); RowVersion |
| 6 | **LeaveBalanceTransactions** | **Append-only ledger.** Every change to a balance is one row. | BalanceId, TxnType (Allocation, CarryForward, Reserve, ReleaseReserve, Deduct, Restore, ManualCredit, ManualDebit, Expiry), Days (signed), LeaveApplicationId?, Remarks (required for manual), PerformedByUserId, OccurredAtUtc | **Filtered unique (LeaveApplicationId, TxnType)** so the same application cannot be deducted twice |
| 7 | **LeaveApplications** (auditable) | The request | **ApplicationNumber** (e.g. `LV-2026-000123`, from a SQL `SEQUENCE`), EmployeeId, LeaveTypeId, StartDate, StartSession (Full/FirstHalf/SecondHalf), EndDate, EndSession, CalendarDays, **ChargeableDays** decimal(5,1), Reason (1000), EmergencyContact, AdditionalRemarks, **Status** (Pending/Approved/Rejected/Cancelled), **RouteTier** (Standard/Escalated), SubmittedAtUtc, SubmittedByUserId (differs from the applicant when HR records leave on someone's behalf), DecidedByUserId, DecidedAtUtc, DecisionRemarks, CancelledByUserId, CancelledAtUtc, CancellationReason, RowVersion | Unique `ApplicationNumber`; check `EndDate >= StartDate`; index (Status, RouteTier), (EmployeeId, StartDate) |
| 8 | **LeaveApplicationDays** | One row per **half-day** covered by an application. This drives overlap prevention, the calendar, reports, and later attendance integration. | ApplicationId, EmployeeId, Date, Half (AM/PM), IsChargeable, NonChargeableReason (WeeklyOff/Holiday), IsActive | **Filtered unique (EmployeeId, Date, Half) WHERE IsActive = 1.** The database itself forbids overlapping pending or approved leave, including half-days. Rows are deactivated on reject or cancel. |
| 9 | **LeaveApprovalActions** | Append-only decision history | ApplicationId, Action (Submitted, Approved, Rejected, Cancelled, Overridden, Rerouted, AttachmentAdded), FromStatus, ToStatus, ActorUserId, ActorEmployeeId?, ActorDisplayName (snapshot), Remarks, OccurredAtUtc, IpAddress | Index (ApplicationId, OccurredAtUtc) |
| 10 | **LeaveAttachments** (auditable, soft delete) | Supporting documents | ApplicationId, OriginalFileName, **StorageKey** (opaque GUID path outside `wwwroot`), ContentType, SizeBytes, Sha256, ScanStatus, UploadedByUserId | Soft delete keeps the upload history |
| 11 | **Holidays** (auditable) | Company holiday list | **Date**, Name, Description, Category (National, Festival, Religious, Company, Regional), **IsOptional**, Year (persisted computed from Date) | Unique (Date, Name) not deleted; index Year |
| 12 | **HolidayScopes** | Optional applicability. A holiday with no rows applies to everyone. | HolidayId, BranchId?, DepartmentId? | FK `org.Branches` / `org.Departments` |
| 13 | **LeaveSettings** (single row, auditable) | Module configuration editable in *Leave Settings* | **OrganizationWeeklyOffDays** (`WeekDays` flags, default Sunday), **PendingReservesBalance** (bool), LeaveYearStartMonth (1 = Jan), MaxAttachmentSizeMb, AllowedAttachmentExtensions, ApplicationNumberPrefix, BirthdayGreetingsEnabled, UpcomingLeaveReminderDays | Check Id = 1 |
| 14 | **BirthdayGreetings** | One greeting per employee per year, which prevents duplicate notifications | EmployeeId, Year, CelebrationDate, QuoteIndex, CreatedAtUtc | **Unique (EmployeeId, Year)** |

### 4.2 Schema `notify` (new, because no notification system exists)

| Table | Purpose | Key columns | Constraints |
|---|---|---|---|
| **Notifications** | In-app notifications | Id (bigint), RecipientUserId (null = broadcast to all active users), Category (Leave, Holiday, Birthday), Title, Body, LinkUrl, CreatedAtUtc, ExpiresAtUtc, **DedupeKey** | **Unique DedupeKey** (e.g. `bday:2026:42`, `leave:LV-2026-000123:approved`) so a notification cannot be created twice |
| **NotificationReads** | Read state (works for broadcasts too) | NotificationId, UserId, ReadAtUtc | PK (NotificationId, UserId) |

Notification text never includes the leave **reason** or attachment names. Approvers see "Leave LV-2026-000123 from Rohan Das awaits your approval (21–23 Dec, 3 days)". Delivery goes through an `INotificationChannel` interface. In-app is always on. Email is an extension point with a no-op default, so the leave module never depends on an external service.

### 4.3 Entity relationships

```mermaid
erDiagram
    EMPLOYEES ||--o{ LEAVE_APPLICATIONS : applies
    EMPLOYEES ||--o{ LEAVE_BALANCES : holds
    EMPLOYEES ||--o| EMPLOYEE_LEAVE_POLICIES : "assigned (else default)"
    EMPLOYEES ||--o| BIRTHDAY_GREETINGS : "per year"
    USERS ||--o| EMPLOYEES : "login (Employee.UserId)"
    USERS ||--o{ LEAVE_APPROVAL_ACTIONS : "acts (ActorUserId)"
    DEPARTMENTS ||--o{ EMPLOYEES : contains
    LEAVE_TYPES ||--o{ LEAVE_APPLICATIONS : "of type"
    LEAVE_TYPES ||--o{ LEAVE_BALANCES : "per type"
    LEAVE_TYPES ||--o{ LEAVE_POLICY_ENTITLEMENTS : entitles
    LEAVE_POLICIES ||--o{ LEAVE_POLICY_ENTITLEMENTS : defines
    LEAVE_POLICIES ||--o{ EMPLOYEE_LEAVE_POLICIES : "applied via"
    LEAVE_BALANCES ||--o{ LEAVE_BALANCE_TRANSACTIONS : "ledger"
    LEAVE_APPLICATIONS ||--o{ LEAVE_APPLICATION_DAYS : covers
    LEAVE_APPLICATIONS ||--o{ LEAVE_APPROVAL_ACTIONS : history
    LEAVE_APPLICATIONS ||--o{ LEAVE_ATTACHMENTS : supports
    LEAVE_APPLICATIONS ||--o{ LEAVE_BALANCE_TRANSACTIONS : "reserves/deducts"
    HOLIDAYS ||--o{ HOLIDAY_SCOPES : "applies to"
    BRANCHES ||--o{ HOLIDAY_SCOPES : ""
    DEPARTMENTS ||--o{ HOLIDAY_SCOPES : ""
    USERS ||--o{ NOTIFICATIONS : receives
    NOTIFICATIONS ||--o{ NOTIFICATION_READS : "read by"
```

All foreign keys to `org`/`identity` use `DeleteBehavior.Restrict`, matching the existing configurations. Employees are never hard-deleted, so leave history is never orphaned.

### 4.4 Balance lifecycle (no duplicate deductions)

| Event | Ledger rows | Balance effect |
|---|---|---|
| Year allocation (lazy on first access, or HR "Allocate year") | Allocation (+n) | Allocated += n |
| Submit (if `PendingReservesBalance`) | Reserve (+d) | Pending += d |
| Approve | ReleaseReserve (−d) and Deduct (+d) | Pending −= d, Used += d |
| Reject / cancel while pending | ReleaseReserve (−d) | Pending −= d |
| Cancel after approval (HR/Super Admin) | Restore (−d) | Used −= d |
| Manual adjustment | ManualCredit/ManualDebit with **mandatory remarks** and audit log entry | Adjusted ± n |

Each decision runs in **one transaction**: status change, ledger rows, balance totals, day rows, approval action, audit log and notification. The `RowVersion` on the application and the balance makes a second concurrent approver fail with a clear "already decided" message. The unique ledger index is a second guard against double deduction.

Unpaid leave has `TracksBalance = false`. It never touches balances, and its days are counted from `LeaveApplicationDays` for the *Unpaid leaves* column.

### 4.5 Chargeable-day rules (no assumption that every date counts)

`LeaveDayCalculator` (a pure domain class, unit-tested) builds the half-day rows for the range. For each date it marks:

- **Weekly off:** a day in the employee's shift `WeeklyOffDays` (Sunday today) is non-chargeable when the type has `ExcludeWeeklyOffs`.
- **Holiday:** an applicable non-optional holiday is non-chargeable when the type has `ExcludeHolidays`.
- **Half-days:** handled with `FirstHalf`/`SecondHalf` sessions on the first and last day.

It then rejects the following:

- **Ranges that overlap** your other active applications. The DB unique index is the final guard.
- **Backdated starts** beyond `MaxBackdatedDays`.
- **Notice** shorter than `MinNoticeDays`.
- **Zero chargeable days**, for example a request covering only a Sunday.
- **Ranges that cross the leave-year boundary** (open question Q13).

`DateOnly` handles leap years natively, and 29 Feb 2028 is in the unit tests.

### 4.6 Monthly working days (calculated, never stored)

`WorkingDayCalculator` (domain, pure):

`Working days = days in month − weekly-off days − holidays that fall on a non-weekly-off day`.

It uses `LeaveSettings.OrganizationWeeklyOffDays` (Sunday by default) and non-optional company-wide holidays. Optional and branch-scoped holidays are reported separately. Adding a Saturday off later only means changing the setting. Location-specific calendars use `HolidayScopes`. The calculation is completely separate from attendance.

**Check against the supplied 2026 list.** All 11 weekdays were verified, and none falls on a Sunday:

| Month | Days | Sundays | Holidays | Working days |
|---|---:|---:|---:|---:|
| Jan | 31 | 4 | 1 | 26 |
| Feb | 28 | 4 | 0 | 24 |
| Mar | 31 | 5 | 3 | 23 |
| Apr | 30 | 4 | 0 | 26 |
| May | 31 | 5 | 0 | 26 |
| Jun | 30 | 4 | 0 | 26 |
| Jul | 31 | 4 | 0 | 27 |
| Aug | 31 | 5 | 2 | 24 |
| Sep | 30 | 4 | 0 | 26 |
| Oct | 31 | 4 | 2 | 25 |
| Nov | 30 | 5 | 2 | 23 |
| Dec | 31 | 4 | 1 | 26 |
| **2026** | **365** | **52** | **11** | **302** |

These are the expected values for the Phase 5 tests. Gandhi Jayanti is seeded as **02-Oct-2026 (Friday)**, not 2025. 21-Mar (Eid) and 15-Aug fall on Saturdays; they count as holidays because only Sunday is a weekly off.

### 4.7 Migration plan (one migration, all additive)

Proposed migration name: `AddLeaveHolidayBirthdayModule`.

1. `ALTER TABLE org.Employees ADD DateOfBirth date NULL` plus the check constraint and the persisted `BirthMonth`/`BirthDay` columns with an index. Existing rows stay NULL and nothing else in `org` changes.
2. `CREATE SCHEMA leave`, `CREATE SCHEMA notify`.
3. `CREATE SEQUENCE leave.LeaveApplicationNumbers`.
4. Create the 14 `leave` tables and 2 `notify` tables with the keys, indexes and filtered unique indexes above.

The migration drops nothing and renames nothing. Its `Down()` reverses it exactly.

Reference data is seeded by `DbSeeder` (idempotent, the same approach as permissions and shifts), not by `HasData`:

- The 7 leave types (Casual, Sick, Earned, Privilege, Emergency, Unpaid, Other)
- A default policy **with 0-day entitlements until you give the numbers** (Q1)
- Default `LeaveSettings`
- The 11 holidays for 2026
- The new permissions and their default role grants

The holidays are real company data, so they are seeded in every environment, not only as sample data.

---

## 5. Permission matrix

New permission group **`Leave`** in `Permissions.cs`. Default grants go through `SystemRoles.Defaults`, and Super Admin can change them afterwards in *Roles & permissions*.

| Permission | What it allows | Super Admin | HR Manager | Administrator | Managing Director | Dept Manager / Team Leader | All other staff roles | Reporting Viewer |
|---|---|:-:|:-:|:-:|:-:|:-:|:-:|:-:|
| `Leave.Apply` | Apply for, view and cancel own pending leave; own balance and history | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | — |
| `Leave.ViewCalendar` | Leave calendar, holiday list, working-days calendar, birthday calendar | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |
| `Leave.ViewAll` | All employees' applications, history and balances | ✅ | ✅ | — | ✅ (view) | — | — | — |
| `Leave.ApproveStandard` | Decide **Standard**-tier applications (employees) | ✅ | ✅ | — | — | — | — | — |
| `Leave.ApproveEscalated` | Decide **Escalated**-tier applications (HR and other approvers) | ✅ | — | — | — | — | — | — |
| `Leave.Override` | Reverse a decision, cancel approved leave, re-route (audited) | ✅ | — | — | — | — | — | — |
| `Leave.CancelApproved` | Cancel approved leave with remarks (balance restored) | ✅ | ✅ | — | — | — | — | — |
| `Leave.RecordOnBehalf` | Record leave for an employee (e.g. sick, backdated) | ✅ | ✅ | — | — | — | — | — |
| `Leave.ViewAttachments` | Open other employees' supporting documents (audited) | ✅ | ✅ | — | — | — | — | — |
| `Leave.ManageBalances` | Allocate and adjust balances (remarks mandatory) | ✅ | ✅ | — | — | — | — | — |
| `Leave.ManageTypes` | Leave types, policies, entitlements, leave settings | ✅ | ✅ | — | — | — | — | — |
| `Leave.ManageHolidays` | Add, edit and delete holidays | ✅ | ✅ | — | — | — | — | — |
| `Leave.ViewReports` | Leave reports and Excel/CSV export | ✅ | ✅ | — | ✅ | — | — | — |

Notes:

- **Administrator** gets only self-service by default, as you asked. Super Admin can grant more in *Roles & permissions*.
- **Self-approval is blocked in code** regardless of permissions.
- The **Managing Director** row is a suggestion (view and reports, no approval). Change it if IIPL wants otherwise (Q11).
- Super Admin automatically holds every permission (existing seeder behaviour).

**Record-level scoping:** without `Leave.ViewAll`, every query is limited to the caller's own employee id. Attachments are streamed only through an authorized controller action (owner, `Leave.ViewAttachments`, or the current approver), with `Content-Disposition: attachment` and `X-Content-Type-Options: nosniff`. There is never a public URL, and each view or download writes an audit entry.

---

## 6. UI and navigation integration (existing design kept)

A new **Leave** group in the sidebar of `_Layout.cshtml`, using the same `nav-label`/`nav-item` markup and lucide icons as the Projects group. Each item is shown only when the user has its permission.

| Menu item | Permission | Page |
|---|---|---|
| My Leave Dashboard | `Leave.Apply` | Balances (allocated, used, pending, remaining, unpaid), recent applications, upcoming holidays, today's birthdays |
| Apply for Leave | `Leave.Apply` | Interactive month calendar; click or drag to select a range; side form; live chargeable-day count |
| My Leave History | `Leave.Apply` | Table with status pills and cancel for pending |
| Leave Calendar | `Leave.ViewCalendar` | Unified calendar with toggle filters (holidays, Sundays, birthdays, approved, pending) |
| Holiday List | `Leave.ViewCalendar` | Year selector; Add/Edit/Delete only with `Leave.ManageHolidays` |
| Working Days Calendar | `Leave.ViewCalendar` | 12-month table and month view |
| Birthday Calendar | `Leave.ViewCalendar` | Month view: "🎂 Birthday – Name" |
| Leave Approval | `ApproveStandard` or `ApproveEscalated` | Summary cards, filterable table, approve/reject modal with remarks, history drawer |
| Leave Reports | `Leave.ViewReports` | 10 reports with filters and Excel/CSV export (existing exporter) |
| Leave Settings | `Leave.ManageTypes` / `ManageBalances` | Types, policies and entitlements, balances and adjustments, settings |

Styling reuses `.panel`, `.table`, pills, `.btn`, Bootstrap modals, toasts and `.cal-grid`/`.cal-day`. New rules go in a separate `leave.css`, following the precedent of `projects.css` and `teams.css`, so `site.css` is not touched.

**PDF:** the project has no PDF library. Reports get Excel and CSV, consistent with Project Reports, plus a print-friendly layout so users can "Print → Save as PDF". A PDF library can be added later only if you want one.

**Birthday banner:** a small partial on *My attendance* and the *Live dashboard*, and on the leave dashboard. It shows "🎉 Happy Birthday, Name! …" with a quote, and supports several names on one day.

---

## 7. Files to create and modify

### 7.1 New files

**Domain** (`src/IIPL.Domain/Leave/`, `Notifications/`):
`LeaveEnums.cs`, `LeaveType.cs`, `LeavePolicy.cs`, `LeavePolicyEntitlement.cs`, `EmployeeLeavePolicy.cs`, `LeaveBalance.cs`, `LeaveBalanceTransaction.cs`, `LeaveApplication.cs`, `LeaveApplicationDay.cs`, `LeaveApprovalAction.cs`, `LeaveAttachment.cs`, `Holiday.cs`, `HolidayScope.cs`, `LeaveSettings.cs`, `BirthdayGreeting.cs`, `LeaveDayCalculator.cs`, `WorkingDayCalculator.cs`, `BirthdayCalendar.cs`; `Notifications/Notification.cs`, `NotificationRead.cs`

**Application** (`src/IIPL.Application/Leave/`, `Notifications/`):
`LeaveDtos.cs`, `LeaveErrors.cs`, `LeaveValidators.cs`, `LeaveRouting.cs`, `LeaveApplicationService.cs`, `LeaveApprovalService.cs`, `LeaveBalanceService.cs`, `LeaveConfigurationService.cs`, `HolidayService.cs`, `WorkingDaysService.cs`, `BirthdayService.cs`, `LeaveCalendarService.cs`, `LeaveReportService.cs`, `ILeaveFileStorage.cs`, `LeaveOptions.cs`; `Notifications/INotificationService.cs`, `NotificationService.cs`, `INotificationChannel.cs`, `INotificationPublisher.cs`

**Infrastructure:**
`Persistence/Configurations/LeaveConfigurations.cs`, `NotificationConfigurations.cs`; `Persistence/Migrations/<ts>_AddLeaveHolidayBirthdayModule.cs` (+ Designer, snapshot update); `Leave/LocalLeaveFileStorage.cs`; `Jobs/BirthdayGreetingJob.cs`, `Jobs/UpcomingLeaveReminderJob.cs`; `Notifications/NoOpEmailChannel.cs`

**Web:**
- Controllers: `LeaveController.cs`, `LeaveApprovalsController.cs`, `HolidaysController.cs`, `WorkingDaysController.cs`, `BirthdaysController.cs`, `LeaveReportsController.cs`, `LeaveSettingsController.cs`, `Api/LeaveApiController.cs`, `Api/NotificationsApiController.cs`
- Hub: `Hubs/NotificationHub.cs`
- Models: `Models/LeaveFormModels.cs`
- Views: `Views/Leave/*`, `Views/LeaveApprovals/*`, `Views/Holidays/*`, `Views/WorkingDays/*`, `Views/Birthdays/*`, `Views/LeaveReports/*`, `Views/LeaveSettings/*`, `Views/Shared/_BirthdayBanner.cshtml`, `_LeaveStatusPill.cshtml`
- Static assets: `wwwroot/css/leave.css`; `wwwroot/js/pages/leave-calendar.js`, `leave-apply.js`, `leave-approvals.js`, `notifications.js`

**Tests:**
- `tests/IIPL.UnitTests/Leave/` (day calculator, working days, routing, balance ledger, birthday rules)
- `tests/IIPL.IntegrationTests/LeaveFlowTests.cs`
- `tests/IIPL.Web.Tests/LeaveTests.cs`

### 7.2 Existing files to modify (additive edits only)

| File | Edit |
|---|---|
| `Domain/Organization/Employee.cs` | `DateOfBirth` and `SetDateOfBirth` |
| `Infrastructure/Persistence/Configurations/OrganizationConfigurations.cs` | DOB column, constraint, index |
| `Infrastructure/Persistence/AppDbContext.cs` | New DbSets; `Schemas.Leave`, `Schemas.Notifications` |
| `Application/Abstractions/IApplicationDbContext.cs` | New DbSets |
| `Application/Authorization/Permissions.cs` | `Leave` group and descriptions |
| `Application/Authorization/SystemRoles.cs` | Default leave grants per role |
| `Application/Employees/EmployeeService.cs` | DOB in input, DTO, validator, create/update, audit |
| `Application/DependencyInjection.cs`, `Infrastructure/DependencyInjection.cs` | Service, job and storage registrations |
| `Infrastructure/Seeding/DbSeeder.cs` | Call the leave reference-data seeding |
| `Web/Models/EmployeeFormModel.cs` | DOB field |
| `Web/Views/Employees/Edit.cshtml`, `Details.cshtml` | Date picker; DOB visible only with `Employees.Manage` |
| `Web/Views/Account/Profile.cshtml` | Own DOB (read-only) |
| `Web/Views/Shared/_Layout.cshtml` | Leave nav group; notification bell in the top bar (Q8) |
| `Web/Views/Dashboard/Me.cshtml`, `Management.cshtml` | One line each: `<partial name="_BirthdayBanner" />` |
| `Web/Program.cs` | Map `NotificationHub`; upload size and rate-limit policy for leave attachments |
| `Web/appsettings.json` | `Leave` section (storage path, default size limit) |

Untouched: attendance, field, projects, Teams, roles UI, the API project (its contract stays compatible), and your uncommitted edits in `ProjectReports/Report.cshtml` and `WebSmokeTests.cs`.

---

## 8. Conflicts and risks found (explained before any change)

| # | Finding | Impact | Proposal |
|---|---|---|---|
| C1 | **No notification system exists.** | "Integrate with the existing notification system" is not possible as written. | Add the minimal `notify` store and a bell icon in the top bar, styled like the existing icon buttons (Q8). |
| C2 | **The Super Administrator has no employee record.** | Super Admin cannot *apply* for leave and has no department. Approvals still work. | Store `ActorUserId`; treat Super Admin as approver-only unless you link them to an employee (Q10). |
| C3 | **The attendance close job marks leave days and holidays as Absent** (`OnLeave`/`Holiday` statuses exist but are unused). | After leave goes live, reports and dashboards will still show approved-leave days as *Absent* until attendance is linked. | Keep this out of the 8 phases, as you asked ("do not change existing functionality"). Offer it as an optional, separately approved step that sets `OnLeave`/`Holiday` in the close job (Q9). |
| C4 | `Employees.View` is held by MD, Admin, Dept Managers and Team Leaders. | They would see full DOB on employee details. | Show DOB only with `Employees.Manage` (HR, Super Admin, Admin) and to the employee themself. |
| C5 | `EmployeeInput` is a positional record shared by Web and the JWT API. | A new required parameter would break API clients. | Add it as a trailing optional parameter; an API update that omits it keeps the stored DOB. |
| C6 | "Earned Leave" and "Privilege Leave" are usually the same leave in Indian policy. | Possible double entitlement. | Seed both as requested (fully configurable); HR can deactivate one (Q12). |
| C7 | Uncommitted user edits on `phase2-projects`. | Phase 2 commits could mix with your work. | Do Phase 2 on a new branch `feature/leave-management` from the current HEAD, never staging your two edited files. Commit only if you ask. |
| C8 | Only Sunday is a weekly off; 21-Mar and 15-Aug-2026 are Saturdays. | Both count as holidays (non-working). | As specified; the setting allows a Saturday off later. |

---

## 9. Decisions needed (recommended default in **bold**)

If you approve Phase 2 without comments, the bold defaults are used.

| # | Question | Recommended default |
|---|---|---|
| Q1 | Annual entitlement per leave type (CL/SL/EL/PL/Emergency), carry-forward cap, accrual | **Seed 0 days. HR enters the real numbers in Leave Settings.** Or send the numbers and I seed them. |
| Q2 | Do pending applications reserve balance? | **Yes** (prevents over-booking) |
| Q3 | Do Sundays and holidays inside a leave range count as leave (sandwich rule)? | **No, for all types** (configurable per type) |
| Q4 | Half-day leave? | **Yes** (first or second half) |
| Q5 | Backdated applications | **Sick and Emergency up to 7 days back; others not allowed.** HR can always record on behalf. |
| Q6 | Who can cancel approved leave? | **Employees cancel only their own pending leave. HR and Super Admin cancel approved leave with remarks** (balance restored). |
| Q7 | Should employees see colleagues' approved leave on the calendar? | **No: own leave only.** HR and Super Admin see everyone. |
| Q8 | Notification bell in the top bar (small additive UI element) | **Yes** |
| Q9 | Link approved leave and holidays into attendance (OnLeave/Holiday) | **Not now**: separate optional step after Phase 8 |
| Q10 | Super Admin's own leave | **Super Admin is approver-only.** If they get an employee record, another Super Admin must approve. |
| Q11 | Managing Director, Department Managers and Team Leaders | **MD: view all and reports. Managers: no leave rights beyond self-service** (can be granted later) |
| Q12 | Earned vs Privilege Leave | **Keep both active;** HR may deactivate one |
| Q13 | Leave year | **Calendar year (Jan–Dec)**, matching the holiday list. Applications crossing 31 Dec are split. |
| Q14 | Minimum age at joining | **18** |
| Q15 | 29 Feb birthdays in non-leap years | **Celebrate on 28 Feb** |
| Q16 | Attachments | **PDF, JPG, JPEG, PNG; 5 MB max** (configurable) |

---

## 10. Baseline before any change

`dotnet build` and all four test projects were run on the untouched branch. These results are the regression baseline for later phases.

| Check | Result |
|---|---|
| Build (whole solution) | ✅ 0 warnings, 0 errors |
| Unit tests | ✅ 114 / 114 |
| Architecture tests | ✅ 5 / 5 |
| Integration tests | ✅ 6 / 6 |
| Web tests | ⚠️ 115 / 116 |

**About the Web test failure:** the one failing test is `TeamsTests.Employees_can_chat_and_upload_while_outsiders_and_monitoring_are_blocked`, which fails with *"The logger is already frozen"* (Serilog). The failure already exists before any leave work, so it is not caused by this module. It happens because two test web hosts start Serilog in the same test process, and it showed up alongside the uncommitted changes in `WebSmokeTests.cs`. Fixing it is not part of the leave module. I can fix it separately if you want.

---

## 11. Next phase (awaiting your approval)

**Phase 2 – Database & backend foundation:**
- Domain entities and calculators
- The migration above
- Configurations, seeding, services and validators for types, policies, balances, applications, holidays and birthdays
- Unit and integration tests for relationships, overlap prevention, ledger idempotency and the working-day table above

There will be no UI in Phase 2 apart from the DOB field, which belongs to Phase 6 and is therefore held back as well. I will stop after Phase 2 with a migration explanation, the file list and the test results.
