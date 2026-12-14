using IIPL.API.Infrastructure;
using IIPL.Application.Authorization;
using IIPL.Application.Organization;
using IIPL.Infrastructure.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.API.Controllers;

[ApiController]
[Route("api/v1/departments")]
[HasPermission(Permissions.Organization.View)]
public sealed class DepartmentsController(IOrganizationService organization) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<DepartmentDto>> List(CancellationToken ct) => await organization.ListDepartmentsAsync(ct);

    [HttpPost, HasPermission(Permissions.Organization.Manage)]
    public async Task<IActionResult> Save(DepartmentInput input, CancellationToken ct) => this.ToActionResult(await organization.SaveDepartmentAsync(input, ct));

    [HttpGet("~/api/v1/designations")]
    public async Task<IReadOnlyList<DesignationDto>> Designations(CancellationToken ct) => await organization.ListDesignationsAsync(ct);

    [HttpGet("~/api/v1/branches")]
    public async Task<IReadOnlyList<BranchDto>> Branches(CancellationToken ct) => await organization.ListBranchesAsync(ct);
}
