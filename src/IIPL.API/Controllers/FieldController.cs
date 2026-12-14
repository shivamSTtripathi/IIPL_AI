using IIPL.API.Infrastructure;
using IIPL.Application.Authorization;
using IIPL.Application.Field;
using IIPL.Domain.Field;
using IIPL.Infrastructure.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace IIPL.API.Controllers;

public sealed record ReasonRequest(string? Reason);
public sealed record ReviewRequest(bool Approved, string? Comment);

[ApiController]
[Route("api/v1/field-assignments")]
public sealed class FieldController(IFieldService field) : ControllerBase
{
    [HttpGet("mine"), HasPermission(Permissions.Field.Perform)]
    public async Task<IActionResult> Mine(bool includeHistory = false, CancellationToken ct = default) => this.ToActionResult(await field.ListMineAsync(includeHistory, ct));

    [HttpGet, HasPermission(Permissions.Field.Assign)]
    public async Task<IActionResult> List(DateOnly? from, DateOnly? to, FieldAssignmentStatus? status, int? employeeId, CancellationToken ct) =>
        this.ToActionResult(await field.ListManagedAsync(new FieldAssignmentFilter(from, to, status, employeeId), ct));

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id, CancellationToken ct) => this.ToActionResult(await field.GetAsync(id, ct));

    [HttpPost, HasPermission(Permissions.Field.Assign)]
    public async Task<IActionResult> Create(FieldAssignmentInput input, CancellationToken ct)
    {
        var result = await field.CreateAsync(input, ct);
        return result.IsSuccess ? CreatedAtAction(nameof(Get), new { id = result.Value }, new { id = result.Value }) : this.Problem(result.Error);
    }

    [HttpPost("{id:int}/accept"), HasPermission(Permissions.Field.Perform)]
    public async Task<IActionResult> Accept(int id, CancellationToken ct) => this.ToActionResult(await field.AcceptAsync(id, ct));

    [HttpPost("{id:int}/decline"), HasPermission(Permissions.Field.Perform)]
    public async Task<IActionResult> Decline(int id, ReasonRequest request, CancellationToken ct) => this.ToActionResult(await field.DeclineAsync(id, request.Reason ?? string.Empty, ct));

    [HttpPost("{id:int}/cancel"), HasPermission(Permissions.Field.Assign)]
    public async Task<IActionResult> Cancel(int id, ReasonRequest request, CancellationToken ct) => this.ToActionResult(await field.CancelAsync(id, request.Reason, ct));

    [HttpPost("{id:int}/check-in"), HasPermission(Permissions.Field.Perform), EnableRateLimiting("attendance")]
    public async Task<IActionResult> CheckIn(int id, FieldPositionInput position, CancellationToken ct) => this.ToActionResult(await field.CheckInAsync(id, position, ct));

    [HttpPost("{id:int}/check-out"), HasPermission(Permissions.Field.Perform), EnableRateLimiting("attendance")]
    public async Task<IActionResult> CheckOut(int id, FieldPositionInput position, CancellationToken ct) => this.ToActionResult(await field.CheckOutAsync(id, position, ct));

    [HttpPost("{id:int}/review"), HasPermission(Permissions.Field.Review)]
    public async Task<IActionResult> Review(int id, ReviewRequest request, CancellationToken ct) => this.ToActionResult(await field.ReviewAsync(id, request.Approved, request.Comment, ct));
}
