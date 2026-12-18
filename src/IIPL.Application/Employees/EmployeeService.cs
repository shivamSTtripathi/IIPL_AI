using System.Globalization;
using FluentValidation;
using IIPL.Application.Abstractions;
using IIPL.Application.Authorization;
using IIPL.Application.Common;
using IIPL.Application.Organization;
using IIPL.Domain.Organization;
using IIPL.Shared.Paging;
using IIPL.Shared.Results;
using IIPL.Shared.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace IIPL.Application.Employees;

public sealed class EmployeeOptions
{
    public const string SectionName = "Employees";

    /// <summary>Employee code prefix, e.g. "IIPL-" gives IIPL-0001.</summary>
    public string CodePrefix { get; set; } = "IIPL-";
    public int CodeDigits { get; set; } = 4;
}

public sealed record EmployeeListItem(int Id, string EmployeeCode, string FullName, string Email, string? Mobile, string Department, string Designation,
    string? ManagerName, EmploymentStatus Status, bool HasLogin, bool IsSampleData);

public sealed record EmployeeFilter(string? Search, int? DepartmentId, int? DesignationId, EmploymentStatus? Status, int Page = 1, int PageSize = 20);

public sealed record EmployeeDetailDto(
    int Id, string EmployeeCode, string FirstName, string LastName, string Email, string? Mobile, string? EmergencyContact,
    DateOnly DateOfJoining, DateOnly? DateOfExit, EmploymentType EmploymentType, EmploymentStatus Status,
    int DepartmentId, string Department, int DesignationId, string Designation, int? BranchId, int? ManagerId, string? ManagerName,
    int ShiftId, int AttendancePolicyId, int? OfficeLocationId, int? UserId, string? UserName, bool? AccountActive, IReadOnlyList<string> Roles,
    bool IsSampleData, byte[] RowVersion, DateOnly? DateOfBirth = null);

public sealed record EmployeeInput(
    string FirstName, string? LastName, string Email, string? Mobile, DateOnly DateOfJoining, EmploymentType EmploymentType,
    int DepartmentId, int DesignationId, int? BranchId, int? ManagerId, int ShiftId, int AttendancePolicyId, int? OfficeLocationId,
    byte[]? RowVersion = null, DateOnly? DateOfBirth = null, bool UpdateDateOfBirth = false, string? UserName = null);

public sealed record CreateEmployeeInput(EmployeeInput Employee, string InitialPassword, IReadOnlyList<string> Roles);

public sealed record EmployeeLookups(
    IReadOnlyList<LookupItem> Departments, IReadOnlyList<LookupItem> Designations, IReadOnlyList<LookupItem> Branches,
    IReadOnlyList<LookupItem> Shifts, IReadOnlyList<LookupItem> Policies, IReadOnlyList<LookupItem> Offices, IReadOnlyList<LookupItem> Managers,
    IReadOnlyList<string> Roles);

public sealed class EmployeeInputValidator : AbstractValidator<EmployeeInput>
{
    public EmployeeInputValidator()
    {
        RuleFor(x => x.FirstName).NotEmpty().MaximumLength(60);
        RuleFor(x => x.LastName).MaximumLength(60);
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(256);
        RuleFor(x => x.UserName).MaximumLength(100).Matches(@"^[A-Za-z0-9@._-]+$")
            .When(x => !string.IsNullOrWhiteSpace(x.UserName))
            .WithMessage("Sign-in username may contain letters, digits, @, ., _ and - only.");
        RuleFor(x => x.Mobile).MaximumLength(20).Matches(@"^\+?[0-9 -]{7,20}$").When(x => !string.IsNullOrWhiteSpace(x.Mobile))
            .WithMessage("Enter a valid mobile number.");
        RuleFor(x => x.DateOfJoining).GreaterThan(new DateOnly(1980, 1, 1));
        RuleFor(x => x.EmploymentType).IsInEnum();
        RuleFor(x => x.DepartmentId).GreaterThan(0).WithMessage("Select a department.");
        RuleFor(x => x.DesignationId).GreaterThan(0).WithMessage("Select a designation.");
        RuleFor(x => x.ShiftId).GreaterThan(0).WithMessage("Select a shift.");
        RuleFor(x => x.AttendancePolicyId).GreaterThan(0).WithMessage("Select an attendance policy.");
        RuleFor(x => x.DateOfBirth).GreaterThanOrEqualTo(Employee.MinDateOfBirth).When(x => x.DateOfBirth is not null)
            .WithMessage("Date of birth must be on or after 01-01-1940.");
    }
}

public sealed class CreateEmployeeInputValidator : AbstractValidator<CreateEmployeeInput>
{
    public CreateEmployeeInputValidator()
    {
        RuleFor(x => x.Employee).SetValidator(new EmployeeInputValidator());
        RuleFor(x => x.InitialPassword).NotEmpty().MinimumLength(8).MaximumLength(100)
            .Matches("[A-Z]").WithMessage("Password needs an upper-case letter.")
            .Matches("[a-z]").WithMessage("Password needs a lower-case letter.")
            .Matches("[0-9]").WithMessage("Password needs a digit.")
            .Matches("[^A-Za-z0-9]").WithMessage("Password needs a symbol.");
        RuleFor(x => x.Roles).NotEmpty().WithMessage("Select at least one role.");
    }
}

public interface IEmployeeService
{
    Task<Result<PagedResult<EmployeeListItem>>> ListAsync(EmployeeFilter filter, CancellationToken cancellationToken = default);
    Task<Result<EmployeeDetailDto>> GetAsync(int id, CancellationToken cancellationToken = default);
    Task<Result<int>> CreateAsync(CreateEmployeeInput input, CancellationToken cancellationToken = default);
    Task<Result> UpdateAsync(int id, EmployeeInput input, CancellationToken cancellationToken = default);
    Task<Result> SetRolesAsync(int id, IReadOnlyList<string> roles, CancellationToken cancellationToken = default);
    Task<Result> ChangeStatusAsync(int id, EmploymentStatus status, DateOnly? dateOfExit, CancellationToken cancellationToken = default);
    Task<Result> ResetPasswordAsync(int id, string newPassword, CancellationToken cancellationToken = default);
    Task<Result> UpdateMyContactAsync(string? mobile, string? emergencyContact, CancellationToken cancellationToken = default);
    Task<Result> UpdateMyNameAsync(string firstName, string? lastName, CancellationToken cancellationToken = default);
    Task<EmployeeLookups> GetLookupsAsync(CancellationToken cancellationToken = default);
    Task<string> PreviewNextCodeAsync(CancellationToken cancellationToken = default);
}

/// <summary>Employee onboarding and profile management (SRS 3.4).</summary>
public sealed class EmployeeService(
    IApplicationDbContext db,
    ICurrentUser currentUser,
    IIdentityService identity,
    IPermissionService permissions,
    IDataScopeService dataScope,
    IAuditService audit,
    IValidator<EmployeeInput> employeeValidator,
    IValidator<CreateEmployeeInput> createValidator,
    IOptions<EmployeeOptions> options,
    TimeProvider clock) : IEmployeeService
{
    public async Task<Result<PagedResult<EmployeeListItem>>> ListAsync(EmployeeFilter filter, CancellationToken cancellationToken = default)
    {
        var scope = await GetEmployeeScopeAsync(cancellationToken);
        if (scope.Level == DataScopeLevel.None)
        {
            return CommonErrors.OutOfScope;
        }

        var query = dataScope.Apply(db.Employees.AsNoTracking(), scope);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var s = filter.Search.Trim();
            query = query.Where(e => e.FirstName.Contains(s) || e.LastName.Contains(s) || e.EmployeeCode.Contains(s) || e.Email.Contains(s));
        }

        if (filter.DepartmentId is { } dep)
        {
            query = query.Where(e => e.DepartmentId == dep);
        }

        if (filter.DesignationId is { } des)
        {
            query = query.Where(e => e.DesignationId == des);
        }

        if (filter.Status is { } status)
        {
            query = query.Where(e => e.Status == status);
        }

        var page = new PageRequest(filter.Page, filter.PageSize);
        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderBy(e => e.EmployeeCode)
            .Skip(page.Skip)
            .Take(page.SafePageSize)
            .Select(e => new EmployeeListItem(e.Id, e.EmployeeCode, (e.FirstName + " " + e.LastName).Trim(), e.Email, e.Mobile,
                e.Department!.Name, e.Designation!.Name, e.Manager != null ? (e.Manager.FirstName + " " + e.Manager.LastName).Trim() : null,
                e.Status, e.UserId != null, e.IsSampleData))
            .ToListAsync(cancellationToken);

        return new PagedResult<EmployeeListItem>(items, page.SafePage, page.SafePageSize, total);
    }

    public async Task<Result<EmployeeDetailDto>> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        if (currentUser.EmployeeId != id)
        {
            var scope = await GetEmployeeScopeAsync(cancellationToken);
            if (!await dataScope.Apply(db.Employees.AsNoTracking(), scope).AnyAsync(e => e.Id == id, cancellationToken))
            {
                return CommonErrors.OutOfScope;
            }
        }

        var e = await db.Employees.AsNoTracking()
            .Include(x => x.Department).Include(x => x.Designation).Include(x => x.Manager)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (e is null)
        {
            return CommonErrors.NotFound(nameof(Employee), id);
        }

        var account = e.UserId is { } uid ? await identity.GetAccountAsync(uid, cancellationToken) : null;
        return new EmployeeDetailDto(e.Id, e.EmployeeCode, e.FirstName, e.LastName, e.Email, e.Mobile, e.EmergencyContact, e.DateOfJoining, e.DateOfExit,
            e.EmploymentType, e.Status, e.DepartmentId, e.Department!.Name, e.DesignationId, e.Designation!.Name, e.BranchId, e.ManagerId, e.Manager?.FullName,
            e.ShiftId, e.AttendancePolicyId, e.OfficeLocationId, e.UserId, account?.UserName, account?.IsActive, account?.Roles ?? [], e.IsSampleData, e.RowVersion, e.DateOfBirth);
    }

    public async Task<Result<int>> CreateAsync(CreateEmployeeInput input, CancellationToken cancellationToken = default)
    {
        if (await createValidator.ValidateToErrorAsync(input, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        if (FutureBirthDate(input.Employee.DateOfBirth) is { } badBirthDate)
        {
            return badBirthDate;
        }

        if (await CheckRoleGrantAsync(input.Roles, cancellationToken) is { } roleError)
        {
            return roleError;
        }

        var e = input.Employee;
        var email = e.Email.Trim().ToLowerInvariant();
        if (await db.Employees.AnyAsync(x => x.Email == email, cancellationToken))
        {
            return Error.Conflict("Employee.DuplicateEmail", "An employee with this email already exists.");
        }

        if (await ValidateReferencesAsync(e, null, cancellationToken) is { } refError)
        {
            return refError;
        }

        var roles = input.Roles.Contains(SystemRoles.Employee) ? input.Roles : [.. input.Roles, SystemRoles.Employee];
        try
        {
            // Employee and login account are created in one transaction: either both exist or neither does.
            return await db.ExecuteInTransactionAsync<Result<int>>(async ct =>
            {
                var code = await PreviewNextCodeAsync(ct);
                var employee = new Employee(code, e.FirstName, e.LastName ?? string.Empty, email, e.Mobile, e.DateOfJoining, e.DepartmentId, e.DesignationId,
                    e.BranchId, e.EmploymentType, e.ShiftId, e.AttendancePolicyId, e.OfficeLocationId);
                employee.SetManager(e.ManagerId);
                if (e.DateOfBirth is not null)
                {
                    employee.SetDateOfBirth(e.DateOfBirth, IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime));
                }

                db.Employees.Add(employee);
                await db.SaveChangesAsync(ct);

                var userName = string.IsNullOrWhiteSpace(e.UserName) ? email : e.UserName.Trim().ToLowerInvariant();
                var user = await identity.CreateUserAsync(userName, email, input.InitialPassword, employee.FullName, roles, mustChangePassword: true, ct);
                if (user.IsFailure)
                {
                    throw new AccountCreationException(user.Error);
                }

                employee.LinkUser(user.Value);
                audit.Add("Employee.Created", nameof(Employee), Id(employee.Id), newValues: new { employee.EmployeeCode, employee.FullName, employee.Email, Roles = roles });
                await db.SaveChangesAsync(ct);
                return employee.Id;
            }, cancellationToken);
        }
        catch (AccountCreationException ex)
        {
            if (db is DbContext ctx)
            {
                ctx.ChangeTracker.Clear();
            }

            return ex.Error;
        }
    }

    private Error? FutureBirthDate(DateOnly? dateOfBirth) =>
        dateOfBirth is { } dob && dob >= IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime)
            ? Error.Validation("Employee.DateOfBirth", "Date of birth must be in the past.")
            : null;

    private sealed class AccountCreationException(Error error) : Exception(error.Message)
    {
        public Error Error { get; } = error;
    }

    public async Task<Result> UpdateAsync(int id, EmployeeInput input, CancellationToken cancellationToken = default)
    {
        if (await employeeValidator.ValidateToErrorAsync(input, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        if (input.UpdateDateOfBirth && FutureBirthDate(input.DateOfBirth) is { } badBirthDate)
        {
            return badBirthDate;
        }

        var employee = await db.Employees.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (employee is null)
        {
            return CommonErrors.NotFound(nameof(Employee), id);
        }

        var email = input.Email.Trim().ToLowerInvariant();
        if (await db.Employees.AnyAsync(x => x.Id != id && x.Email == email, cancellationToken))
        {
            return Error.Conflict("Employee.DuplicateEmail", "An employee with this email already exists.");
        }

        if (await ValidateReferencesAsync(input, id, cancellationToken) is { } refError)
        {
            return refError;
        }

        UserAccountInfo? linkedAccount = null;
        string? targetUserName = null;
        if (employee.UserId is { } checkUserId)
        {
            linkedAccount = await identity.GetAccountAsync(checkUserId, cancellationToken);
            if (linkedAccount is not null)
            {
                targetUserName = !string.IsNullOrWhiteSpace(input.UserName)
                    ? input.UserName.Trim().ToLowerInvariant()
                    : string.Equals(linkedAccount.UserName, employee.Email, StringComparison.OrdinalIgnoreCase)
                        ? email
                        : linkedAccount.UserName;
            }
        }

        if (input.RowVersion is { Length: > 0 } && db is DbContext ctx)
        {
            ctx.Entry(employee).Property(x => x.RowVersion).OriginalValue = input.RowVersion;
        }

        var old = Snapshot(employee);
        employee.UpdateProfile(input.FirstName, input.LastName ?? string.Empty, email, input.Mobile, input.DateOfJoining, input.EmploymentType);
        employee.Assign(input.DepartmentId, input.DesignationId, input.BranchId, input.ShiftId, input.AttendancePolicyId, input.OfficeLocationId);
        employee.SetManager(input.ManagerId);
        audit.Add("Employee.Updated", nameof(Employee), Id(id), old, Snapshot(employee));
        if (input.UpdateDateOfBirth && input.DateOfBirth != employee.DateOfBirth)
        {
            // Only callers that send the field (the web form) change it; the value itself is personal data and stays out of the audit log.
            employee.SetDateOfBirth(input.DateOfBirth, IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime));
            audit.Add("Employee.DateOfBirthChanged", nameof(Employee), Id(id), newValues: new { HasDateOfBirth = input.DateOfBirth is not null });
        }

        try
        {
            return await db.ExecuteInTransactionAsync<Result>(async ct =>
            {
                await db.SaveChangesAsync(ct);
                if (employee.UserId is { } linkedUserId)
                {
                    if (targetUserName is not null)
                    {
                        var signIn = await identity.UpdateSignInAsync(linkedUserId, targetUserName, email, ct);
                        if (signIn.IsFailure)
                        {
                            throw new AccountCreationException(signIn.Error);
                        }

                        if (linkedAccount is not null && !string.Equals(linkedAccount.UserName, targetUserName, StringComparison.OrdinalIgnoreCase))
                        {
                            await audit.WriteAsync("Employee.UserNameChanged", nameof(Employee), Id(id),
                                oldValues: new { UserName = linkedAccount.UserName }, newValues: new { UserName = targetUserName }, cancellationToken: ct);
                        }
                    }

                    await identity.SetDisplayNameAsync(linkedUserId, employee.FullName, ct);
                }

                return Result.Success();
            }, cancellationToken);
        }
        catch (AccountCreationException ex)
        {
            if (db is DbContext errCtx)
            {
                errCtx.ChangeTracker.Clear();
            }

            return ex.Error;
        }
        catch (DbUpdateConcurrencyException)
        {
            return CommonErrors.ConcurrencyConflict;
        }
    }

    public async Task<Result> SetRolesAsync(int id, IReadOnlyList<string> roles, CancellationToken cancellationToken = default)
    {
        if (roles.Count == 0)
        {
            return Error.Validation("Employee.RolesRequired", "Select at least one role.");
        }

        var employee = await db.Employees.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (employee?.UserId is not { } userId)
        {
            return CommonErrors.NotFound(nameof(Employee), id);
        }

        var current = await identity.GetAccountAsync(userId, cancellationToken);
        var touched = roles.Union(current?.Roles ?? []).ToList();
        if (await CheckRoleGrantAsync(touched.Where(r => !(current?.Roles.Contains(r) ?? false) || !roles.Contains(r)).ToList(), cancellationToken) is { } roleError)
        {
            return roleError;
        }

        var result = await identity.SetRolesAsync(userId, roles, cancellationToken);
        if (result.IsSuccess)
        {
            permissions.InvalidateCache();
            await audit.WriteAsync("Employee.RolesChanged", nameof(Employee), Id(id), current?.Roles, roles, cancellationToken: cancellationToken);
        }

        return result;
    }

    public async Task<Result> ChangeStatusAsync(int id, EmploymentStatus status, DateOnly? dateOfExit, CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(status))
        {
            return Error.Validation("Employee.InvalidStatus", "Invalid employment status.");
        }

        var employee = await db.Employees.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (employee is null)
        {
            return CommonErrors.NotFound(nameof(Employee), id);
        }

        if (employee.Id == currentUser.EmployeeId)
        {
            return Error.Validation("Employee.SelfStatus", "You cannot change your own employment status.");
        }

        var old = employee.Status;
        employee.ChangeStatus(status, dateOfExit);
        audit.Add("Employee.StatusChanged", nameof(Employee), Id(id), new { Status = old }, new { Status = status, DateOfExit = dateOfExit });
        await db.SaveChangesAsync(cancellationToken);

        if (employee.UserId is { } userId)
        {
            // Exited and suspended employees cannot sign in (FR-011, FR-065).
            var active = status is not (EmploymentStatus.Exited or EmploymentStatus.Suspended);
            var r = await identity.SetActiveAsync(userId, active, cancellationToken);
            if (r.IsFailure)
            {
                return r;
            }
        }

        return Result.Success();
    }

    public async Task<Result> ResetPasswordAsync(int id, string newPassword, CancellationToken cancellationToken = default)
    {
        var employee = await db.Employees.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (employee?.UserId is not { } userId)
        {
            return CommonErrors.NotFound(nameof(Employee), id);
        }

        var account = await identity.GetAccountAsync(userId, cancellationToken);
        if (await CheckRoleGrantAsync(account?.Roles ?? [], cancellationToken) is { } roleError)
        {
            return roleError;
        }

        var result = await identity.ResetPasswordAsync(userId, newPassword, cancellationToken);
        if (result.IsSuccess)
        {
            await audit.WriteAsync("Employee.PasswordReset", nameof(Employee), Id(id), cancellationToken: cancellationToken);
        }

        return result;
    }

    public async Task<Result> UpdateMyContactAsync(string? mobile, string? emergencyContact, CancellationToken cancellationToken = default)
    {
        if (currentUser.EmployeeId is not { } id)
        {
            return CommonErrors.NoEmployeeProfile;
        }

        if (mobile is { Length: > 20 } || emergencyContact is { Length: > 150 })
        {
            return Error.Validation("Employee.ContactTooLong", "Mobile must be at most 20 characters and emergency contact at most 150.");
        }

        var employee = await db.Employees.FirstAsync(x => x.Id == id, cancellationToken);
        var old = new { employee.Mobile, employee.EmergencyContact };
        employee.UpdateContact(mobile, emergencyContact);
        audit.Add("Employee.ContactUpdated", nameof(Employee), Id(id), old, new { employee.Mobile, employee.EmergencyContact });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result> UpdateMyNameAsync(string firstName, string? lastName, CancellationToken cancellationToken = default)
    {
        if (currentUser.EmployeeId is not { } id)
        {
            return CommonErrors.NoEmployeeProfile;
        }

        firstName = (firstName ?? string.Empty).Trim();
        lastName = lastName?.Trim();
        if (firstName.Length == 0)
        {
            return Error.Validation("Employee.FirstNameRequired", "First name is required.");
        }

        if (firstName.Length > 60 || lastName is { Length: > 60 })
        {
            return Error.Validation("Employee.NameTooLong", "First and last name must be at most 60 characters each.");
        }

        var employee = await db.Employees.FirstAsync(x => x.Id == id, cancellationToken);
        if (employee.FirstName == firstName && employee.LastName == (lastName ?? string.Empty))
        {
            return Result.Success();
        }

        var old = new { employee.FirstName, employee.LastName };
        employee.Rename(firstName, lastName ?? string.Empty);
        audit.Add("Employee.NameUpdated", nameof(Employee), Id(id), old, new { employee.FirstName, employee.LastName });
        await db.SaveChangesAsync(cancellationToken);
        if (employee.UserId is { } userId)
        {
            await identity.SetDisplayNameAsync(userId, employee.FullName, cancellationToken);
        }

        return Result.Success();
    }

    public async Task<EmployeeLookups> GetLookupsAsync(CancellationToken cancellationToken = default) => new(
        await db.Departments.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Name).Select(x => new LookupItem(x.Id, x.Name)).ToListAsync(cancellationToken),
        await db.Designations.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Name).Select(x => new LookupItem(x.Id, x.Name)).ToListAsync(cancellationToken),
        await db.Branches.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Name).Select(x => new LookupItem(x.Id, x.Name)).ToListAsync(cancellationToken),
        await db.Shifts.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Name).Select(x => new LookupItem(x.Id, x.Name)).ToListAsync(cancellationToken),
        await db.AttendancePolicies.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Name).Select(x => new LookupItem(x.Id, x.Name)).ToListAsync(cancellationToken),
        await db.OfficeLocations.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Name).Select(x => new LookupItem(x.Id, x.Name)).ToListAsync(cancellationToken),
        await db.Employees.AsNoTracking().Where(x => x.Status != EmploymentStatus.Exited).OrderBy(x => x.FirstName)
            .Select(x => new LookupItem(x.Id, x.FirstName + " " + x.LastName + " (" + x.EmployeeCode + ")")).ToListAsync(cancellationToken),
        await identity.GetAllRoleNamesAsync(cancellationToken));

    public async Task<string> PreviewNextCodeAsync(CancellationToken cancellationToken = default)
    {
        var prefix = options.Value.CodePrefix;
        var codes = await db.Employees.IgnoreQueryFilters().AsNoTracking()
            .Where(e => e.EmployeeCode.StartsWith(prefix))
            .Select(e => e.EmployeeCode)
            .ToListAsync(cancellationToken);
        var max = codes
            .Select(c => int.TryParse(c.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0)
            .DefaultIfEmpty(0)
            .Max();
        return prefix + (max + 1).ToString(new string('0', options.Value.CodeDigits), CultureInfo.InvariantCulture);
    }

    // ---------------------------------------------------------------- helpers

    private async Task<DataScope> GetEmployeeScopeAsync(CancellationToken cancellationToken)
    {
        if (currentUser.UserId is { } uid && await permissions.HasPermissionAsync(uid, Permissions.Employees.Manage, cancellationToken))
        {
            return new DataScope(DataScopeLevel.Organization, currentUser.EmployeeId, null);
        }

        return await dataScope.GetAttendanceScopeAsync(cancellationToken);
    }

    /// <summary>Only a Super Administrator may grant or change privileged roles (FR-026).</summary>
    private async Task<Error?> CheckRoleGrantAsync(IEnumerable<string> roles, CancellationToken cancellationToken)
    {
        var all = await identity.GetAllRoleNamesAsync(cancellationToken);
        var list = roles.ToList();
        var unknown = list.Where(r => !all.Contains(r)).ToList();
        if (unknown.Count > 0)
        {
            return Error.Validation("Employee.UnknownRole", $"Unknown role(s): {string.Join(", ", unknown)}.");
        }

        if (list.Any(SystemRoles.Privileged.Contains)
            && !(currentUser.UserId is { } uid && await permissions.HasPermissionAsync(uid, Permissions.System.ManageAdministrators, cancellationToken)))
        {
            return Error.Forbidden("Employee.PrivilegedRole", "Only a Super Administrator can manage administrator accounts.");
        }

        return null;
    }

    private async Task<Error?> ValidateReferencesAsync(EmployeeInput e, int? employeeId, CancellationToken cancellationToken)
    {
        if (!await db.Departments.AnyAsync(x => x.Id == e.DepartmentId && x.IsActive, cancellationToken))
        {
            return Error.Validation("Employee.InvalidDepartment", "Select an active department.");
        }

        if (!await db.Designations.AnyAsync(x => x.Id == e.DesignationId && x.IsActive, cancellationToken))
        {
            return Error.Validation("Employee.InvalidDesignation", "Select an active designation.");
        }

        if (!await db.Shifts.AnyAsync(x => x.Id == e.ShiftId && x.IsActive, cancellationToken))
        {
            return Error.Validation("Employee.InvalidShift", "Select an active shift.");
        }

        if (!await db.AttendancePolicies.AnyAsync(x => x.Id == e.AttendancePolicyId && x.IsActive, cancellationToken))
        {
            return Error.Validation("Employee.InvalidPolicy", "Select an active attendance policy.");
        }

        if (e.OfficeLocationId is { } office && !await db.OfficeLocations.AnyAsync(x => x.Id == office && x.IsActive, cancellationToken))
        {
            return Error.Validation("Employee.InvalidOffice", "Select an active office location.");
        }

        if (e.BranchId is { } branch && !await db.Branches.AnyAsync(x => x.Id == branch && x.IsActive, cancellationToken))
        {
            return Error.Validation("Employee.InvalidBranch", "Select an active branch.");
        }

        if (e.ManagerId is { } managerId)
        {
            if (managerId == employeeId)
            {
                return Error.Validation("Employee.SelfManager", "An employee cannot report to themselves.");
            }

            if (!await db.Employees.AnyAsync(x => x.Id == managerId && x.Status != EmploymentStatus.Exited, cancellationToken))
            {
                return Error.Validation("Employee.InvalidManager", "Select an active manager.");
            }

            if (employeeId is { } id)
            {
                var map = await db.Employees.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.ManagerId, cancellationToken);
                if (EmployeeHierarchy.WouldCreateCycle(id, managerId, map))
                {
                    return Error.Validation("Employee.CircularReporting", "This manager would create a circular reporting line (FR-063).");
                }
            }
        }

        return null;
    }

    private static object Snapshot(Employee e) => new
    {
        e.FirstName, e.LastName, e.Email, e.Mobile, e.DateOfJoining, e.EmploymentType, e.DepartmentId, e.DesignationId, e.BranchId,
        e.ManagerId, e.ShiftId, e.AttendancePolicyId, e.OfficeLocationId,
    };

    private static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);
}
