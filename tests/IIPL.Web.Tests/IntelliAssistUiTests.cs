using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using IIPL.Application.Assistant;
using IIPL.Domain.Assistant;
using IIPL.Infrastructure.Assistant;
using IIPL.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace IIPL.Web.Tests;

/// <summary>Step 2 UI tests: verifies IIPL IntelliAssist floating launcher, chat window, theme assets, and permission-filtered prompts.</summary>
public sealed partial class WebSmokeTests
{
    [Fact]
    public async Task Unauthenticated_pages_do_not_render_intelliassist()
    {
        var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
        });

        foreach (var url in new[] { "/Account/Login", "/Home/PrivacyNotice" })
        {
            var html = await client.GetStringAsync(url);
            Assert.DoesNotContain("id=\"ia-launcher\"", html, StringComparison.Ordinal);
            Assert.DoesNotContain("id=\"ia-window\"", html, StringComparison.Ordinal);
            Assert.DoesNotContain("intelliassist.js", html, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Intelliassist_static_assets_are_served()
    {
        var client = await factory.SignInAsync("sanjay.bhatt@sample.iipl.local", factory.SamplePassword);
        var css = await client.GetAsync("/css/intelliassist.css");
        var js = await client.GetAsync("/js/intelliassist.js");
        Assert.Equal(HttpStatusCode.OK, css.StatusCode);
        Assert.Equal(HttpStatusCode.OK, js.StatusCode);
    }

    [Fact]
    public async Task Authenticated_employee_sees_intelliassist_widget_and_employee_prompts_only()
    {
        var employee = await factory.SignInAsync("sanjay.bhatt@sample.iipl.local", factory.SamplePassword);
        foreach (var url in new[] { "/Dashboard/Me", "/Leave", "/Projects" })
        {
            var html = await employee.GetStringAsync(url);
            Assert.Contains("id=\"ia-launcher\"", html, StringComparison.Ordinal);
            Assert.Contains("id=\"ia-window\"", html, StringComparison.Ordinal);
            Assert.Contains("IIPL IntelliAssist", html, StringComparison.Ordinal);
            Assert.Contains("Your Intelligent Workplace Assistant", html, StringComparison.Ordinal);
            Assert.Contains("Chat with IIPL IntelliAssist", html, StringComparison.Ordinal);
            Assert.Contains("intelliassist.css", html, StringComparison.Ordinal);
            Assert.Contains("intelliassist.js", html, StringComparison.Ordinal);
        }

        var page = await employee.GetStringAsync("/Dashboard/Me");
        Assert.Contains("What is my attendance today?", page, StringComparison.Ordinal);
        Assert.Contains("Show my leave balance.", page, StringComparison.Ordinal);
        Assert.Contains("What are my pending tasks?", page, StringComparison.Ordinal);
        Assert.Contains("Show my assigned projects.", page, StringComparison.Ordinal);
        Assert.Contains("How can I apply for leave?", page, StringComparison.Ordinal);

        Assert.DoesNotContain("Show pending leave applications.", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Show today&#x27;s overall attendance.", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Show my team&#x27;s attendance.", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Hr_manager_and_super_admin_see_only_authorized_suggested_prompts()
    {
        var hr = await factory.SignInAsync("priya.sharma@sample.iipl.local", factory.SamplePassword);
        var hrHtml = await hr.GetStringAsync("/Dashboard/Management");
        Assert.Contains("Show pending leave applications.", hrHtml, StringComparison.Ordinal);
        Assert.Contains("Show today&#x27;s employee attendance.", hrHtml, StringComparison.Ordinal);
        Assert.Contains("Give me the department-wise attendance summary.", hrHtml, StringComparison.Ordinal);
        Assert.Contains("Find employees with missing attendance.", hrHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("Give me the overall project progress.", hrHtml, StringComparison.Ordinal);

        var manager = await factory.SignInAsync("neha.gupta@sample.iipl.local", factory.SamplePassword);
        var mgrHtml = await manager.GetStringAsync("/Dashboard/Management");
        Assert.Contains("Show my team&#x27;s attendance.", mgrHtml, StringComparison.Ordinal);
        Assert.Contains("Which tasks are pending?", mgrHtml, StringComparison.Ordinal);
        Assert.Contains("Show my project progress.", mgrHtml, StringComparison.Ordinal);
        Assert.Contains("Which assignments are delayed?", mgrHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("Show pending leave approvals.", mgrHtml, StringComparison.Ordinal);

        var admin = await factory.SignInAsync(factory.AdminEmail, factory.AdminPassword);
        var adminHtml = await admin.GetStringAsync("/Dashboard/Management");
        Assert.Contains("Show today&#x27;s overall attendance.", adminHtml, StringComparison.Ordinal);
        Assert.Contains("Give me the monthly attendance summary.", adminHtml, StringComparison.Ordinal);
        Assert.Contains("Show pending leave approvals.", adminHtml, StringComparison.Ordinal);
        Assert.Contains("Give me the overall project progress.", adminHtml, StringComparison.Ordinal);
        Assert.Contains("Show department-wise workforce statistics.", adminHtml, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Assistant_api_requires_auth_enforces_permissions_and_isolates_conversations()
    {
        var anon = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
        });
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/web-api/assistant/bootstrap")).StatusCode);

        var sanjay = await factory.SignInAsync("sanjay.bhatt@sample.iipl.local", factory.SamplePassword);
        var bootRes = await sanjay.GetFromJsonAsync<AssistantBootstrapDto>("/web-api/assistant/bootstrap");
        Assert.NotNull(bootRes);
        Assert.Equal("Employee", bootRes!.RoleLabel);
        Assert.NotEmpty(bootRes.SuggestedPrompts);

        var page = await sanjay.GetStringAsync("/Dashboard/Me");
        var token = Regex.Match(page, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;

        // Authorized help question succeeds
        using var okReq = new HttpRequestMessage(HttpMethod.Post, "/web-api/assistant/message")
        {
            Content = JsonContent.Create(new AssistantChatRequest(null, "How can I apply for leave?")),
        };
        okReq.Headers.Add("RequestVerificationToken", token);
        var okRes = await sanjay.SendAsync(okReq);
        Assert.Equal(HttpStatusCode.OK, okRes.StatusCode);
        var chat = await okRes.Content.ReadFromJsonAsync<AssistantChatResponse>();
        Assert.NotNull(chat);
        Assert.Contains("/Leave/Apply", chat!.Reply, StringComparison.Ordinal);

        // Unauthorized HR query is politely refused
        using var deniedReq = new HttpRequestMessage(HttpMethod.Post, "/web-api/assistant/message")
        {
            Content = JsonContent.Create(new AssistantChatRequest(chat.ConversationId, "Show pending leave applications.")),
        };
        deniedReq.Headers.Add("RequestVerificationToken", token);
        var deniedRes = await sanjay.SendAsync(deniedReq);
        Assert.Equal(HttpStatusCode.OK, deniedRes.StatusCode);
        var deniedChat = await deniedRes.Content.ReadFromJsonAsync<AssistantChatResponse>();
        Assert.Equal(ChatbotService.UnauthorizedReply, deniedChat!.Reply);

        // Another employee cannot read Sanjay's conversation history
        var rohan = await factory.SignInAsync("rohan.das@sample.iipl.local", factory.SamplePassword);
        var rohanHistory = await rohan.GetFromJsonAsync<List<AssistantTurnDto>>($"/web-api/assistant/history?conversationId={Uri.EscapeDataString(chat.ConversationId)}");
        Assert.NotNull(rohanHistory);
        Assert.Empty(rohanHistory!);

        // Sanjay can clear his own history
        using var delReq = new HttpRequestMessage(HttpMethod.Delete, $"/web-api/assistant/history/{Uri.EscapeDataString(chat.ConversationId)}");
        delReq.Headers.Add("RequestVerificationToken", token);
        var delRes = await sanjay.SendAsync(delReq);
        Assert.Equal(HttpStatusCode.NoContent, delRes.StatusCode);
    }

    [Fact]
    public async Task Employee_data_queries_return_real_database_records()
    {
        var rohan = await factory.SignInAsync("rohan.das@sample.iipl.local", factory.SamplePassword);
        var page = await rohan.GetStringAsync("/Dashboard/Me");
        var token = Regex.Match(page, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;

        async Task<AssistantChatResponse> AskAsync(string prompt, string? convId = null)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/web-api/assistant/message")
            {
                Content = JsonContent.Create(new AssistantChatRequest(convId, prompt)),
            };
            req.Headers.Add("RequestVerificationToken", token);
            var res = await rohan.SendAsync(req);
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            var body = await res.Content.ReadFromJsonAsync<AssistantChatResponse>();
            Assert.NotNull(body);
            return body!;
        }

        // 1. Attendance today & monthly summary
        var attToday = await AskAsync("What is my attendance today?");
        Assert.Contains("Check-in:", attToday.Reply, StringComparison.Ordinal);
        Assert.Contains("Shift:", attToday.Reply, StringComparison.Ordinal);

        var attMonth = await AskAsync("Give me my monthly attendance summary.", attToday.ConversationId);
        Assert.Contains("Present:", attMonth.Reply, StringComparison.Ordinal);
        Assert.Contains("Total worked time:", attMonth.Reply, StringComparison.Ordinal);

        // 2. Leave balance & leave requests
        var balance = await AskAsync("Show my leave balance.", attToday.ConversationId);
        Assert.Contains("leave balance", balance.Reply, StringComparison.OrdinalIgnoreCase);

        var requests = await AskAsync("Show my leave requests.", attToday.ConversationId);
        Assert.Contains("leave request", requests.Reply, StringComparison.OrdinalIgnoreCase);

        // 3. Assigned projects (Rohan is in DMS & HMS, NOT CRM)
        var projects = await AskAsync("Show my assigned projects.", attToday.ConversationId);
        Assert.Contains("DMS", projects.Reply, StringComparison.Ordinal);
        Assert.Contains("HMS", projects.Reply, StringComparison.Ordinal);
        Assert.DoesNotContain("CRM", projects.Reply, StringComparison.Ordinal);

        // 4. Pending tasks & dependencies
        var tasks = await AskAsync("What are my pending tasks?", attToday.ConversationId);
        Assert.Contains("DMS-", tasks.Reply, StringComparison.Ordinal);

        var deps = await AskAsync("What are my task dependencies?", attToday.ConversationId);
        Assert.True(deps.Reply.Contains("DMS-", StringComparison.Ordinal) || deps.Reply.Contains("dependencies", StringComparison.OrdinalIgnoreCase));

        // 5. Ordinary employee without project assignments sees zero projects
        var sanjay = await factory.SignInAsync("sanjay.bhatt@sample.iipl.local", factory.SamplePassword);
        var sPage = await sanjay.GetStringAsync("/Dashboard/Me");
        var sToken = Regex.Match(sPage, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        using var sReq = new HttpRequestMessage(HttpMethod.Post, "/web-api/assistant/message")
        {
            Content = JsonContent.Create(new AssistantChatRequest(null, "Show my assigned projects.")),
        };
        sReq.Headers.Add("RequestVerificationToken", sToken);
        var sRes = await sanjay.SendAsync(sReq);
        var sBody = await sRes.Content.ReadFromJsonAsync<AssistantChatResponse>();
        Assert.Contains("not currently assigned to any active projects", sBody!.Reply, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Hr_manager_and_super_admin_queries_use_real_data_and_enforce_restrictions()
    {
        async Task<AssistantChatResponse> AskAsAsync(string email, string password, string prompt)
        {
            var client = await factory.SignInAsync(email, password);
            var page = await client.GetStringAsync("/Dashboard/Management");
            var token = Regex.Match(page, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
            using var req = new HttpRequestMessage(HttpMethod.Post, "/web-api/assistant/message")
            {
                Content = JsonContent.Create(new AssistantChatRequest(null, prompt)),
            };
            req.Headers.Add("RequestVerificationToken", token);
            var res = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            var body = await res.Content.ReadFromJsonAsync<AssistantChatResponse>();
            Assert.NotNull(body);
            return body!;
        }

        // 1. HR Manager: allowed leave, employee, department attendance & missing attendance; denied project monitoring
        var hrToday = await AskAsAsync("priya.sharma@sample.iipl.local", factory.SamplePassword, "Show today's employee attendance.");
        Assert.Contains("Attendance Summary", hrToday.Reply, StringComparison.Ordinal);

        var hrDepts = await AskAsAsync("priya.sharma@sample.iipl.local", factory.SamplePassword, "Give me the department-wise attendance summary.");
        Assert.Contains("Department-wise Attendance Summary", hrDepts.Reply, StringComparison.Ordinal);

        var hrLeaves = await AskAsAsync("priya.sharma@sample.iipl.local", factory.SamplePassword, "Show pending leave applications.");
        Assert.Contains("Leave Approvals", hrLeaves.Reply, StringComparison.Ordinal);

        var hrMissing = await AskAsAsync("priya.sharma@sample.iipl.local", factory.SamplePassword, "Find employees with missing attendance.");
        Assert.Contains("Missing / Incomplete Attendance", hrMissing.Reply, StringComparison.Ordinal);

        var hrSearch = await AskAsAsync("priya.sharma@sample.iipl.local", factory.SamplePassword, "Search employee Rohan");
        Assert.Contains("Rohan Das", hrSearch.Reply, StringComparison.Ordinal);

        var hrProjDenied = await AskAsAsync("priya.sharma@sample.iipl.local", factory.SamplePassword, "Give me the overall project progress.");
        Assert.Equal(ChatbotService.UnauthorizedReply, hrProjDenied.Reply);

        // 2. Team Leader / Manager (Neha): team-scoped attendance & workload (never Farhan), denied org-wide attendance & leave approvals
        var mgrTeam = await AskAsAsync("neha.gupta@sample.iipl.local", factory.SamplePassword, "Show my team's attendance.");
        Assert.Contains("My team Attendance Summary", mgrTeam.Reply, StringComparison.Ordinal);

        var mgrProj = await AskAsAsync("neha.gupta@sample.iipl.local", factory.SamplePassword, "Show my project progress.");
        Assert.Contains("Project Progress Summary", mgrProj.Reply, StringComparison.Ordinal);
        Assert.Contains("DMS", mgrProj.Reply, StringComparison.Ordinal);

        var mgrDelayed = await AskAsAsync("neha.gupta@sample.iipl.local", factory.SamplePassword, "Which assignments are delayed?");
        Assert.Contains("Delayed / Overdue Assignments", mgrDelayed.Reply, StringComparison.Ordinal);

        var mgrWorkload = await AskAsAsync("neha.gupta@sample.iipl.local", factory.SamplePassword, "Show team workload.");
        Assert.Contains("Rohan Das", mgrWorkload.Reply, StringComparison.Ordinal);
        Assert.DoesNotContain("Farhan Ali", mgrWorkload.Reply, StringComparison.Ordinal);

        var mgrOrgDenied = await AskAsAsync("neha.gupta@sample.iipl.local", factory.SamplePassword, "Show today's overall attendance.");
        Assert.Equal(ChatbotService.UnauthorizedReply, mgrOrgDenied.Reply);

        var mgrLeaveDenied = await AskAsAsync("neha.gupta@sample.iipl.local", factory.SamplePassword, "Show pending leave applications.");
        Assert.Equal(ChatbotService.UnauthorizedReply, mgrLeaveDenied.Reply);

        // 3. Super Admin: organization-wide attendance, monthly summary, leave approvals, overall projects, workforce stats
        var saToday = await AskAsAsync(factory.AdminEmail, factory.AdminPassword, "Show today's overall attendance.");
        Assert.Contains("Organization Attendance Summary", saToday.Reply, StringComparison.Ordinal);

        var saMonthly = await AskAsAsync(factory.AdminEmail, factory.AdminPassword, "Give me the monthly attendance summary.");
        Assert.Contains("Organization Monthly Attendance Summary", saMonthly.Reply, StringComparison.Ordinal);

        var saLeaves = await AskAsAsync(factory.AdminEmail, factory.AdminPassword, "Show pending leave approvals.");
        Assert.Contains("Leave Approvals", saLeaves.Reply, StringComparison.Ordinal);

        var saProjects = await AskAsAsync(factory.AdminEmail, factory.AdminPassword, "Give me the overall project progress.");
        Assert.Contains("Project Progress Summary", saProjects.Reply, StringComparison.Ordinal);
        Assert.Contains("DMS", saProjects.Reply, StringComparison.Ordinal);
        Assert.Contains("CRM", saProjects.Reply, StringComparison.Ordinal);

        var saWorkforce = await AskAsAsync(factory.AdminEmail, factory.AdminPassword, "Show department-wise workforce statistics.");
        Assert.Contains("Department-wise Workforce Statistics", saWorkforce.Reply, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Conversation_persistence_contextual_followups_and_retention_work_end_to_end()
    {
        var farhan = await factory.SignInAsync("farhan.ali@sample.iipl.local", factory.SamplePassword);
        var page = await farhan.GetStringAsync("/Dashboard/Me");
        var token = Regex.Match(page, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;

        async Task<AssistantChatResponse> SendAsync(string prompt, string? convId = null)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/web-api/assistant/message")
            {
                Content = JsonContent.Create(new AssistantChatRequest(convId, prompt)),
            };
            req.Headers.Add("RequestVerificationToken", token);
            var res = await farhan.SendAsync(req);
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            var body = await res.Content.ReadFromJsonAsync<AssistantChatResponse>();
            Assert.NotNull(body);
            return body!;
        }

        // 1. Multi-turn contextual follow-up ("What about yesterday?")
        var first = await SendAsync("What is my attendance today?");
        var followUp = await SendAsync("What about yesterday?", first.ConversationId);
        Assert.Equal(AssistantIntentParser.Intents.AttendanceYesterday, followUp.Intent);

        // 2. Evict memory cache and verify turns reload from SQL Server on /bootstrap & /history
        int farhanUserId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var cache = scope.ServiceProvider.GetRequiredService<IMemoryCache>();
            farhanUserId = await db.Users.Where(u => u.Email == "farhan.ali@sample.iipl.local").Select(u => u.Id).FirstAsync();
            cache.Remove($"ia:turns:{farhanUserId}:{first.ConversationId}");
            cache.Remove($"ia:latest:{farhanUserId}");
        }

        var boot = await farhan.GetFromJsonAsync<AssistantBootstrapDto>("/web-api/assistant/bootstrap");
        Assert.NotNull(boot);
        Assert.Equal(first.ConversationId, boot!.ActiveConversationId);
        Assert.Equal(4, boot.Messages.Count);

        var history = await farhan.GetFromJsonAsync<List<AssistantTurnDto>>($"/web-api/assistant/history?conversationId={Uri.EscapeDataString(first.ConversationId)}");
        Assert.NotNull(history);
        Assert.Equal(4, history!.Count);

        // 3. Another user cannot read Farhan's SQL-persisted conversation
        var sanjay = await factory.SignInAsync("sanjay.bhatt@sample.iipl.local", factory.SamplePassword);
        var sanjayHistory = await sanjay.GetFromJsonAsync<List<AssistantTurnDto>>($"/web-api/assistant/history?conversationId={Uri.EscapeDataString(first.ConversationId)}");
        Assert.NotNull(sanjayHistory);
        Assert.Empty(sanjayHistory!);

        // 4. Clearing deletes SQL history and active conversation
        using var delReq = new HttpRequestMessage(HttpMethod.Delete, $"/web-api/assistant/history/{Uri.EscapeDataString(first.ConversationId)}");
        delReq.Headers.Add("RequestVerificationToken", token);
        Assert.Equal(HttpStatusCode.NoContent, (await farhan.SendAsync(delReq)).StatusCode);

        var afterClear = await farhan.GetFromJsonAsync<List<AssistantTurnDto>>($"/web-api/assistant/history?conversationId={Uri.EscapeDataString(first.ConversationId)}");
        Assert.NotNull(afterClear);
        Assert.Empty(afterClear!);

        // 5. Retention cleanup purges expired conversations and messages
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var store = scope.ServiceProvider.GetRequiredService<SqlAssistantConversationStore>();
            var expiredKey = "expired-" + Guid.NewGuid().ToString("N")[..12];
            var conv = AssistantConversation.Create(farhanUserId, expiredKey, "Old chat", DateTime.UtcNow.AddDays(-35), DateTime.UtcNow.AddMinutes(-10));
            db.AssistantConversations.Add(conv);
            await db.SaveChangesAsync();
            db.AssistantMessages.Add(AssistantMessage.Create(conv.Id, farhanUserId, "user", "Old question", DateTime.UtcNow.AddDays(-35)));
            await db.SaveChangesAsync();

            var purged = await store.PurgeExpiredAsync();
            Assert.True(purged >= 1);
            Assert.False(await db.AssistantConversations.IgnoreQueryFilters().AnyAsync(c => c.ConversationKey == expiredKey));
        }
    }
}
