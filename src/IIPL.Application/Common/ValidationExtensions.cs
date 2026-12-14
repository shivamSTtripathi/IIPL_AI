using FluentValidation;
using IIPL.Shared.Results;

namespace IIPL.Application.Common;

public static class ValidationExtensions
{
    /// <summary>Runs a validator and converts failures into a validation <see cref="Error"/>; returns null when valid.</summary>
    public static async Task<Error?> ValidateToErrorAsync<T>(this IValidator<T> validator, T instance, CancellationToken cancellationToken = default)
    {
        var result = await validator.ValidateAsync(instance, cancellationToken).ConfigureAwait(false);
        if (result.IsValid)
        {
            return null;
        }

        var errors = result.Errors
            .GroupBy(e => e.PropertyName)
            .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).Distinct().ToArray());
        return Error.FromValidation(errors);
    }
}
