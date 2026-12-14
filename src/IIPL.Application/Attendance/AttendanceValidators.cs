using FluentValidation;

namespace IIPL.Application.Attendance;

internal static class LocationRules
{
    public static void Apply<T>(AbstractValidator<T> v, Func<T, decimal?> lat, Func<T, decimal?> lng, Func<T, decimal?> acc,
        Func<T, string?> deviceRef, Func<T, string?> key)
    {
        v.RuleFor(x => lat(x)).InclusiveBetween(-90m, 90m).WithName("Latitude");
        v.RuleFor(x => lng(x)).InclusiveBetween(-180m, 180m).WithName("Longitude");
        v.RuleFor(x => acc(x)).GreaterThanOrEqualTo(0m).LessThanOrEqualTo(100_000m).WithName("AccuracyMeters");
        v.RuleFor(x => x).Must(x => lat(x).HasValue == lng(x).HasValue)
            .WithName("Location").WithMessage("Latitude and longitude must be supplied together.");
        v.RuleFor(x => deviceRef(x)).MaximumLength(64).WithName("DeviceRef");
        v.RuleFor(x => key(x)).MaximumLength(64).WithName("IdempotencyKey");
    }
}

public sealed class CheckInRequestValidator : AbstractValidator<CheckInRequest>
{
    public CheckInRequestValidator()
    {
        LocationRules.Apply(this, x => x.Latitude, x => x.Longitude, x => x.AccuracyMeters, x => x.DeviceRef, x => x.IdempotencyKey);
        RuleFor(x => x.Method).IsInEnum();
    }
}

public sealed class CheckOutRequestValidator : AbstractValidator<CheckOutRequest>
{
    public CheckOutRequestValidator() =>
        LocationRules.Apply(this, x => x.Latitude, x => x.Longitude, x => x.AccuracyMeters, x => x.DeviceRef, x => x.IdempotencyKey);
}
