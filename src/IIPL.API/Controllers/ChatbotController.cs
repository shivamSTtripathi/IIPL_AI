using IIPL.API.Infrastructure;
using IIPL.Application.Assistant;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace IIPL.API.Controllers;

/// <summary>IIPL IntelliAssist AI workplace assistant endpoint for JWT-authenticated clients.</summary>
[ApiController]
[Authorize]
[Route("api/v1/chatbot")]
public sealed class ChatbotController(IChatbotService chatbot) : ControllerBase
{
    [HttpGet("bootstrap")]
    [ProducesResponseType<AssistantBootstrapDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Bootstrap(CancellationToken ct) =>
        this.ToActionResult(await chatbot.GetBootstrapAsync(ct));

    [HttpPost("message"), EnableRateLimiting("assistant")]
    [ProducesResponseType<AssistantChatResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Message([FromBody] AssistantChatRequest request, CancellationToken ct) =>
        this.ToActionResult(await chatbot.AskAsync(request, ct));

    [HttpGet("history")]
    [ProducesResponseType<IReadOnlyList<AssistantTurnDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> History([FromQuery] string conversationId, CancellationToken ct) =>
        this.ToActionResult(await chatbot.GetHistoryAsync(conversationId, ct));

    [HttpDelete("history/{conversationId?}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Clear(string? conversationId = null, CancellationToken ct = default) =>
        this.ToActionResult(await chatbot.ClearHistoryAsync(conversationId, ct));
}
