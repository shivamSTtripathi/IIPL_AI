# Phases 4, 5 and 6: approvals, settings and birthdays

Status: **complete and tested. Waiting for approval to start Phase 7 (notifications bell, reports and exports).**

Branch `feature/leave-management`. The work is not committed: everything listed below is uncommitted on top of `b41bec1`.

## Phase 4: HR and Super Admin approvals

| Screen | Address | What it does |
|---|---|---|
| Leave approvals | `/LeaveApprovals` | **Waiting for me** lists the pending applications this user may decide. **All applications** lists everything they may see. Filters: employee or number, department, leave type, status, and dates. The top shows totals for waiting, pending, approved, rejected and on leave today. |
| Review | `/LeaveApprovals/Details/{id}` | Shows the full application, the documents (opening one is audited), the history, and the employee's balance for that leave type. It also holds the decision forms. |
| Record leave for an employee | `/LeaveApprovals/Record` | HR records leave reported by phone or on paper, with a live day count, the balance effect and the approver. The application still goes through approval. Notice and back-dating limits do not apply. |

**Decisions available, each only to the people allowed:**
- Approve, or reject (a reason is required).
- Cancel approved leave (`Leave.CancelApproved`): the days go back to the balance.
- Override a rejection, Super Admin only (`Leave.Override`): the leave becomes approved.
- Change the approver of a pending application between HR and Super Admin (`Leave.Override`).

**Role combinations, enforced on the server, not only hidden on screen:**
- An ordinary employee's leave goes to **HR**.
- Leave of anyone who can approve (HR, or a person who holds both an approver role and an employee role) goes to the **Super Admin**.
- Nobody can decide their own application, even when they hold approval rights. (Test: HR applies, and HR's review page shows no Approve button, while the Super Admin's does.)
- People without approval rights cannot open the queue, a review page, or a decision.
- Each decision carries the application's version, so a second decision on an already-decided application, made by someone else or by a double click, is refused instead of being applied twice.

## Phase 5: holidays, working days and leave settings

| Screen | Address | Who | What it does |
|---|---|---|---|
| Holidays & working days | `/Holidays` | Everyone with the calendar can view. `Leave.ManageHolidays` can edit. | See below. |
| Leave settings | `/LeaveSettings` | `Leave.ManageTypes` | See below. |
| Leave balances | `/LeaveSettings/Balances` | `Leave.ManageBalances` | See below. |

**Holidays & working days**
- Yearly holiday list: date, day, name, category, optional flag, and who it applies to (everyone, one branch, or one department).
- Add, edit and delete holidays.
- Totals for the year: calendar days, weekly offs, holidays, non-working days and working days, plus a **month-by-month working days** table.
- All figures come from the database holiday list and the weekly-off setting. Nothing is hard-coded, and they change immediately when a holiday is added (tested).

**Leave settings**
- **Leave types:** add, edit, or turn a type on or off. Each type's rules are editable:
  - paid or unpaid, and whether it uses a balance;
  - half days;
  - whether weekly offs and holidays are left out of the count;
  - supporting document (always, or after N days);
  - notice period, back-dating limit and longest stretch;
  - whether a negative balance is allowed.
- **Policies and entitlements:**
  - days per year for each leave type, credited upfront or monthly, and how many days can be carried forward;
  - pro-rating for people who join mid-year;
  - a default policy;
  - an **Allocate balances** button. It is safe to repeat: balances are only topped up, and used days are kept.
- **General settings:** organisation weekly off, application number prefix, document size and types, the upcoming-leave reminder, whether pending leave holds days, and the birthday greetings on/off switch.

**Leave balances**
- Pick an employee and a year to see each balance type: allocated, carried forward, adjusted, used, pending and remaining.
- A full history of every change to a balance.
- A **manual correction** form (add or remove days). A reason is required, and the correction is audited.
- **Assign a policy** to an employee.

## Phase 6: birthdays

- **Date of birth on the employee form** (`/Employees/Edit`). It is optional, and the form says colleagues see only the day and month.
  - It is saved when an employee is created or edited.
  - Future dates and dates before 1940 are refused.
  - The audit log records only that the date changed, never the date itself.
- **Birthday page** (`/Leave/Birthdays`, for everyone with the calendar): today's greetings, the next 30 days, and the year ahead grouped by month. **The year of birth is never shown** (tested).
- **Daily birthday job** (`BirthdayGreetingJob`):
  - Runs shortly after midnight India time, and once at start-up in case the server was off.
  - Sends one greeting notification per person.
  - Safe to repeat: one greeting per employee per year.
  - It runs only where the existing attendance job runs, and it follows the "Send birthday greetings" setting.
- Birthdays also appear on the leave calendar and the dashboard banner, both from Phase 3.

## Sidebar

The "Leave management" group gains these entries, each shown only to people with the matching permission:
- Holidays & working days, and Birthdays;
- Leave approvals;
- Leave settings;
- Leave balances.

No existing menu item changed.

## Database

**No migration.** Everything uses the tables from the Phase 2 migration. Date of birth was already added there as a nullable column.

## Files

**New**
- Application: `Leave/LeaveLookupService.cs`. This provides the department, branch and employee lists for the HR screens, and only to users who work with other people's leave.
- Infrastructure: `Jobs/BirthdayGreetingJob.cs`.
- Web controllers: `LeaveApprovalsController.cs`, `LeaveSettingsController.cs` and `HolidaysController.cs`.
- Web views:
  - `Views/LeaveApprovals/Index`, `Details` and `Record`;
  - `Views/LeaveSettings/Index`, `Balances`, `_TypeForm` and `_PolicyForm`;
  - `Views/Holidays/Index` and `_HolidayForm`;
  - `Views/Leave/Birthdays`.
- Web script: `wwwroot/js/pages/leave-record.js`.
- Tests: `tests/IIPL.Web.Tests/LeaveAdminWebTests.cs`.

**Modified (additions only)**
- `src/IIPL.Application/Employees/EmployeeService.cs`:
  - Two optional fields at the end of `EmployeeInput`: `DateOfBirth` and `UpdateDateOfBirth`.
  - An optional `DateOfBirth` field on `EmployeeDetailDto`.
  - The service now takes `TimeProvider`.
  - Existing callers, including the API, keep working unchanged. The API never changes a date of birth because it doesn't send `UpdateDateOfBirth`.
- `src/IIPL.Web/Models/EmployeeFormModel.cs` and `Views/Employees/Edit.cshtml`: the date of birth field.
- `src/IIPL.Web/Controllers/LeaveController.cs`:
  - Adds the Birthdays action.
  - Uses the shared row-version helper, which moved to `LeaveFormat.cs`.
- `src/IIPL.Web/Controllers/Api/LeaveApiController.cs`: the preview endpoint for recording leave on someone's behalf.
- `src/IIPL.Web/Models/LeaveModels.cs`: new page models.
- `src/IIPL.Web/Views/Shared/_Layout.cshtml`: the new sidebar entries.
- `src/IIPL.Application/DependencyInjection.cs` and `src/IIPL.Infrastructure/DependencyInjection.cs`: registrations for the lookup service and the birthday job.

## Tests

| Suite | Result |
|---|---|
| Build | 0 warnings, 0 errors |
| Unit | 150 / 150 |
| Architecture | 5 / 5 |
| Integration | 9 / 9 |
| Web pages (`WebSmokeTests`, now with 16 more leave tests) | **139 / 139** |
| Web Teams (`TeamsTests`) | 0 / 1, the same existing `presenceStatus` failure as before |

The 16 new web tests cover:
- all seven HR screens rendering;
- employees refused on the four HR-only screens, with the HR menu items hidden from them;
- the decision flow:
  - a colleague's attempt to approve is refused;
  - HR approves;
  - a stale second decision is refused;
  - rejecting without a reason is refused;
  - rejecting with a reason works;
  - HR cancels approved leave, after which the dates can be booked again;
- HR recording leave for an employee;
- HR's own leave going to the Super Admin;
- holiday add and delete, with working days moving by one;
- employees seeing the holiday list without edit controls;
- a new policy with 10 days, assigned and allocated, showing 10 days;
- a manual correction of +1.5 giving 11.5, visible on the employee's own dashboard;
- the birthday page showing a colleague without the birth year;
- the employee form offering the date of birth.

The same caveat as Phase 3 applies: run the web test classes one at a time. Run all at once, the existing setup starts two test servers in parallel, and the logger refuses the second ("logger is already frozen").

**Browser check:** I used the demo database (`IIPLAttendanceMonitoring_LeaveDemo`) as the sample HR user.
- The approval queue showed Sanjay's application from Phase 3.
- Approving it showed the confirmation and the Approved status.
- The leave settings and holiday pages render in the existing theme.

## Notes and next steps

- Entitlements are still 0 days in the default policy. HR can now set them in **Leave settings → Policies & entitlements**, then press **Allocate balances**.
- Email or SMS delivery of notifications is not part of this work. Greetings and decisions create in-app notifications, which the Phase 7 bell will show.
- **Phase 7:** notifications bell, leave reports and exports.
- **Phase 8:** end-to-end testing.
