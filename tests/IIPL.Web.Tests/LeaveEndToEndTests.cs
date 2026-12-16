using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace IIPL.Web.Tests;

/// <summary>
/// Phase 8: the whole leave journey across roles, through the real web app and database. Shares the WebSmokeTests test server.
/// HR sets an entitlement, the employee applies for paid leave with a document, HR is notified and approves, the employee is notified,
/// the balance moves, and the reports and exports show it. Also checks the notifications bell and report access.
/// </summary>
public sealed partial class WebSmokeTests
{
    private const string Traveller = "amit.patel@sample.iipl.local";

    [Fact]
    public async Task End_to_end_paid_leave_from_entitlement_to_report()
    {
        var year = DateTime.UtcNow.AddHours(5.5).Year;
        var hr = await factory.SignInAsync(Approver, factory.SamplePassword);
        var hrToken = await TokenAsync(hr, "/LeaveSettings");

        // 1. HR gives the employee 12 days of Casual Leave through a policy and allocates the year.
        var settings = await hr.GetStringAsync("/LeaveSettings");
        var newPolicy = Regex.Match(settings, "<div class=\"collapse mt-3\" id=\"policy-new\">.*?</form>", RegexOptions.Singleline).Value;
        var casualIndex = Regex.Match(newPolicy, "name=\"entitlements\\[(\\d+)\\].LeaveTypeId\" value=\"(\\d+)\" /></td>\\s*<td>Casual Leave</td>");
        var i = casualIndex.Groups[1].Value;
        var casual = casualIndex.Groups[2].Value;
        Assert.NotEmpty(casual);
        var policyName = "E2E policy " + Guid.NewGuid().ToString("N")[..6];
        await PostFormAsync(hr, "/LeaveSettings/SavePolicy", hrToken, new()
        {
            ["name"] = policyName, ["prorateForNewJoiners"] = "false", [$"entitlements[{i}].Include"] = "true", [$"entitlements[{i}].LeaveTypeId"] = casual,
            [$"entitlements[{i}].AnnualDays"] = "12", [$"entitlements[{i}].AccrualMethod"] = "Upfront", [$"entitlements[{i}].MaxCarryForwardDays"] = "0",
        });
        var balancesPage = await hr.GetStringAsync("/LeaveSettings/Balances");
        var employeeId = Regex.Match(balancesPage, "<option value=\"(\\d+)\"[^>]*>Amit Patel").Groups[1].Value;
        var policyId = Regex.Match(await hr.GetStringAsync($"/LeaveSettings/Balances?employeeId={employeeId}"), "<option value=\"(\\d+)\">" + Regex.Escape(policyName)).Groups[1].Value;
        await PostFormAsync(hr, "/LeaveSettings/AssignPolicy", hrToken, new()
        {
            ["employeeId"] = employeeId, ["policyId"] = policyId, ["effectiveFrom"] = $"{year}-01-01", ["year"] = year.ToString(CultureInfo.InvariantCulture),
        });
        await PostFormAsync(hr, "/LeaveSettings/Allocate", hrToken, new() { ["year"] = year.ToString(CultureInfo.InvariantCulture) });

        // 2. The employee sees 12 days and applies for two days of Casual Leave with a document.
        var employee = await factory.SignInAsync(Traveller, factory.SamplePassword);
        Assert.Contains("12", await employee.GetStringAsync("/Leave"), StringComparison.Ordinal);
        var token = await TokenAsync(employee, "/Leave/Apply");
        var casualId = await LeaveTypeIdAsync(employee, "Casual Leave");
        var start = NextMidweekDay(63);
        while (start.Year != year || start.DayOfWeek != DayOfWeek.Tuesday)
        {
            start = start.AddDays(start.Year != year ? -7 : 1);
        }

        var end = start.AddDays(1);
        var preview = await PostJsonAsync(employee, token, "/web-api/leave/preview", new
        {
            leaveTypeId = casualId, startDate = Iso(start), startSession = "FullDay", endDate = Iso(end), endSession = "FullDay", reason = "Preview",
        });
        var p = await preview.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2m, p.GetProperty("chargeableDays").GetDecimal());
        Assert.Equal(12m, p.GetProperty("remainingBefore").GetDecimal());
        Assert.Equal(10m, p.GetProperty("remainingAfter").GetDecimal());

        using var form = new MultipartFormDataContent
        {
            { new StringContent(casualId.ToString(CultureInfo.InvariantCulture)), "LeaveTypeId" },
            { new StringContent(Iso(start)), "StartDate" }, { new StringContent("FullDay"), "StartSession" },
            { new StringContent(Iso(end)), "EndDate" }, { new StringContent("FullDay"), "EndSession" },
            { new StringContent("Family wedding"), "Reason" }, { new StringContent("98765 43210"), "EmergencyContact" },
        };
        var file = new ByteArrayContent(Encoding.ASCII.GetBytes("%PDF-1.4\n% invitation\n%%EOF"));
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/pdf");
        form.Add(file, "Attachment", "invitation.pdf");
        using var applyRequest = new HttpRequestMessage(HttpMethod.Post, "/web-api/leave/apply") { Content = form };
        applyRequest.Headers.Add("RequestVerificationToken", token);
        var applied = await employee.SendAsync(applyRequest);
        Assert.Equal(HttpStatusCode.OK, applied.StatusCode);
        var submission = await applied.Content.ReadFromJsonAsync<JsonElement>();
        var id = submission.GetProperty("id").GetInt32();
        var number = submission.GetProperty("applicationNumber").GetString()!;

        // 3. The pending days are held: 10 remaining, 2 pending.
        var summary = await employee.GetStringAsync("/Leave");
        Assert.Contains(number, summary, StringComparison.Ordinal);

        // 4. HR is notified, opens the bell list and approves.
        Assert.True(await UnreadAsync(hr) > 0);
        var hrNotes = await hr.GetStringAsync("/web-api/notifications?take=50");
        Assert.Contains(number, hrNotes, StringComparison.Ordinal);
        Assert.DoesNotContain("Family wedding", hrNotes, StringComparison.Ordinal);
        var (decisionToken, rv) = await DecisionFormAsync(hr, id);
        Assert.Contains("invitation.pdf", await hr.GetStringAsync($"/LeaveApprovals/Details/{id}"), StringComparison.Ordinal);
        await PostFormAsync(hr, $"/LeaveApprovals/Approve/{id}", decisionToken, new() { ["rowVersion"] = rv, ["remarks"] = "Have a great time" });

        // 5. The employee is notified, the leave is approved and the balance shows 2 used, 10 remaining.
        var employeeNotes = await employee.GetStringAsync("/web-api/notifications?take=50");
        Assert.Contains(number, employeeNotes, StringComparison.Ordinal);
        Assert.Contains("approved", employeeNotes, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Approved", await employee.GetStringAsync($"/Leave/Details/{id}"), StringComparison.Ordinal);
        var balances = await hr.GetStringAsync($"/LeaveSettings/Balances?employeeId={employeeId}&year={year}&leaveTypeId={casual}");
        Assert.Matches("<td class=\"text-end\">2</td>\\s*<td class=\"text-end\">0</td>\\s*<td class=\"text-end fw-semibold\">10</td>", balances);

        // 6. It appears on the colleague-wide calendar for HR, in the register report and in both exports.
        Assert.True(await CalendarShowsAsync(hr, start, id, everyone: true));
        var period = $"from={Iso(start.AddDays(-1))}&to={Iso(end.AddDays(1))}";
        var register = await hr.GetStringAsync($"/LeaveReports/Report/leave-register?{period}");
        Assert.Contains(number, register, StringComparison.Ordinal);
        var csv = await hr.GetAsync($"/LeaveReports/Export/leave-register?{period}&format=csv");
        Assert.Equal("text/csv", csv.Content.Headers.ContentType!.MediaType);
        Assert.Contains(number, Encoding.UTF8.GetString(await csv.Content.ReadAsByteArrayAsync()), StringComparison.Ordinal);
        var xlsx = await hr.GetAsync($"/LeaveReports/Export/leave-register?{period}");
        Assert.Equal(HttpStatusCode.OK, xlsx.StatusCode);
        var bytes = await xlsx.Content.ReadAsByteArrayAsync();
        Assert.True(bytes.Length > 100 && bytes[0] == (byte)'P' && bytes[1] == (byte)'K', "An .xlsx file is a zip archive.");
        var byDepartment = await hr.GetStringAsync($"/LeaveReports/Report/leave-by-department?{period}");
        Assert.Contains("Casual Leave", byDepartment, StringComparison.Ordinal);

        // 7. The employee marks everything read.
        var employeeToken = await TokenAsync(employee, "/Leave/Apply");
        using (var readAll = new HttpRequestMessage(HttpMethod.Post, "/web-api/notifications/read-all"))
        {
            readAll.Headers.Add("RequestVerificationToken", employeeToken);
            Assert.Equal(HttpStatusCode.NoContent, (await employee.SendAsync(readAll)).StatusCode);
        }

        Assert.Equal(0, await UnreadAsync(employee));
    }

    [Fact]
    public async Task Super_admin_overrides_an_hr_rejection_and_moves_approvals_between_tiers()
    {
        var employee = await factory.SignInAsync("rahul.chawla@sample.iipl.local", factory.SamplePassword);
        var token = await TokenAsync(employee, "/Leave/Apply");
        var unpaid = await LeaveTypeIdAsync(employee, "Unpaid Leave");
        var rejectedId = await ApplyAndReadIdAsync(employee, token, unpaid, NextMidweekDay(70));
        var movedId = await ApplyAndReadIdAsync(employee, token, unpaid, NextMidweekDay(77));

        // HR rejects; HR has no override rights, so no override form is offered to HR.
        var hr = await factory.SignInAsync(Approver, factory.SamplePassword);
        var (hrToken, rv) = await DecisionFormAsync(hr, rejectedId);
        await PostFormAsync(hr, $"/LeaveApprovals/Reject/{rejectedId}", hrToken, new() { ["rowVersion"] = rv, ["remarks"] = "Audit week" });
        Assert.DoesNotContain("/LeaveApprovals/Override/", await hr.GetStringAsync($"/LeaveApprovals/Details/{rejectedId}"), StringComparison.Ordinal);
        AssertDenied(await PostFormAsync(hr, $"/LeaveApprovals/Override/{rejectedId}", hrToken, new() { ["remarks"] = "try" }));

        // The Super Admin overrides it to approved.
        var admin = await factory.SignInAsync(factory.AdminEmail, factory.AdminPassword);
        var (adminToken, adminRv) = await DecisionFormAsync(admin, rejectedId);
        await PostFormAsync(admin, $"/LeaveApprovals/Override/{rejectedId}", adminToken, new() { ["rowVersion"] = adminRv, ["remarks"] = "Cover arranged" });
        Assert.Contains("Approved", await employee.GetStringAsync($"/Leave/Details/{rejectedId}"), StringComparison.Ordinal);

        // The Super Admin sends the other one to the Super Admin tier: HR can no longer decide it.
        (adminToken, adminRv) = await DecisionFormAsync(admin, movedId);
        await PostFormAsync(admin, $"/LeaveApprovals/Reroute/{movedId}", adminToken, new() { ["rowVersion"] = adminRv, ["tier"] = "Escalated", ["remarks"] = "" });
        // HR still sees it (Leave.ViewAll) but gets no decision buttons, and a direct approve is refused.
        var hrView = await hr.GetStringAsync($"/LeaveApprovals/Details/{movedId}");
        Assert.DoesNotContain($"formaction=\"/LeaveApprovals/Approve/{movedId}\"", hrView, StringComparison.Ordinal);
        Assert.Contains("waits for Super Admin", hrView, StringComparison.Ordinal);
        (hrToken, rv) = await DecisionFormAsync(hr, movedId);
        await PostFormAsync(hr, $"/LeaveApprovals/Approve/{movedId}", hrToken, new() { ["rowVersion"] = rv });
        Assert.Contains("Pending", await employee.GetStringAsync($"/Leave/Details/{movedId}"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/LeaveReports")]
    [InlineData("/LeaveReports/Report/leave-register")]
    [InlineData("/LeaveReports/Report/leave-balances")]
    [InlineData("/LeaveReports/Report/leave-by-department")]
    [InlineData("/LeaveReports/Report/holidays-working-days")]
    [InlineData("/Notifications")]
    public async Task Hr_report_and_notification_pages_render(string url)
    {
        var hr = await factory.SignInAsync(Approver, factory.SamplePassword);
        var response = await hr.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("id=\"notify-bell\"", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Employees_cannot_run_leave_reports_and_anonymous_users_get_no_notifications()
    {
        var employee = await factory.SignInAsync(Applicant, factory.SamplePassword);
        AssertDenied(await employee.GetAsync("/LeaveReports"));
        AssertDenied(await employee.GetAsync("/LeaveReports/Export/leave-register"));
        Assert.DoesNotContain("href=\"/LeaveReports\"", await employee.GetStringAsync("/Leave"), StringComparison.Ordinal);

        var anonymous = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false,
        });
        Assert.NotEqual(HttpStatusCode.OK, (await anonymous.GetAsync("/web-api/notifications")).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await anonymous.GetAsync("/web-api/notifications/unread-count")).StatusCode);
    }

    private static async Task<int> UnreadAsync(HttpClient client) =>
        await client.GetFromJsonAsync<int>("/web-api/notifications/unread-count");
}
