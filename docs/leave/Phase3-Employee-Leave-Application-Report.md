# Phase 3: Employee leave application and calendar

Status: **complete and tested. Waiting for approval to start Phase 4 (HR and Super Admin approval screens).**

Branch `feature/leave-management`. All of this work is in commit `b41bec1` ("Updated task and leave management is in process"), which you made and pushed. The new report file itself is not committed.

## 1. What an employee can now do

| Screen | Address | What it does |
|---|---|---|
| My leave dashboard | `/Leave` | Shows the year's totals: allocated, used, pending, remaining and unpaid days. Each leave type gets a balance card with a used/pending bar. Below that come recent applications, upcoming approved leave, upcoming holidays, and a banner for today's birthdays. If HR has not yet set entitlements, a note says so. |
| Apply for leave | `/Leave/Apply` | See section 2. |
| My leave history | `/Leave/History` | Lists every application, filtered by status and year and split into pages. Each row shows the number, the type with its colour, the dates (including half days), the leave days, when it was applied, its status, and a paperclip if documents are attached. |
| Application details | `/Leave/Details/{id}` | Shows the full application and a day-by-day note of which days were not counted (weekly off or holiday) and why. It also shows the decision or cancellation, a history timeline, and the supporting documents. While the leave is still pending, the employee can add a document or withdraw the application. |
| Leave calendar | `/Leave/Calendar` | See section 3. |

**Sidebar:** a new "Leave management" group sits between Workspace and Projects. Each link appears only for users who hold the matching permission (`Leave.Apply` together with an employee profile, or `Leave.ViewCalendar`). The existing menu items, their order and their styling are unchanged.

## 2. Apply for leave

- **Interactive calendar.**
  - Opens on the current month, with previous/next buttons, month and year pickers, and a Today button.
  - Click once for a single day, or click a second day to choose a range.
  - Sundays and other weekly offs, holidays, birthdays, and your own approved, pending and rejected leave each have their own colour, explained in a legend.
  - Days before your joining date, and days already fully covered by your own pending or approved leave, are blocked.
  - Cells can be reached by keyboard (Enter or Space) and have screen-reader labels.
- **Form.**
  - Name, employee ID and department are filled in from your record and cannot be edited.
  - The leave type list comes from the database (the configurable types).
  - Start and end dates have full-day or half-day session choices, offered only for types that allow half days.
  - Also: reason, an optional document, emergency contact, and additional remarks.
- **Automatic count.** As you choose, the server works out:
  - the leave days, with weekly offs and holidays left out;
  - your balance before and after;
  - who will approve it (HR, or Super Admin when you are an approver yourself).

  Nothing is hard-coded: the count uses the same server code that later charges the balance. If your balance is not enough, a clear message appears and Submit stays disabled, unless the type allows a negative balance.
- **Submission.**
  - Each application gets a unique number such as `LV-2026-000001`, is saved as **Pending**, and is routed to the right approver.
  - The pending days are held from your balance.
  - A confirmation panel shows the number and links to the application.
- **Checked again on the server.** Overlapping dates, insufficient balance, dates before joining, notice rules and required documents are all re-checked on submit, whatever the browser sent.

## 3. Unified leave calendar

- Shows holidays, weekly offs, birthdays, and approved, pending and rejected leave on one calendar.
- **Filters:** checkboxes to show or hide each kind of entry.
- **Everyone's leave:** this switch appears only for users allowed to see other people's leave (HR, Super Admin, and anyone with view-all or approval permission). An ordinary employee sees only their own leave. The server enforces this rule, not just the screen.
- **Day panel:** clicking a day lists everything on it, with a shortcut to apply for that day.
- **Phones:** on narrow screens, entries shrink to coloured dots so the month still fits.

## 4. Supporting documents (security)

- **Allowed files:** extensions and size limit come from the leave settings (default PDF, JPG, JPEG, PNG up to 5 MB). Each file is checked by its real content signature, not just its name, using the app's existing `FileSignatureValidator`. It is then passed through the existing malware-scanner hook.
- **Storage:** files are saved outside `wwwroot` under `App_Data/LeaveUploads/yyyyMM/<random-id>.<ext>`, with a SHA-256 hash recorded and a guard against path tricks. There is no public link.
- **Who can open them:** only the applicant, or a user with the `Leave.ViewAttachments` permission (HR and Super Admin by default). When anyone other than the owner opens a document, that view is written to the audit log.
- **Downloads:** responses carry `no-store` and `nosniff`. Only PDF and images open in the browser; everything else downloads.
- **Limits:** at most 5 documents per application. Documents can be added only while the application is pending. Request size is capped.
- **Source control:** `App_Data/LeaveUploads/` is added to `.gitignore` so medical documents can never be committed.

Every form and API call uses the existing antiforgery token and permission checks. No authentication or authorization was bypassed.

## 5. Database

**No migration in Phase 3.** Everything uses the tables created in the Phase 2 migration (`20261216054817_AddLeaveHolidayBirthdayModule`), including `leave.LeaveAttachments`.

## 6. Files

**New**
- Application:
  - `Leave/LeaveAttachmentService.cs`: document rules, storage and access.
  - `Leave/LeaveCalendarService.cs`: calendar data.
- Infrastructure: `Leave/LocalLeaveFileStorage.cs`.
- Web controllers: `Controllers/LeaveController.cs` and `Controllers/Api/LeaveApiController.cs`.
- Web models and helpers: `Models/LeaveModels.cs` and `Infrastructure/LeaveFormat.cs`.
- Web views:
  - `Views/Leave/Index.cshtml`, `Apply.cshtml`, `History.cshtml`, `Details.cshtml` and `Calendar.cshtml`.
  - `Views/Shared/_LeaveStatusPill.cshtml`.
- Web assets: `wwwroot/css/leave.css` and `wwwroot/js/pages/leave-calendar.js`, `leave-apply.js` and `leave-calendar-page.js`.
- Tests: `tests/IIPL.Web.Tests/LeaveWebTests.cs`.

**Modified (additions only)**
- `src/IIPL.Application/Leave/LeaveApplicationService.cs`:
  - Submit now accepts an optional document.
  - Adds `GetApplicantAsync`.
- `LeaveErrors.cs` and `LeaveDtos.cs`: new error codes and the applicant DTO.
- `src/IIPL.Application/DependencyInjection.cs` and `src/IIPL.Infrastructure/DependencyInjection.cs`: new service registrations.
- `src/IIPL.Web/Views/Shared/_Layout.cshtml`: the Leave management sidebar group only.
- `.gitignore`: the leave uploads folder.

No existing controller, page, style, colour or behaviour was changed.

## 7. Tests

| Suite | Result | Before Phase 3 |
|---|---|---|
| Build | 0 warnings, 0 errors | same |
| Unit | 150 / 150 | 150 |
| Architecture | 5 / 5 | 5 |
| Integration | 9 / 9 | 9 |
| Web pages (`WebSmokeTests`, includes 8 new leave tests) | **123 / 123** | 115 |
| Web Teams (`TeamsTests`) | 0 / 1 | 0 / 1 (same failure) |

The 8 new web tests cover:
- all four pages rendering for an employee, with the menu;
- the auto-filled form, the leave types and the file types allowed;
- a Super Admin with no employee profile, who can see the calendar but cannot apply;
- the full flow:
  - live preview;
  - a fake "PDF" rejected by its content;
  - a real PDF accepted and the application set to Pending;
  - a repeat application on the same day refused as an overlap;
  - the application shown in history and on the calendar;
  - a colleague blocked from the application, its document and its calendar entry;
  - HR able to open the document and see it on the everyone view;
  - the applicant withdrawing the application, after which the day can be booked again;
- a signed-out request refused, and a request without the antiforgery token rejected.

**Browser check.** The app was run against a separate throw-away database (`IIPLAttendanceMonitoring_LeaveDemo`), so your dev data was not touched. As a sample employee I:
- applied for 21 to 23 December;
- saw the count of 3 days and the low-balance warning for Casual Leave;
- submitted Unpaid Leave and got `LV-2026-000001`;
- opened the details page;
- checked the calendar and dashboard.

All of it matched the existing dark theme and layout. You can drop that demo database whenever you like.

**Two existing test problems, not caused by this work (I checked both with the Phase 3 test file removed):**
1. When the whole web test project runs at once, its two test classes each start their own test server in parallel. The app's Serilog start-up logger can only start once per process, so one or both classes fail with "The logger is already frozen". It happened with and without the new leave tests (116 of 118 failing without them). Run each class on its own and they work. A fix (one shared test collection) belongs to the test setup, which I have not changed.
2. `TeamsTests` fails on its own because of a JSON conversion of `presenceStatus`, as it did before Phase 2.

## 8. Notes

- The Teams upload folder (`App_Data/TeamsUploads`) is **not** git-ignored, and an uploaded image is in the working folder. I did not change this because it belongs to the Teams feature. You may want to ignore it.
- Leave entitlements are still 0 days for every type until HR sets them (Phase 5 settings screens). Until then, employees can apply only for leave types that do not use a balance, such as Unpaid Leave.
- As agreed, leave and holidays are **not** linked into attendance "Absent" marking.

## 9. Next phases

- **Phase 4:** HR and Super Admin approval screens:
  - pending queue;
  - approve or reject with remarks;
  - escalation and the role combinations;
  - recording leave on someone's behalf.
- **Phase 5:** settings screens:
  - holiday management;
  - working days;
  - leave types, policies and entitlements.
- **Phase 6:** date of birth on the employee form, the birthday job, and the birthday page.
- **Phase 7:** notifications bell, reports and exports.
- **Phase 8:** end-to-end testing.
