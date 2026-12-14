using IIPL.Application.Authorization;
using IIPL.Application.Field;
using IIPL.Infrastructure.Authorization;
using IIPL.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace IIPL.Web.Controllers.Api;

public sealed record ReasonBody(string? Reason);

[ApiController]
[Route("web-api/field")]
[HasPermission(Permissions.Field.Perform)]
public sealed class FieldApiController(IFieldService field) : ControllerBase
{
    [HttpGet("mine")]
    public async Task<IActionResult> Mine(bool history = false, CancellationToken ct = default) => this.ToActionResult(await field.ListMineAsync(history, ct));

    [HttpPost("{id:int}/accept")]
    public async Task<IActionResult> Accept(int id, CancellationToken ct) => this.ToActionResult(await field.AcceptAsync(id, ct));

    [HttpPost("{id:int}/decline")]
    public async Task<IActionResult> Decline(int id, [FromBody] ReasonBody body, CancellationToken ct) =>
        this.ToActionResult(await field.DeclineAsync(id, body.Reason ?? string.Empty, ct));

    [HttpPost("{id:int}/check-in"), EnableRateLimiting("attendance")]
    public async Task<IActionResult> CheckIn(int id, [FromBody] FieldPositionInput position, CancellationToken ct) =>
        this.ToActionResult(await field.CheckInAsync(id, position, ct));

    [HttpPost("{id:int}/check-out"), EnableRateLimiting("attendance")]
    public async Task<IActionResult> CheckOut(int id, [FromBody] FieldPositionInput position, CancellationToken ct) =>
        this.ToActionResult(await field.CheckOutAsync(id, position, ct));
}
