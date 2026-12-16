# Leave module: Phases 7 and 8 report

Branch: `feature/leave-management`. Nothing has been committed. All changes are additive.

## Phase 7: notifications bell and leave reports

### Notifications bell
- A bell now sits in the top bar, just left of the theme toggle. Its red badge shows the unread count, which refreshes every minute while the tab is visible.
- Opening the bell shows the latest 10 notifications. Clicking one marks it read and opens its link. Only links inside this site are followed.
- "Mark all read" is in the dropdown, and "See all notifications" opens the new `/Notifications` page. That page has All and Unread tabs, a mark-all-read button and an Open button on each item.
- Each person only ever sees their own notifications and the broadcasts sent to everyone. This is enforced by the existing `INotificationService`.
- Notification text never includes leave reasons or attachment names. An end-to-end test checks this.

### Leave reports
These need the `Leave.ViewReports` permission. Sidebar: Leave management → Leave reports.

| Report | Filters | What it shows |
|---|---|---|
| Leave register | Period, department, leave type, status | One row per application: dates and sessions, leave days, status, approver tier, applied and decided dates, decision remarks |
| Leave balances | Year, department, leave type | Allocated, carried forward, adjusted, total, used, pending and remaining days |
| Leave by department | Period, department, leave type | Approved and pending days, and the number of employees, per department and leave type |
| Holidays and working days | Year | The holiday list, plus working days per month and for the year |

- Every report can be viewed on screen or downloaded as Excel (.xlsx) or CSV.
- The downloads reuse the existing project-reports Excel writer and CSV format, so they carry the same company header and IST timestamp. The CSV also has the same formula-injection protection.
- All figures come from the database. Nothing is hard-coded. Working days come from the existing working-days service.
- Periods are limited to one year.

### Files
New:
- `src/IIPL.Application/Leave/LeaveReportService.cs`
- `src/IIPL.Web/Controllers/LeaveReportsController.cs`
- `src/IIPL.Web/Controllers/NotificationsController.cs`
- `src/IIPL.Web/Controllers/Api/NotificationsApiController.cs` (`web-api/notifications`)
- `src/IIPL.Web/Views/LeaveReports/Index.cshtml` and `Report.cshtml`
- `src/IIPL.Web/Views/Notifications/Index.cshtml`
- `src/IIPL.Web/wwwroot/css/notifications.css` (theme variables only)
- `src/IIPL.Web/wwwroot/js/notifications.js`

Modified:
- `src/IIPL.Application/DependencyInjection.cs` (one registration)
- `src/IIPL.Web/Models/LeaveModels.cs` (adds `LeaveReportPageModel`)
- `src/IIPL.Web/Views/Shared/_Layout.cshtml` (the bell, one stylesheet, one script and the "Leave reports" sidebar item)

**Database migrations:** none. Phase 7 uses the tables created in Phases 1 and 2.

## Phase 8: end-to-end testing

### New tests
The new tests are in `tests/IIPL.Web.Tests/LeaveEndToEndTests.cs`. They run against the real web app and a real database.

1. **Paid leave from entitlement to report.** This is one complete journey:
   - HR creates a policy with 12 days of Casual Leave, assigns it to an employee and allocates the year.
   - The employee sees 12 days and previews two days, which shows 12 before and 10 after.
   - The employee applies with a PDF.
   - HR gets a notification that has no reason text, sees the attachment and approves.
   - The employee gets an "approved" notification. The balance shows 2 used and 10 remaining.
   - The leave appears on HR's calendar, in the register and department reports, and in the CSV and Excel downloads.
   - The employee marks everything read, and the unread count drops to 0.
2. **Super Admin override and reroute.**
   - HR rejects an application, gets no override option, and a direct override attempt is refused.
   - The Super Admin overrides the rejection to Approved.
   - The Super Admin moves another application to the Super Admin tier. After that, HR can still view it but has no decision buttons, and an approve attempt leaves it Pending.
3. **Report and notification pages render for HR** (6 pages), and each one shows the bell.
4. **Employees cannot open or export reports**, and the Leave reports item does not appear in their sidebar. Signed-out users cannot read notifications.

### Full regression
| Suite | Result |
|---|---|
| Build | Clean, with no warnings or errors |
| Unit | 150 / 150 |
| Architecture | 5 / 5 |
| Integration | 9 / 9 |
| Web (WebSmokeTests, including all leave tests) | 148 / 148 |
| TeamsTests | 0 / 1. This failure already existed before the leave work: a `presenceStatus` JSON conversion. |

Running the whole web test project in one go still fails on the existing Serilog "logger is already frozen" problem, because two test hosts start in parallel. This happened before the leave work too. Run the test classes separately as shown above.

### Browser walk-through
This was done on the separate demo database `IIPLAttendanceMonitoring_LeaveDemo`, signed in as HR (Priya Sharma):
- The bell showed 1 unread item.
- The dropdown listed "Leave application awaiting approval" for LV-2026-000001.
- The leave register for December 2026 showed the application with working Excel and CSV buttons.
- The layout, colours and sidebar are unchanged apart from the new items.

## Whole module: what is still left out
Attendance integration was not approved, so it is still out of scope. This would mark approved leave and holidays on the attendance pages instead of showing them as "Absent". It needs your go-ahead because it changes existing attendance behaviour.
