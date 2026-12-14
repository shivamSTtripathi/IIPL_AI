using IIPL.API.Infrastructure;
using IIPL.Application.Authorization;
using IIPL.Application.Employees;
using IIPL.Domain.Organization;
using IIPL.Infrastructure.Authorization;
using IIPL.Shared.Paging;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.API.Controllers;

public sealed record ChangeStatusRequest(EmploymentStatus Status, DateOnly? DateOfExit);

[ApiController]
[Route("api/v1/employees")]
[HasPermission(Permissions.Employees.View)]
public sealed class EmployeesController(IEmployeeService employees) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResult<EmployeeListItem>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] string? search, [FromQuery] int? departmentId, [FromQuery] int? designationId,
        [FromQuery] EmploymentStatus? status, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default) =>
        this.ToActionResult(await employees.ListAsync(new EmployeeFilter(search, departmentId, designationId, status, page, Math.Clamp(pageSize, 1, 100)), ct));

    [HttpGet("{id:int}")]
    [ProducesResponseType<EmployeeDetailDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(int id, CancellationToken ct) => this.ToActionResult(await employees.GetAsync(id, ct));

    [HttpPost, HasPermission(Permissions.Employees.Manage)]
    [ProducesResponseType(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(CreateEmployeeInput input, CancellationToken ct)
    {
        var result = await employees.CreateAsync(input, ct);
        return result.IsSuccess ? CreatedAtAction(nameof(Get), new { id = result.Value }, new { id = result.Value }) : this.Problem(result.Error);
    }

    [HttpPut("{id:int}"), HasPermission(Permissions.Employees.Manage)]
    public async Task<IActionResult> Update(int id, EmployeeInput input, CancellationToken ct) => this.ToActionResult(await employees.UpdateAsync(id, input, ct));

    [HttpPut("{id:int}/roles"), HasPermission(Permissions.Employees.Manage)]
    public async Task<IActionResult> SetRoles(int id, IReadOnlyList<string> roles, CancellationToken ct) => this.ToActionResult(await employees.SetRolesAsync(id, roles, ct));

    [HttpPut("{id:int}/status"), HasPermission(Permissions.Employees.Manage)]
    public async Task<IActionResult> ChangeStatus(int id, ChangeStatusRequest request, CancellationToken ct) =>
        this.ToActionResult(await employees.ChangeStatusAsync(id, request.Status, request.DateOfExit, ct));

    [HttpGet("lookups")]
    [ProducesResponseType<EmployeeLookups>(StatusCodes.Status200OK)]
    public async Task<EmployeeLookups> Lookups(CancellationToken ct) => await employees.GetLookupsAsync(ct);
}
