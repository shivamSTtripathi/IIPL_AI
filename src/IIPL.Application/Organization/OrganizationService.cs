using System.Globalization;
using FluentValidation;
using IIPL.Application.Abstractions;
using IIPL.Application.Common;
using IIPL.Domain.Organization;
using IIPL.Shared.Results;
using Microsoft.EntityFrameworkCore;

namespace IIPL.Application.Organization;

public sealed record BranchDto(int Id, string Code, string Name, string? Address, bool IsActive, int DepartmentCount);
public sealed record BranchInput(int? Id, string Code, string Name, string? Address, byte[]? RowVersion = null);

public sealed record DepartmentDto(int Id, string Code, string Name, string? Description, int? BranchId, string? BranchName, bool IsActive, int EmployeeCount);
public sealed record DepartmentInput(int? Id, string Code, string Name, int? BranchId, string? Description, byte[]? RowVersion = null);

public sealed record DesignationDto(int Id, string Name, string? Description, bool IsActive, int EmployeeCount);
public sealed record DesignationInput(int? Id, string Name, string? Description, byte[]? RowVersion = null);

public sealed record LookupItem(int Id, string Name);

public sealed class BranchInputValidator : AbstractValidator<BranchInput>
{
    public BranchInputValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(20).Matches("^[A-Za-z0-9-]+$").WithMessage("Code may contain letters, digits and hyphens only.");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Address).MaximumLength(300);
    }
}

public sealed class DepartmentInputValidator : AbstractValidator<DepartmentInput>
{
    public DepartmentInputValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(20).Matches("^[A-Za-z0-9-]+$").WithMessage("Code may contain letters, digits and hyphens only.");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Description).MaximumLength(300);
    }
}

public sealed class DesignationInputValidator : AbstractValidator<DesignationInput>
{
    public DesignationInputValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Description).MaximumLength(300);
    }
}

public interface IOrganizationService
{
    Task<IReadOnlyList<BranchDto>> ListBranchesAsync(CancellationToken cancellationToken = default);
    Task<Result<int>> SaveBranchAsync(BranchInput input, CancellationToken cancellationToken = default);
    Task<Result> SetBranchActiveAsync(int id, bool isActive, CancellationToken cancellationToken = default);
    Task<Result> DeleteBranchAsync(int id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DepartmentDto>> ListDepartmentsAsync(CancellationToken cancellationToken = default);
    Task<Result<int>> SaveDepartmentAsync(DepartmentInput input, CancellationToken cancellationToken = default);
    Task<Result> SetDepartmentActiveAsync(int id, bool isActive, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DesignationDto>> ListDesignationsAsync(CancellationToken cancellationToken = default);
    Task<Result<int>> SaveDesignationAsync(DesignationInput input, CancellationToken cancellationToken = default);
    Task<Result> SetDesignationActiveAsync(int id, bool isActive, CancellationToken cancellationToken = default);
}

/// <summary>Branches, departments and designations (SRS 3.3).</summary>
public sealed class OrganizationService(
    IApplicationDbContext db,
    IAuditService audit,
    IValidator<BranchInput> branchValidator,
    IValidator<DepartmentInput> departmentValidator,
    IValidator<DesignationInput> designationValidator) : IOrganizationService
{
    // ---------------------------------------------------------------- branches

    public async Task<IReadOnlyList<BranchDto>> ListBranchesAsync(CancellationToken cancellationToken = default) =>
        await db.Branches.AsNoTracking()
            .OrderBy(b => b.Name)
            .Select(b => new BranchDto(b.Id, b.Code, b.Name, b.Address, b.IsActive, db.Departments.Count(d => d.BranchId == b.Id)))
            .ToListAsync(cancellationToken);

    public async Task<Result<int>> SaveBranchAsync(BranchInput input, CancellationToken cancellationToken = default)
    {
        if (await branchValidator.ValidateToErrorAsync(input, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var code = input.Code.Trim().ToUpperInvariant();
        var name = input.Name.Trim();
        if (await db.Branches.AnyAsync(b => b.Id != input.Id && (b.Code == code || b.Name == name), cancellationToken))
        {
            return Error.Conflict("Branch.Duplicate", "A branch with this code or name already exists.");
        }

        Branch branch;
        if (input.Id is { } id)
        {
            var existing = await db.Branches.FirstOrDefaultAsync(b => b.Id == id, cancellationToken);
            if (existing is null)
            {
                return CommonErrors.NotFound(nameof(Branch), id);
            }

            branch = existing;
            SetOriginalRowVersion(branch, input.RowVersion);
            var old = new { branch.Code, branch.Name, branch.Address };
            branch.Update(code, name, input.Address);
            audit.Add("Branch.Updated", nameof(Branch), Id(id), old, new { branch.Code, branch.Name, branch.Address });
        }
        else
        {
            branch = new Branch(code, name, input.Address);
            db.Branches.Add(branch);
        }

        return await SaveAsync(() => branch.Id, input.Id is null ? () => audit.Add("Branch.Created", nameof(Branch), Id(branch.Id), newValues: input) : null, cancellationToken);
    }

    public async Task<Result> SetBranchActiveAsync(int id, bool isActive, CancellationToken cancellationToken = default)
    {
        var branch = await db.Branches.FirstOrDefaultAsync(b => b.Id == id, cancellationToken);
        if (branch is null)
        {
            return CommonErrors.NotFound(nameof(Branch), id);
        }

        if (!isActive && await db.Departments.AnyAsync(d => d.BranchId == id && d.IsActive, cancellationToken))
        {
            return Error.Conflict("Branch.InUse", "Deactivate or move this branch's active departments first.");
        }

        branch.SetActive(isActive);
        audit.Add(isActive ? "Branch.Activated" : "Branch.Deactivated", nameof(Branch), Id(id));
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result> DeleteBranchAsync(int id, CancellationToken cancellationToken = default)
    {
        var branch = await db.Branches.FirstOrDefaultAsync(b => b.Id == id, cancellationToken);
        if (branch is null)
        {
            return CommonErrors.NotFound(nameof(Branch), id);
        }

        var hasDepts = await db.Departments.AnyAsync(d => d.BranchId == id, cancellationToken);
        var hasEmployees = await db.Employees.AnyAsync(e => e.BranchId == id && e.Status != EmploymentStatus.Exited, cancellationToken);
        var hasOffices = await db.OfficeLocations.AnyAsync(o => o.BranchId == id, cancellationToken);
        if (hasDepts || hasEmployees || hasOffices)
        {
            return Error.Conflict("Branch.InUse", "Reassign or remove departments, employees, and office locations linked to this branch before deleting it.");
        }

        db.Branches.Remove(branch);
        audit.Add("Branch.Deleted", nameof(Branch), Id(id), new { branch.Code, branch.Name });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    // ---------------------------------------------------------------- departments

    public async Task<IReadOnlyList<DepartmentDto>> ListDepartmentsAsync(CancellationToken cancellationToken = default) =>
        await db.Departments.AsNoTracking()
            .OrderBy(d => d.Name)
            .Select(d => new DepartmentDto(d.Id, d.Code, d.Name, d.Description, d.BranchId, d.Branch != null ? d.Branch.Name : null, d.IsActive,
                db.Employees.Count(e => e.DepartmentId == d.Id && e.Status != EmploymentStatus.Exited)))
            .ToListAsync(cancellationToken);

    public async Task<Result<int>> SaveDepartmentAsync(DepartmentInput input, CancellationToken cancellationToken = default)
    {
        if (await departmentValidator.ValidateToErrorAsync(input, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var code = input.Code.Trim().ToUpperInvariant();
        var name = input.Name.Trim();
        if (await db.Departments.AnyAsync(d => d.Id != input.Id && (d.Code == code || d.Name == name), cancellationToken))
        {
            return Error.Conflict("Department.Duplicate", "A department with this code or name already exists.");
        }

        if (input.BranchId is { } branchId && !await db.Branches.AnyAsync(b => b.Id == branchId && b.IsActive, cancellationToken))
        {
            return Error.Validation("Department.InvalidBranch", "Select an active branch.");
        }

        Department department;
        if (input.Id is { } id)
        {
            var existing = await db.Departments.FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
            if (existing is null)
            {
                return CommonErrors.NotFound(nameof(Department), id);
            }

            department = existing;
            SetOriginalRowVersion(department, input.RowVersion);
            var old = new { department.Code, department.Name, department.BranchId, department.Description };
            department.Update(code, name, input.BranchId, input.Description);
            audit.Add("Department.Updated", nameof(Department), Id(id), old, new { department.Code, department.Name, department.BranchId, department.Description });
        }
        else
        {
            department = new Department(code, name, input.BranchId, input.Description);
            db.Departments.Add(department);
        }

        return await SaveAsync(() => department.Id, input.Id is null ? () => audit.Add("Department.Created", nameof(Department), Id(department.Id), newValues: input) : null, cancellationToken);
    }

    public async Task<Result> SetDepartmentActiveAsync(int id, bool isActive, CancellationToken cancellationToken = default)
    {
        var department = await db.Departments.FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (department is null)
        {
            return CommonErrors.NotFound(nameof(Department), id);
        }

        if (!isActive && await db.Employees.AnyAsync(e => e.DepartmentId == id && e.Status != EmploymentStatus.Exited, cancellationToken))
        {
            return Error.Conflict("Department.InUse", "This department still has active employees (FR-044).");
        }

        department.SetActive(isActive);
        audit.Add(isActive ? "Department.Activated" : "Department.Deactivated", nameof(Department), Id(id));
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    // ---------------------------------------------------------------- designations

    public async Task<IReadOnlyList<DesignationDto>> ListDesignationsAsync(CancellationToken cancellationToken = default) =>
        await db.Designations.AsNoTracking()
            .OrderBy(d => d.Name)
            .Select(d => new DesignationDto(d.Id, d.Name, d.Description, d.IsActive,
                db.Employees.Count(e => e.DesignationId == d.Id && e.Status != EmploymentStatus.Exited)))
            .ToListAsync(cancellationToken);

    public async Task<Result<int>> SaveDesignationAsync(DesignationInput input, CancellationToken cancellationToken = default)
    {
        if (await designationValidator.ValidateToErrorAsync(input, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var name = input.Name.Trim();
        if (await db.Designations.AnyAsync(d => d.Id != input.Id && d.Name == name, cancellationToken))
        {
            return Error.Conflict("Designation.Duplicate", "A designation with this name already exists.");
        }

        Designation designation;
        if (input.Id is { } id)
        {
            var existing = await db.Designations.FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
            if (existing is null)
            {
                return CommonErrors.NotFound(nameof(Designation), id);
            }

            designation = existing;
            SetOriginalRowVersion(designation, input.RowVersion);
            var old = new { designation.Name, designation.Description };
            designation.Update(name, input.Description);
            audit.Add("Designation.Updated", nameof(Designation), Id(id), old, new { designation.Name, designation.Description });
        }
        else
        {
            designation = new Designation(name, input.Description);
            db.Designations.Add(designation);
        }

        return await SaveAsync(() => designation.Id, input.Id is null ? () => audit.Add("Designation.Created", nameof(Designation), Id(designation.Id), newValues: input) : null, cancellationToken);
    }

    public async Task<Result> SetDesignationActiveAsync(int id, bool isActive, CancellationToken cancellationToken = default)
    {
        var designation = await db.Designations.FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (designation is null)
        {
            return CommonErrors.NotFound(nameof(Designation), id);
        }

        if (!isActive && await db.Employees.AnyAsync(e => e.DesignationId == id && e.Status != EmploymentStatus.Exited, cancellationToken))
        {
            return Error.Conflict("Designation.InUse", "This designation is still assigned to active employees (FR-044).");
        }

        designation.SetActive(isActive);
        audit.Add(isActive ? "Designation.Activated" : "Designation.Deactivated", nameof(Designation), Id(id));
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    // ---------------------------------------------------------------- helpers

    private static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);

    private void SetOriginalRowVersion(Domain.Common.AuditableEntity entity, byte[]? rowVersion)
    {
        if (rowVersion is { Length: > 0 } && db is DbContext ctx)
        {
            ctx.Entry(entity).Property(e => e.RowVersion).OriginalValue = rowVersion;
        }
    }

    /// <summary>Saves; for new entities saves first so the generated id can be audited, then saves the audit entry.</summary>
    private async Task<Result<int>> SaveAsync(Func<int> getId, Action? afterInsertAudit, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            if (afterInsertAudit is not null)
            {
                afterInsertAudit();
                await db.SaveChangesAsync(cancellationToken);
            }

            return getId();
        }
        catch (DbUpdateConcurrencyException)
        {
            return CommonErrors.ConcurrencyConflict;
        }
    }
}
