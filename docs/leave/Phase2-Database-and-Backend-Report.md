# Phase 2: Database and Backend Foundation (Leave, Holidays, Birthdays)

**Branch:** `feature/leave-management` (from `bd00177`). Nothing is committed yet.
**Status:** Phase 2 is done and tested. Waiting for approval before Phase 3.
**Defaults used:** the 16 recommended defaults from the Phase 1 report, as approved.
**Left out on purpose:** linking leave and holidays into attendance "Absent". That change was not approved, so attendance behaves exactly as before.

---

## 1. What Phase 2 delivers

Phase 2 adds the database tables, business rules and backend services for the leave module. There are no screens yet; those come in Phase 3. Nothing existing was removed or changed in behaviour.

| Area | What now exists |
|---|---|
| Leave types | 7 seeded types: CL, SL, EL, PL, EML, UL (unpaid, no balance) and OTH. Each type has its own rules: paid or unpaid, half days, whether weekly offs and holidays are excluded, attachment rules, backdating, notice, maximum length and negative balance. Types are editable, not hard-coded. |
| Policies and entitlements | One "Standard Leave Policy" is seeded as the default, prorated for new joiners. Entitlements start at **0 days** because the real numbers are HR's decision; HR sets them in Phase 5. Accrual can be upfront or monthly, and results round down to half days. Carry-forward caps are supported. |
| Balances | Balances are kept per employee, per type and per year, with an append-only ledger. The ledger records allocation, carry-forward, reserve, release, deduct, restore and manual credit/debit. Pending leave holds its days, so the same balance cannot be booked twice. A unique index stops an application from ever being deducted twice. |
| Leave applications | Applications support full days, half days, and multi-day ranges that start after lunch or end before lunch. Each half day is stored as its own row. A filtered unique index makes **the database itself** refuse overlapping leave, including half days. Application numbers look like `LV-2026-000001` and come from a SQL sequence. |
| Approval workflow | HR approves employees' leave. Leave applied by HR, or by anyone who can approve, goes to the Super Admin. Nobody can decide their own application. A decision can be made only once; a stale or duplicate decision fails. Rejecting needs remarks. Cancelling approved leave restores the balance. The Super Admin can override a rejection or re-route a pending application. Every step is written to the application's history and to the audit log. |
| Holidays | The 11 holidays for 2026 are seeded. The weekday is always derived from the date. A holiday can be company-wide or limited to branches or departments. Optional holidays count as working days. |
| Working days | Working days = calendar days − weekly offs − holidays that fall on a working day. A holiday on a Sunday is counted once. Weekly offs are a setting (Sunday by default), so adding Saturdays later is a settings change. **2026 = 302 working days**, which matches the Phase 1 table. |
| Birthdays | `Employee.DateOfBirth` is optional and validated: it must be in the past, on or after 1940, and the employee must be at least 18 on the date of joining. People born on 29 Feb celebrate on 28 Feb in non-leap years. Greetings are created once per employee per year, and only the day and month are ever shown. |
| Notifications | This is the in-app notification store: per-user or broadcast messages, de-duplicated, with read tracking and expiry. The bell icon comes in Phase 7. |
| Permissions | 13 new permissions (`Leave.*`). HR Manager gets everything except escalated approval and override. Managing Director gets self-service plus view-all and reports. All other staff roles get self-service (apply and view calendar). Reporting Viewer gets the calendar. Super Administrator gets everything, as before. The existing seeder grants these once to existing roles; no existing grant was removed. |

---

## 2. Database migration: `20261216054817_AddLeaveHolidayBirthdayModule`

**Applied to:** the local development database `IIPLAttendanceMonitoring` on LocalDB.
**Backup taken first:** `local\backups\IIPLAttendanceMonitoring_before_leave_20261216.bak` (16.5 MB, git-ignored).
**Check:** `dotnet ef migrations has-pending-model-changes` reports "No changes", so the model and the migration match.

### What `Up` does (all additive)

1. **Creates two new schemas:** `leave` and `notify`. Existing schemas are untouched.
2. **Creates one sequence:** `leave.LeaveApplicationNumbers`. It supplies application numbers, which stay unique even when two people submit at the same moment.
3. **Adds 3 columns to `org.Employees`. Nothing existing is altered.**
   - `DateOfBirth date NULL`. It is nullable, so every existing employee row stays valid.
   - `BirthMonth` and `BirthDay`: computed, persisted columns derived from `DateOfBirth`, with index `IX_Employees_Birthday`. They make "birthdays this month" fast without a scan.
   - Check constraint `CK_Employees_DateOfBirth`: the value is NULL or on or after 1940-01-01. It passes for all existing rows because they are NULL.
4. **Creates 16 new tables:**

| Schema | Table | Purpose |
|---|---|---|
| leave | LeaveTypes | Leave types and their rules |
| leave | LeavePolicies | Named policies (one is the default) |
| leave | LeavePolicyEntitlements | Days per type per policy, accrual method and carry-forward cap |
| leave | EmployeeLeavePolicies | Which policy an employee is on, and from when |
| leave | LeaveBalances | Running totals per employee, type and year (with RowVersion) |
| leave | LeaveBalanceTransactions | Append-only ledger |
| leave | LeaveApplications | Requests and their status (soft delete, RowVersion) |
| leave | LeaveApplicationDays | One row per half day; enforces no overlap |
| leave | LeaveApprovalActions | Full history of each application |
| leave | LeaveAttachments | Attachment metadata (upload comes in Phase 3) |
| leave | Holidays | Company holidays |
| leave | HolidayScopes | Optional branch or department limits |
| leave | LeaveSettings | One settings row |
| leave | BirthdayGreetings | One row per employee per year, to prevent duplicates |
| notify | Notifications | In-app notifications |
| notify | NotificationReads | Who has read which notification |

5. **Creates 43 indexes.** The important ones:
   - `UX_LeaveApplicationDays_ActiveSlot`: unique on (EmployeeId, Date, Half) where the day is active. This is the overlap guard.
   - `UX_LeaveBalanceTransactions_ApplicationType`: unique on (application, type). It prevents double deduction.
   - `UX_LeavePolicies_SingleDefault`: allows only one default policy.

   Foreign keys to existing tables (Employees, Users, Branches, Departments) use **Restrict**, so nothing existing can be cascade-deleted by the leave module.

### What `Down` does

`Down` drops only what `Up` created: the 16 tables, the 3 Employee columns, their index and check constraint, the sequence and the 2 schemas. No existing data is affected.

### Seed data

Seed data is not part of the migration. A new `LeaveReferenceDataSeeder` runs at app start-up after the existing seeding steps. Each part is inserted **only when its table is empty**, so it never overwrites HR's later changes. It inserts:

- default settings;
- the 7 leave types;
- the default policy with 0-day entitlements;
- the 2026 holidays.

---

## 3. Files

### New files (all inside the project)

| Layer | Files |
|---|---|
| Domain | `src/IIPL.Domain/Leave/`: LeaveEnums, LeaveType, LeavePolicy, LeaveBalance, LeaveApplication, LeaveDayCalculator, WorkingDayCalculator, Holiday, LeaveSettings, Birthdays · `src/IIPL.Domain/Notifications/Notification.cs` |
| Application | `src/IIPL.Application/Leave/`: LeaveDtos, LeaveErrors, LeaveValidators, LeaveAccess, LeaveApplicationService, LeaveApprovalService, LeaveBalanceService, LeaveConfigurationService, HolidayService, BirthdayService · `src/IIPL.Application/Notifications/NotificationService.cs` |
| Infrastructure | `src/IIPL.Infrastructure/Leave/LeaveDirectory.cs` · `Persistence/Configurations/LeaveConfigurations.cs` · `Seeding/LeaveReferenceDataSeeder.cs` · the migration and its Designer file |
| Tests | `tests/IIPL.UnitTests/Leave/`: LeaveDayCalculatorTests, WorkingDayCalculatorTests, LeaveRulesTests · `tests/IIPL.IntegrationTests/LeaveFlowTests.cs` |
| Docs | `docs/leave/Phase2-Database-and-Backend-Report.md` (this file) |

### Modified existing files (additive only)

| File | Change |
|---|---|
| `src/IIPL.Domain/Organization/Employee.cs` | Added the optional `DateOfBirth` and the validated `SetDateOfBirth`. No existing member was changed. |
| `src/IIPL.Application/Authorization/Permissions.cs` | Added the `Leave` permission group and its descriptions. |
| `src/IIPL.Application/Authorization/SystemRoles.cs` | Appended leave permissions to role defaults. No existing grant was removed; the diff shows 12 role lines rewritten only to append. |
| `src/IIPL.Application/Abstractions/IApplicationDbContext.cs` | Added 16 DbSets. |
| `src/IIPL.Application/DependencyInjection.cs` | Registered the leave and notification services. |
| `src/IIPL.Infrastructure/Persistence/AppDbContext.cs` | Added 16 DbSets, the 2 schema names and the sequence. |
| `src/IIPL.Infrastructure/Persistence/Configurations/OrganizationConfigurations.cs` | Added the DOB check constraint, the computed birthday columns and their index on Employees. |
| `src/IIPL.Infrastructure/DependencyInjection.cs` | Added one line to register `LeaveDirectory`. |
| `src/IIPL.Infrastructure/Seeding/DbSeeder.cs` | Added one line to call the leave seeder. |
| `src/IIPL.Infrastructure/Persistence/Migrations/AppDbContextModelSnapshot.cs` | Regenerated by EF. |

Your own uncommitted edits (`ProjectReports/Report.cshtml` and `WebSmokeTests.cs`) were not touched.

---

## 4. Testing

| Suite | Before (Phase 1 baseline) | After Phase 2 |
|---|---|---|
| Build | 0 warnings, 0 errors | **0 warnings, 0 errors** (warnings are treated as errors) |
| Unit tests | 114 / 114 | **150 / 150** (36 new leave tests) |
| Architecture tests | 5 / 5 | **5 / 5** (private setters and layering still enforced) |
| Integration tests | 6 / 6 | **9 / 9** (3 new leave tests) |
| Web tests | 115 / 116 | **115 / 116**: the same pre-existing failure (see below) |

### What the new tests prove

**Unit tests (36):**

- Sundays and holidays are not charged; a holiday on a Sunday is counted once.
- Half days, after-lunch starts and before-lunch returns work, and invalid sessions are refused.
- 29 Feb 2028 is handled, and Saturday offs work by setting.
- The 2026 working days are 26, 24, 23, 26, 26, 26, 27, 24, 26, 25, 23, 26, which adds up to **302**.
- Applications:
  - self-approval is blocked;
  - an application can be decided only once;
  - rejecting needs remarks and frees the dates;
  - the override and cancel rules hold;
  - dates that are only Sundays or holidays cannot be applied for.
- Ledger totals are correct, and invalid ledger entries are refused.
- Proration for joiners works, monthly accrual rounds down to half days, and entitlements must be in whole or half days.
- Approver routing: HR's own leave goes to the Super Admin, and only the right tier can decide.
- The 29 Feb birthday rule works, and the quote stays the same for an employee within a year.
- Holiday scopes and weekdays are correct.
- The settings defaults and the `LV-2026-000001` number format are correct.
- Date of birth validation: no future dates, nothing before 1940, and the employee must be 18 or older on the date of joining.

**Integration tests (3), against a real throw-away SQL database:**

1. **Seeding:** the 7 types and 11 holidays exist, Gandhi Jayanti (2 Oct) is a Friday, and the working days total 302.
2. **Full approval flow:**
   - The employee previews and applies for 2 days. The balance shows 12 allocated, 2 pending and 10 remaining.
   - An overlapping half day is refused by the database.
   - The employee cannot approve their own leave, and a colleague cannot view it.
   - HR approves; a second approval and a late rejection both fail. The balance moves to 2 used and 10 remaining.
   - The ledger has exactly one reserve, one release and one deduction.
   - Rejection without remarks is refused. A real rejection gives the days back and frees the dates for a new half-day application.
   - HR's own leave is routed to the Super Admin. HR cannot approve it; the Super Admin can.
3. **Birthdays:** greetings are created once. Running it again creates nothing, and exactly one notification exists.

### Bug found and fixed by the tests

Application numbers failed on SQL Server. EF wraps raw queries in a sub-query, and SQL Server does not allow `NEXT VALUE FOR` there. `LeaveDirectory` now reads the sequence with a plain command on the same connection and transaction.

### Known pre-existing issue (not caused by Phase 2)

`TeamsTests.Employees_can_chat_and_upload_while_outsiders_and_monitoring_are_blocked` fails with Serilog's "The logger is already frozen". It failed the same way in the Phase 1 baseline, before any leave code existed. On one run the same start-up race hit the shared Web test host first, and all 116 Web tests failed instantly. An immediate re-run gave the usual 115/116. That is a flaky test-host setup in the existing test project, not a product bug. I left it alone because it is outside this module, but it can be fixed separately if you want.

---

## 5. Deferred to later phases (as planned)

| Item | Phase |
|---|---|
| Apply-leave, my-leave, approvals and calendar screens; attachment upload and checks | 3 |
| Leave types, policies, entitlements and settings screens (HR sets the real day counts here) | 5 |
| Date of birth on the employee form and service; daily birthday job; birthday page | 6 |
| Notification bell and leave reports | 7 |
| Linking leave and holidays into attendance "Absent" | **Not approved**, so not planned unless you ask |

---

## 6. Next step

Phase 3 builds the employee and HR screens on top of this backend: apply for leave with a live day count, my applications, the approval queue, the leave calendar, and attachment upload. It will follow the existing layout, sidebar, colours and theme exactly.

**Waiting for your approval to start Phase 3.**
