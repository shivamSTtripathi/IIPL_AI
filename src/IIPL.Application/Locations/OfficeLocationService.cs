using System.Globalization;
using FluentValidation;
using IIPL.Application.Abstractions;
using IIPL.Application.Common;
using IIPL.Domain.Common;
using IIPL.Domain.Organization;
using IIPL.Shared.Results;
using Microsoft.EntityFrameworkCore;

namespace IIPL.Application.Locations;

public sealed record OfficeLocationDto(int Id, string Name, string? Address, int? BranchId, string? BranchName, decimal Latitude, decimal Longitude,
    int RadiusMeters, int MaxAccuracyMeters, bool IsActive, int EmployeeCount, byte[] RowVersion);

public sealed record OfficeLocationInput(int? Id, string Name, string? Address, int? BranchId, decimal Latitude, decimal Longitude,
    int RadiusMeters = 100, int MaxAccuracyMeters = 50, byte[]? RowVersion = null);

public sealed class OfficeLocationInputValidator : AbstractValidator<OfficeLocationInput>
{
    public OfficeLocationInputValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Address).MaximumLength(300);
        RuleFor(x => x.Latitude).InclusiveBetween(-90m, 90m);
        RuleFor(x => x.Longitude).InclusiveBetween(-180m, 180m);
        RuleFor(x => x).Must(x => !(x.Latitude == 0 && x.Longitude == 0)).WithName("Location").WithMessage("Pick the office position on the map.");
        RuleFor(x => x.RadiusMeters).InclusiveBetween(OfficeLocation.MinRadiusMeters, OfficeLocation.MaxRadiusMeters);
        RuleFor(x => x.MaxAccuracyMeters).InclusiveBetween(5, 1000);
    }
}

public interface IOfficeLocationService
{
    Task<IReadOnlyList<OfficeLocationDto>> ListAsync(CancellationToken cancellationToken = default);
    Task<OfficeLocationDto?> GetAsync(int id, CancellationToken cancellationToken = default);
    Task<Result<int>> SaveAsync(OfficeLocationInput input, CancellationToken cancellationToken = default);
    Task<Result> SetActiveAsync(int id, bool isActive, CancellationToken cancellationToken = default);
}

/// <summary>Office locations and geofences (SRS FR-080 – FR-083).</summary>
public sealed class OfficeLocationService(IApplicationDbContext db, IAuditService audit, IValidator<OfficeLocationInput> validator) : IOfficeLocationService
{
    public async Task<IReadOnlyList<OfficeLocationDto>> ListAsync(CancellationToken cancellationToken = default) =>
        await Project(db.OfficeLocations.AsNoTracking().OrderBy(o => o.Name)).ToListAsync(cancellationToken);

    public async Task<OfficeLocationDto?> GetAsync(int id, CancellationToken cancellationToken = default) =>
        await Project(db.OfficeLocations.AsNoTracking().Where(o => o.Id == id)).FirstOrDefaultAsync(cancellationToken);

    public async Task<Result<int>> SaveAsync(OfficeLocationInput input, CancellationToken cancellationToken = default)
    {
        if (await validator.ValidateToErrorAsync(input, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var name = input.Name.Trim();
        if (await db.OfficeLocations.AnyAsync(o => o.Id != input.Id && o.Name == name, cancellationToken))
        {
            return Error.Conflict("OfficeLocation.Duplicate", "An office location with this name already exists.");
        }

        var centre = new GeoPoint(input.Latitude, input.Longitude);
        OfficeLocation office;
        if (input.Id is { } id)
        {
            var existing = await db.OfficeLocations.FirstOrDefaultAsync(o => o.Id == id, cancellationToken);
            if (existing is null)
            {
                return CommonErrors.NotFound(nameof(OfficeLocation), id);
            }

            office = existing;
            if (input.RowVersion is { Length: > 0 } && db is DbContext ctx)
            {
                ctx.Entry(office).Property(o => o.RowVersion).OriginalValue = input.RowVersion;
            }

            var old = new { office.Name, office.Latitude, office.Longitude, office.RadiusMeters, office.MaxAccuracyMeters };
            office.Update(name, input.Address, input.BranchId, centre, input.RadiusMeters, input.MaxAccuracyMeters);
            audit.Add("OfficeLocation.Updated", nameof(OfficeLocation), id.ToString(CultureInfo.InvariantCulture), old,
                new { office.Name, office.Latitude, office.Longitude, office.RadiusMeters, office.MaxAccuracyMeters });
        }
        else
        {
            office = new OfficeLocation(name, input.Address, input.BranchId, centre, input.RadiusMeters, input.MaxAccuracyMeters);
            db.OfficeLocations.Add(office);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            if (input.Id is null)
            {
                audit.Add("OfficeLocation.Created", nameof(OfficeLocation), office.Id.ToString(CultureInfo.InvariantCulture), newValues: input);
                await db.SaveChangesAsync(cancellationToken);
            }
        }
        catch (DbUpdateConcurrencyException)
        {
            return CommonErrors.ConcurrencyConflict;
        }

        return office.Id;
    }

    public async Task<Result> SetActiveAsync(int id, bool isActive, CancellationToken cancellationToken = default)
    {
        var office = await db.OfficeLocations.FirstOrDefaultAsync(o => o.Id == id, cancellationToken);
        if (office is null)
        {
            return CommonErrors.NotFound(nameof(OfficeLocation), id);
        }

        if (!isActive && await db.Employees.AnyAsync(e => e.OfficeLocationId == id && e.Status != EmploymentStatus.Exited, cancellationToken))
        {
            return Error.Conflict("OfficeLocation.InUse", "Employees are still assigned to this office. Reassign them first.");
        }

        office.SetActive(isActive);
        audit.Add(isActive ? "OfficeLocation.Activated" : "OfficeLocation.Deactivated", nameof(OfficeLocation), id.ToString(CultureInfo.InvariantCulture));
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    private IQueryable<OfficeLocationDto> Project(IQueryable<OfficeLocation> q) =>
        q.Select(o => new OfficeLocationDto(o.Id, o.Name, o.Address, o.BranchId, o.Branch != null ? o.Branch.Name : null, o.Latitude, o.Longitude,
            o.RadiusMeters, o.MaxAccuracyMeters, o.IsActive, db.Employees.Count(e => e.OfficeLocationId == o.Id && e.Status != EmploymentStatus.Exited), o.RowVersion));
}
