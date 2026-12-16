using System.Globalization;
using System.Net.Http.Json;
using System.Net;
using System.Text.RegularExpressions;
using IIPL.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace IIPL.Web.Tests;

/// <summary>Phases 4 to 6: HR approval screens, leave settings, holidays and birthdays. Shares the WebSmokeTests test server.</summary>
public sealed partial class WebSmokeTests
{
    private const string Approver = "priya.sharma@sample.iipl.local";
    private const string Applicant = "sneha.iyer@sample.iipl.local";

    [Theory]
    [InlineData("/LeaveApprovals")]
    [InlineData("/LeaveApprovals?view=all")]
    [InlineData("/LeaveApprovals/Record")]
    [InlineData("/LeaveSettings")]
    [InlineData("/LeaveSettings/Balances")]
    [InlineData("/Holidays")]
    [InlineData("/Leave/Birthdays")]
    public async Task Hr_leave_admin_pages_render(string url)
    {
        var hr = await factory.SignInAsync(Approver, factory.SamplePassword);
        var response = await hr.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Leave approvals", html, StringComparison.Ordinal);
        Assert.Contains("Leave settings", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/LeaveApprovals")]
    [InlineData("/LeaveApprovals/Record")]
    [InlineData("/LeaveSettings")]
    [InlineData("/LeaveSettings/Balances")]
    public async Task Employees_cannot_open_leave_admin_pages(string url)
    {
        var employee = await factory.SignInAsync(Applicant, factory.SamplePassword);
        var response = await employee.GetAsync(url);
        AssertDenied(response);
        var menu = await employee.GetStringAsync("/Leave");
        Assert.DoesNotContain("href=\"/LeaveApprovals\"", menu, StringComparison.Ordinal);
        Assert.DoesNotContain("href=\"/LeaveSettings\"", menu, StringComparison.Ordinal);
        Assert.Contains("href=\"/Holidays\"", menu, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Hr_approves_rejects_and_cancels_while_colleagues_cannot_decide()
    {
        var employee = await factory.SignInAsync(Applicant, factory.SamplePassword);
        var token = await TokenAsync(employee, "/Leave/Apply");
        var unpaid = await LeaveTypeIdAsync(employee, "Unpaid Leave");
        var first = NextMidweekDay(35);
        var second = NextMidweekDay(42);

        var a = await ApplyAndReadIdAsync(employee, token, unpaid, first);
        var b = await ApplyAndReadIdAsync(employee, token, unpaid, second);

        // A colleague without approval rights is refused.
        var colleague = await factory.SignInAsync(Colleague, factory.SamplePassword);
        var colleagueToken = await TokenAsync(colleague, "/Leave/Apply");
        await PostFormAsync(colleague, $"/LeaveApprovals/Approve/{a}", colleagueToken, new() { ["remarks"] = "ok" });
        Assert.Contains("Pending", await employee.GetStringAsync($"/Leave/Details/{a}"), StringComparison.Ordinal);
        AssertDenied(await colleague.GetAsync($"/LeaveApprovals/Details/{a}"));

        // HR sees both in the queue.
        var hr = await factory.SignInAsync(Approver, factory.SamplePassword);
        var queue = await hr.GetStringAsync("/LeaveApprovals");
        Assert.Contains($"/LeaveApprovals/Details/{a}", queue, StringComparison.Ordinal);
        Assert.Contains($"/LeaveApprovals/Details/{b}", queue, StringComparison.Ordinal);

        // Approve the first.
        var (hrToken, rv) = await DecisionFormAsync(hr, a);
        Assert.Equal(HttpStatusCode.Redirect, (await PostFormAsync(hr, $"/LeaveApprovals/Approve/{a}", hrToken, new() { ["rowVersion"] = rv, ["remarks"] = "Enjoy" })).StatusCode);
        Assert.Contains("Approved", await employee.GetStringAsync($"/Leave/Details/{a}"), StringComparison.Ordinal);

        // A stale second decision with the old row version is refused.
        await PostFormAsync(hr, $"/LeaveApprovals/Reject/{a}", hrToken, new() { ["rowVersion"] = rv, ["remarks"] = "Too late" });
        Assert.DoesNotContain("Rejected", await employee.GetStringAsync($"/Leave/Details/{a}"), StringComparison.Ordinal);

        // Rejecting needs remarks.
        (hrToken, rv) = await DecisionFormAsync(hr, b);
        await PostFormAsync(hr, $"/LeaveApprovals/Reject/{b}", hrToken, new() { ["rowVersion"] = rv, ["remarks"] = "" });
        Assert.Contains("Pending", await employee.GetStringAsync($"/Leave/Details/{b}"), StringComparison.Ordinal);
        await PostFormAsync(hr, $"/LeaveApprovals/Reject/{b}", hrToken, new() { ["rowVersion"] = rv, ["remarks"] = "Team is short that week" });
        var rejected = await employee.GetStringAsync($"/Leave/Details/{b}");
        Assert.Contains("Rejected", rejected, StringComparison.Ordinal);
        Assert.Contains("Team is short that week", rejected, StringComparison.Ordinal);

        // HR cancels the approved one; the day can be applied for again.
        (hrToken, rv) = await DecisionFormAsync(hr, a);
        await PostFormAsync(hr, $"/LeaveApprovals/CancelApproved/{a}", hrToken, new() { ["rowVersion"] = rv, ["remarks"] = "Plans changed" });
        Assert.Contains("Cancelled", await employee.GetStringAsync($"/Leave/Details/{a}"), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await ApplyAsync(employee, token, unpaid, first, null, null)).StatusCode);
    }

    [Fact]
    public async Task Hr_records_leave_for_an_employee_and_cannot_approve_their_own()
    {
        var hr = await factory.SignInAsync(Approver, factory.SamplePassword);
        var page = await hr.GetStringAsync("/LeaveApprovals/Record");
        var token = Regex.Match(page, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        var employeeId = Regex.Match(page, "<option value=\"(\\d+)\"[^>]*>Karan Malhotra").Groups[1].Value;
        var unpaid = Regex.Match(page, "<option value=\"(\\d+)\" data-half=\"[01]\">Unpaid Leave</option>").Groups[1].Value;
        var date = Iso(NextMidweekDay(49));

        var recorded = await PostFormAsync(hr, "/LeaveApprovals/Record", token, new()
        {
            ["employeeId"] = employeeId, ["LeaveTypeId"] = unpaid, ["StartDate"] = date, ["StartSession"] = "FullDay", ["EndDate"] = date,
            ["EndSession"] = "FullDay", ["Reason"] = "Called in sick",
        });
        Assert.Equal(HttpStatusCode.Redirect, recorded.StatusCode);
        Assert.Contains("/LeaveApprovals/Details/", recorded.Headers.Location!.ToString(), StringComparison.Ordinal);
        var detail = await hr.GetStringAsync(recorded.Headers.Location!.ToString());
        Assert.Contains("Karan Malhotra", detail, StringComparison.Ordinal);
        Assert.Contains("Approve", detail, StringComparison.Ordinal);

        // HR's own leave goes to the Super Admin, not to HR.
        var ownToken = await TokenAsync(hr, "/Leave/Apply");
        var own = await ApplyAndReadIdAsync(hr, ownToken, int.Parse(unpaid, CultureInfo.InvariantCulture), NextMidweekDay(56));
        var ownDetail = await hr.GetStringAsync($"/LeaveApprovals/Details/{own}");
        Assert.DoesNotContain("asp-action=\"Approve\"", ownDetail, StringComparison.Ordinal);
        Assert.DoesNotContain($"formaction=\"/LeaveApprovals/Approve/{own}\"", ownDetail, StringComparison.Ordinal);
        Assert.Contains("Super Admin", ownDetail, StringComparison.Ordinal);

        var admin = await factory.SignInAsync(factory.AdminEmail, factory.AdminPassword);
        Assert.Contains($"formaction=\"/LeaveApprovals/Approve/{own}\"", await admin.GetStringAsync($"/LeaveApprovals/Details/{own}"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Hr_maintains_holidays_and_working_days_follow()
    {
        var hr = await factory.SignInAsync(Approver, factory.SamplePassword);
        var day = NextMidweekDay(150);
        var before = await WorkingDaysAsync(hr, day.Year);
        var page = await hr.GetStringAsync($"/Holidays?year={day.Year}");
        var token = Regex.Match(page, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;

        var name = "Test Foundation Day " + Guid.NewGuid().ToString("N")[..6];
        await PostFormAsync(hr, "/Holidays/Save", token, new() { ["date"] = Iso(day), ["name"] = name, ["category"] = "Company", ["scope"] = "" });
        var list = await hr.GetStringAsync($"/Holidays?year={day.Year}");
        Assert.Contains(name, list, StringComparison.Ordinal);
        Assert.Equal(before - 1, await WorkingDaysAsync(hr, day.Year));

        // Employees see the list but get no edit controls.
        var employee = await factory.SignInAsync(Applicant, factory.SamplePassword);
        var employeeView = await employee.GetStringAsync($"/Holidays?year={day.Year}");
        Assert.Contains(name, employeeView, StringComparison.Ordinal);
        Assert.DoesNotContain("Add a holiday", employeeView, StringComparison.Ordinal);

        var id = Regex.Match(list, "data-confirm=\"Delete the holiday " + Regex.Escape(name) + "\\?\" action=\"/Holidays/Delete/(\\d+)").Groups[1].Value;
        Assert.NotEmpty(id);
        await PostFormAsync(hr, $"/Holidays/Delete/{id}?year={day.Year}", token, []);
        Assert.DoesNotContain(name, await hr.GetStringAsync($"/Holidays?year={day.Year}"), StringComparison.Ordinal);
        Assert.Equal(before, await WorkingDaysAsync(hr, day.Year));
    }

    [Fact]
    public async Task Entitlements_flow_into_balances_and_hr_can_correct_them()
    {
        var hr = await factory.SignInAsync(Approver, factory.SamplePassword);
        var settings = await hr.GetStringAsync("/LeaveSettings");
        var token = Regex.Match(settings, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        var balances = await hr.GetStringAsync("/LeaveSettings/Balances");
        var employeeId = Regex.Match(balances, "<option value=\"(\\d+)\"[^>]*>Divya Reddy").Groups[1].Value;
        var year = DateTime.UtcNow.Year.ToString(CultureInfo.InvariantCulture);

        // Give the employee a policy with 10 days of the first balance type, then allocate.
        var policyForm = Regex.Match(settings, "<div class=\"collapse mt-3\" id=\"policy-new\">.*?</form>", RegexOptions.Singleline).Value;
        Assert.NotEmpty(policyForm);
        var typeId = Regex.Match(policyForm, "name=\"entitlements\\[0\\].LeaveTypeId\" value=\"(\\d+)\"").Groups[1].Value;
        var policyName = "Test policy " + Guid.NewGuid().ToString("N")[..6];
        await PostFormAsync(hr, "/LeaveSettings/SavePolicy", token, new()
        {
            ["name"] = policyName, ["prorateForNewJoiners"] = "false", ["entitlements[0].Include"] = "true", ["entitlements[0].LeaveTypeId"] = typeId,
            ["entitlements[0].AnnualDays"] = "10", ["entitlements[0].AccrualMethod"] = "Upfront", ["entitlements[0].MaxCarryForwardDays"] = "0",
        });
        var policyId = Regex.Match(await hr.GetStringAsync("/LeaveSettings/Balances?employeeId=" + employeeId), "<option value=\"(\\d+)\">" + Regex.Escape(policyName)).Groups[1].Value;
        await PostFormAsync(hr, "/LeaveSettings/AssignPolicy", token, new()
        {
            ["employeeId"] = employeeId, ["policyId"] = policyId, ["effectiveFrom"] = year + "-01-01", ["year"] = year,
        });
        await PostFormAsync(hr, "/LeaveSettings/Allocate", token, new() { ["year"] = year });

        var view = await hr.GetStringAsync($"/LeaveSettings/Balances?employeeId={employeeId}&year={year}&leaveTypeId={typeId}");
        Assert.Matches("<td class=\"text-end fw-semibold\">10</td>", view);

        // Manual correction: +1.5 day with a reason, shown in the history.
        await PostFormAsync(hr, "/LeaveSettings/Adjust", token, new()
        {
            ["employeeId"] = employeeId, ["leaveTypeId"] = typeId, ["year"] = year, ["days"] = "1.5", ["isCredit"] = "true", ["remarks"] = "Worked on a holiday",
        });
        view = await hr.GetStringAsync($"/LeaveSettings/Balances?employeeId={employeeId}&year={year}&leaveTypeId={typeId}");
        Assert.Matches("<td class=\"text-end fw-semibold\">11.5</td>", view);
        Assert.Contains("Worked on a holiday", view, StringComparison.Ordinal);

        // The employee sees it on their own dashboard.
        var employee = await factory.SignInAsync("divya.reddy@sample.iipl.local", factory.SamplePassword);
        Assert.Contains("11.5", await employee.GetStringAsync("/Leave"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Birthdays_show_day_and_month_but_never_the_year()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(5.5));
        var tomorrow = today.AddDays(1);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var person = await db.Employees.FirstAsync(e => e.Email == "meera.joshi@sample.iipl.local");
            person.SetDateOfBirth(new DateOnly(1991, tomorrow.Month, Math.Min(tomorrow.Day, 28)), today);
            await db.SaveChangesAsync();
        }

        var employee = await factory.SignInAsync(Applicant, factory.SamplePassword);
        var html = await employee.GetStringAsync("/Leave/Birthdays");
        Assert.Contains("Meera Joshi", html, StringComparison.Ordinal);
        Assert.DoesNotContain("1991", html, StringComparison.Ordinal);

        // The employee form offers the date of birth to HR.
        var hr = await factory.SignInAsync(factory.AdminEmail, factory.AdminPassword);
        var list = await hr.GetStringAsync("/Employees?search=Meera");
        var id = Regex.Match(list, "/Employees/Details/(\\d+)").Groups[1].Value;
        var form = await hr.GetStringAsync($"/Employees/Edit/{id}");
        Assert.Contains("name=\"DateOfBirth\"", form, StringComparison.Ordinal);
        Assert.Contains("value=\"1991-", form, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ helpers

    private static async Task<int> ApplyAndReadIdAsync(HttpClient client, string token, int leaveTypeId, DateOnly date)
    {
        var response = await ApplyAsync(client, token, leaveTypeId, date, null, null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        return json.GetProperty("id").GetInt32();
    }

    private static async Task<(string Token, string RowVersion)> DecisionFormAsync(HttpClient client, int id)
    {
        var html = await client.GetStringAsync($"/LeaveApprovals/Details/{id}");
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        var rv = WebUtility.HtmlDecode(Regex.Match(html, "name=\"rowVersion\" value=\"([^\"]+)\"").Groups[1].Value);
        return (token, rv);
    }

    private static async Task<HttpResponseMessage> PostFormAsync(HttpClient client, string url, string token, Dictionary<string, string> fields)
    {
        fields["__RequestVerificationToken"] = token;
        using var content = new FormUrlEncodedContent(fields);
        return await client.PostAsync(url, content);
    }

    private static async Task<int> WorkingDaysAsync(HttpClient client, int year)
    {
        var html = await client.GetStringAsync($"/Holidays?year={year}");
        var cell = Regex.Match(html, "<tfoot><tr><th>Total</th><th class=\"text-end\">\\d+</th><th class=\"text-end\">\\d+</th><th class=\"text-end\">(\\d+)</th>").Groups[1].Value;
        return int.Parse(cell, CultureInfo.InvariantCulture);
    }
}
