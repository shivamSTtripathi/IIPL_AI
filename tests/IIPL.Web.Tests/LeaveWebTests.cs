using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;

namespace IIPL.Web.Tests;

/// <summary>
/// Phase 3 leave pages. Declared as part of <see cref="WebSmokeTests"/> so it shares that class's test server instead of starting another one.
/// </summary>
public sealed partial class WebSmokeTests
{
    private const string Employee = "sanjay.bhatt@sample.iipl.local";
    private const string Colleague = "rohan.das@sample.iipl.local";
    private const string Hr = "priya.sharma@sample.iipl.local";

    [Theory]
    [InlineData("/Leave")]
    [InlineData("/Leave/Apply")]
    [InlineData("/Leave/History")]
    [InlineData("/Leave/Calendar")]
    public async Task Employee_leave_pages_render_with_the_leave_menu(string url)
    {
        var client = await factory.SignInAsync(Employee, factory.SamplePassword);
        var response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Leave management", html, StringComparison.Ordinal);
        Assert.Contains("/css/leave.css", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Apply_page_fills_in_the_employee_and_lists_configurable_leave_types()
    {
        var client = await factory.SignInAsync(Employee, factory.SamplePassword);
        var html = await client.GetStringAsync("/Leave/Apply");
        Assert.Contains("Sanjay Bhatt", html, StringComparison.Ordinal);
        Assert.Contains("Casual Leave", html, StringComparison.Ordinal);
        Assert.Contains("Unpaid Leave", html, StringComparison.Ordinal);
        Assert.Contains("accept=\".pdf,.jpg,.jpeg,.png\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Super_admin_without_an_employee_profile_sees_the_calendar_but_cannot_apply()
    {
        var client = await factory.SignInAsync(factory.AdminEmail, factory.AdminPassword);
        var html = await client.GetStringAsync("/Leave/Calendar");
        Assert.DoesNotContain("href=\"/Leave/Apply\"", html, StringComparison.Ordinal);
        var dashboard = await client.GetAsync("/Leave");
        Assert.Equal(HttpStatusCode.Redirect, dashboard.StatusCode);
    }

    [Fact]
    public async Task Employee_applies_with_a_document_which_only_they_and_hr_can_open()
    {
        var employee = await factory.SignInAsync(Employee, factory.SamplePassword);
        var token = await TokenAsync(employee, "/Leave/Apply");
        var unpaid = await LeaveTypeIdAsync(employee, "Unpaid Leave");
        var date = NextMidweekDay(21);

        // Live preview: one day, no balance used, goes to HR.
        var preview = await PostJsonAsync(employee, token, "/web-api/leave/preview", new
        {
            leaveTypeId = unpaid, startDate = Iso(date), startSession = "FullDay", endDate = Iso(date), endSession = "FullDay", reason = "Preview",
        });
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        var p = await preview.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1m, p.GetProperty("chargeableDays").GetDecimal());
        Assert.False(p.GetProperty("tracksBalance").GetBoolean());
        Assert.Equal("Standard", p.GetProperty("routeTier").GetString());

        // A file that only pretends to be a PDF is refused.
        var fake = await ApplyAsync(employee, token, unpaid, date, "MZ fake executable"u8.ToArray(), "certificate.pdf");
        Assert.Equal(HttpStatusCode.BadRequest, fake.StatusCode);
        Assert.Contains("Leave.InvalidAttachment", await fake.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // A real PDF is accepted and the application is pending.
        var applied = await ApplyAsync(employee, token, unpaid, date, Encoding.ASCII.GetBytes("%PDF-1.4\n% test certificate\n%%EOF"), "certificate.pdf");
        Assert.Equal(HttpStatusCode.OK, applied.StatusCode);
        var result = await applied.Content.ReadFromJsonAsync<JsonElement>();
        var id = result.GetProperty("id").GetInt32();
        Assert.Equal("Pending", result.GetProperty("status").GetString());
        Assert.StartsWith("LV-", result.GetProperty("applicationNumber").GetString(), StringComparison.Ordinal);

        // Applying again for the same day is an overlap.
        var again = await ApplyAsync(employee, token, unpaid, date, null, null);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);

        // The applicant sees it in history and on the calendar, and can open the document.
        Assert.Contains(result.GetProperty("applicationNumber").GetString()!, await employee.GetStringAsync("/Leave/History"), StringComparison.Ordinal);
        var details = await employee.GetStringAsync($"/Leave/Details/{id}");
        var attachmentId = int.Parse(Regex.Match(details, "/Leave/Attachment/(\\d+)").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        var own = await employee.GetAsync($"/Leave/Attachment/{attachmentId}?download=true");
        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(await own.Content.ReadAsByteArrayAsync()), StringComparison.Ordinal);
        Assert.True(await CalendarShowsAsync(employee, date, id, everyone: false));

        // A colleague can see neither the application, its document, nor the leave on their calendar.
        var colleague = await factory.SignInAsync(Colleague, factory.SamplePassword);
        AssertDenied(await colleague.GetAsync($"/Leave/Details/{id}"));
        AssertDenied(await colleague.GetAsync($"/Leave/Attachment/{attachmentId}"));
        Assert.False(await CalendarShowsAsync(colleague, date, id, everyone: true));

        // HR can open the document and see everyone's leave on the calendar.
        var hr = await factory.SignInAsync(Hr, factory.SamplePassword);
        Assert.Equal(HttpStatusCode.OK, (await hr.GetAsync($"/Leave/Attachment/{attachmentId}?download=true")).StatusCode);
        Assert.True(await CalendarShowsAsync(hr, date, id, everyone: true));

        // The applicant withdraws it; the dates become free again.
        var rowVersion = Regex.Match(details, "name=\"rowVersion\" value=\"([^\"]+)\"").Groups[1].Value;
        var cancel = await employee.PostAsync($"/Leave/Cancel/{id}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["rowVersion"] = WebUtility.HtmlDecode(rowVersion), ["remarks"] = "Plans changed", ["__RequestVerificationToken"] = token,
        }));
        Assert.Equal(HttpStatusCode.Redirect, cancel.StatusCode);
        Assert.Contains("Cancelled", await employee.GetStringAsync($"/Leave/Details/{id}"), StringComparison.Ordinal);
        var reapply = await ApplyAsync(employee, token, unpaid, date, null, null);
        Assert.Equal(HttpStatusCode.OK, reapply.StatusCode);
    }

    [Fact]
    public async Task Leave_api_requires_sign_in_and_antiforgery()
    {
        var anonymous = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        var response = await anonymous.GetAsync("/web-api/leave/calendar?year=2026&month=1");
        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);

        var employee = await factory.SignInAsync(Employee, factory.SamplePassword);
        var noToken = await employee.PostAsJsonAsync("/web-api/leave/preview", new { leaveTypeId = 1 });
        Assert.Equal(HttpStatusCode.BadRequest, noToken.StatusCode);
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>Cookie sign-in turns a forbidden result into a redirect to the access-denied page, as for every other page.</summary>
    private static void AssertDenied(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("AccessDenied", response.Headers.Location!.ToString(), StringComparison.Ordinal);
    }

    private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A Tuesday to Thursday at least <paramref name="daysAhead"/> days away, inside one year and away from 25 December.</summary>
    private static DateOnly NextMidweekDay(int daysAhead)
    {
        var d = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(daysAhead);
        while (d.DayOfWeek is not (DayOfWeek.Tuesday or DayOfWeek.Wednesday or DayOfWeek.Thursday) || d is { Month: 12, Day: >= 24 } || d is { Month: 1, Day: 26 })
        {
            d = d.AddDays(1);
        }

        return d;
    }

    private static async Task<string> TokenAsync(HttpClient client, string page)
    {
        var html = await client.GetStringAsync(page);
        return Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
    }

    private static async Task<int> LeaveTypeIdAsync(HttpClient client, string name)
    {
        var html = await client.GetStringAsync("/Leave/Apply");
        return int.Parse(Regex.Match(html, "<option value=\"(\\d+)\" data-half=\"[01]\" data-negative=\"[01]\">" + Regex.Escape(name) + "</option>").Groups[1].Value,
            System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task<HttpResponseMessage> PostJsonAsync(HttpClient client, string token, string url, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        request.Headers.Add("RequestVerificationToken", token);
        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> ApplyAsync(HttpClient client, string token, int leaveTypeId, DateOnly date, byte[]? file, string? fileName)
    {
        using var form = new MultipartFormDataContent
        {
            { new StringContent(leaveTypeId.ToString(System.Globalization.CultureInfo.InvariantCulture)), "LeaveTypeId" },
            { new StringContent(Iso(date)), "StartDate" },
            { new StringContent("FullDay"), "StartSession" },
            { new StringContent(Iso(date)), "EndDate" },
            { new StringContent("FullDay"), "EndSession" },
            { new StringContent("Medical appointment"), "Reason" },
        };
        if (file is not null)
        {
            var content = new ByteArrayContent(file);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            form.Add(content, "Attachment", fileName!);
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, "/web-api/leave/apply") { Content = form };
        request.Headers.Add("RequestVerificationToken", token);
        return await client.SendAsync(request);
    }

    private static async Task<bool> CalendarShowsAsync(HttpClient client, DateOnly date, int applicationId, bool everyone)
    {
        var json = await client.GetFromJsonAsync<JsonElement>($"/web-api/leave/calendar?year={date.Year}&month={date.Month}&everyone={(everyone ? "true" : "false")}");
        return json.GetProperty("days").EnumerateArray()
            .Where(d => d.GetProperty("date").GetString() == Iso(date))
            .SelectMany(d => d.GetProperty("leaves").EnumerateArray())
            .Any(l => l.GetProperty("applicationId").GetInt32() == applicationId);
    }
}
