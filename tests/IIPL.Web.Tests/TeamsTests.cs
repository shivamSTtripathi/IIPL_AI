using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.RegularExpressions;
using IIPL.Application.Communication;

namespace IIPL.Web.Tests;

public sealed partial class TeamsTests(WebFactory factory) : IClassFixture<WebFactory>
{
    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex TokenRegex();

    private static async Task<string> GetAntiForgeryTokenAsync(HttpClient client)
    {
        var html = await client.GetStringAsync("/Teams");
        return TokenRegex().Match(html).Groups[1].Value;
    }

    private static async Task<HttpResponseMessage> PostJsonWithTokenAsync<T>(HttpClient client, string url, T body, string token)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        req.Headers.Add("RequestVerificationToken", token);
        return await client.SendAsync(req);
    }

    [Fact]
    public async Task Employees_can_chat_and_upload_while_outsiders_and_monitoring_are_blocked()
    {
        var sanjay = await factory.SignInAsync("sanjay.bhatt@sample.iipl.local", factory.SamplePassword);
        var rohan = await factory.SignInAsync("rohan.das@sample.iipl.local", factory.SamplePassword);
        var farhan = await factory.SignInAsync("farhan.ali@sample.iipl.local", factory.SamplePassword);
        var hr = await factory.SignInAsync("priya.sharma@sample.iipl.local", factory.SamplePassword);

        // 1. Teams page renders for employees and includes antiforgery token
        var page = await sanjay.GetStringAsync("/Teams");
        Assert.Contains("Conversations", page, StringComparison.Ordinal);
        var sanjayToken = TokenRegex().Match(page).Groups[1].Value;

        // 2. Ordinary employee cannot access Communication Monitoring (MVC -> AccessDenied redirect, API -> 403)
        var monPage = await sanjay.GetAsync("/CommunicationMonitoring");
        Assert.Equal(HttpStatusCode.Redirect, monPage.StatusCode);
        Assert.Contains("AccessDenied", monPage.Headers.Location!.ToString(), StringComparison.Ordinal);
        var monApi = await sanjay.GetAsync("/web-api/teams-monitoring/dashboard");
        Assert.Equal(HttpStatusCode.Forbidden, monApi.StatusCode);

        // 3. Sanjay searches for Rohan and starts a 1:1 chat
        var colleagues = await sanjay.GetFromJsonAsync<List<ColleagueDto>>("/web-api/teams/colleagues?search=rohan");
        var rohanDto = Assert.Single(colleagues!, c => c.Email.Contains("rohan.das", StringComparison.OrdinalIgnoreCase));

        var startRes = await PostJsonWithTokenAsync(sanjay, "/web-api/teams/conversations/direct", new StartDirectChatRequest(rohanDto.EmployeeId), sanjayToken);
        startRes.EnsureSuccessStatusCode();
        var conv = await startRes.Content.ReadFromJsonAsync<ConversationSummaryDto>();
        Assert.NotNull(conv);

        // 4. Send message & verify Rohan sees it
        var sendRes = await PostJsonWithTokenAsync(sanjay, $"/web-api/teams/conversations/{conv!.Id}/messages", new SendMessageRequest("Hello Rohan, status update?"), sanjayToken);
        sendRes.EnsureSuccessStatusCode();
        var sentMsg = await sendRes.Content.ReadFromJsonAsync<ChatMessageDto>();
        Assert.NotNull(sentMsg);

        var rohanMsgs = await rohan.GetFromJsonAsync<List<ChatMessageDto>>($"/web-api/teams/conversations/{conv.Id}/messages");
        Assert.Contains(rohanMsgs!, m => m.Id == sentMsg!.Id && m.Body.Contains("status update", StringComparison.Ordinal));

        // 5. Upload valid text attachment and verify IDOR protection against Farhan (non-member)
        using var form = new MultipartFormDataContent();
        using var fileContent = new ByteArrayContent(Encoding.UTF8.GetBytes("Project milestone notes"));
        form.Add(fileContent, "file", "notes.txt");
        using var uploadReq = new HttpRequestMessage(HttpMethod.Post, $"/web-api/teams/conversations/{conv.Id}/attachments") { Content = form };
        uploadReq.Headers.Add("RequestVerificationToken", sanjayToken);
        var uploadRes = await sanjay.SendAsync(uploadReq);
        uploadRes.EnsureSuccessStatusCode();
        var attMsg = await uploadRes.Content.ReadFromJsonAsync<ChatMessageDto>();
        var attId = Assert.Single(attMsg!.Attachments).Id;

        var farhanMsgs = await farhan.GetAsync($"/web-api/teams/conversations/{conv.Id}/messages");
        Assert.Equal(HttpStatusCode.Forbidden, farhanMsgs.StatusCode);

        var farhanDl = await farhan.GetAsync($"/web-api/teams/attachments/{attId}");
        Assert.Equal(HttpStatusCode.Forbidden, farhanDl.StatusCode);

        var rohanDl = await rohan.GetAsync($"/web-api/teams/attachments/{attId}");
        Assert.Equal(HttpStatusCode.OK, rohanDl.StatusCode);

        // 6. HR inspects conversation on monitoring and creates immutable audit entry
        var hrInsp = await hr.GetAsync($"/web-api/teams-monitoring/conversations/{conv.Id}/inspect");
        Assert.Equal(HttpStatusCode.OK, hrInsp.StatusCode);

        var auditPage = await hr.GetFromJsonAsync<IIPL.Shared.Paging.PagedResult<CommunicationAuditDto>>("/web-api/teams-monitoring/audit-logs");
        Assert.Contains(auditPage!.Items, a => a.Action == "Communication.InspectConversation" && a.TargetConversationId == conv.Id);

        // 7. Also verify Teams policy page loads
        var policyHtml = await sanjay.GetStringAsync("/Teams/Policy");
        Assert.Contains("IIPL Teams Privacy", policyHtml, StringComparison.Ordinal);
        _ = await GetAntiForgeryTokenAsync(rohan);
    }
}
