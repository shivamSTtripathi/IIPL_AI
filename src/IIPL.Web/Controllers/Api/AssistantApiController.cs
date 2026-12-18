using IIPL.Application.Assistant;
using IIPL.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace IIPL.Web.Controllers.Api;

/// <summary>JSON endpoints for the IIPL IntelliAssist floating chatbot (cookie auth + antiforgery header).</summary>
[ApiController]
[Authorize]
[Route("web-api/assistant")]
public sealed class AssistantApiController(IChatbotService chatbot) : ControllerBase
{
    [HttpGet("bootstrap")]
    public async Task<IActionResult> Bootstrap(CancellationToken ct) =>
        this.ToActionResult(await chatbot.GetBootstrapAsync(ct));

    [HttpPost("message"), EnableRateLimiting("assistant")]
    public async Task<IActionResult> Message([FromBody] AssistantChatRequest request, CancellationToken ct) =>
        this.ToActionResult(await chatbot.AskAsync(request, ct));

    [HttpGet("history")]
    public async Task<IActionResult> History([FromQuery] string conversationId, CancellationToken ct) =>
        this.ToActionResult(await chatbot.GetHistoryAsync(conversationId, ct));

    [HttpDelete("history/{conversationId?}")]
    public async Task<IActionResult> Clear(string? conversationId = null, CancellationToken ct = default) =>
        this.ToActionResult(await chatbot.ClearHistoryAsync(conversationId, ct));
}
