using IIPL.Shared.Results;

namespace IIPL.Application.Common;

public static class CommonErrors
{
    public static readonly Error NotAuthenticated = Error.Unauthorized("Auth.NotAuthenticated", "You must be signed in.");
    public static readonly Error NoEmployeeProfile = Error.Forbidden("Auth.NoEmployeeProfile", "Your account is not linked to an employee profile.");
    public static readonly Error OutOfScope = Error.Forbidden("Auth.OutOfScope", "You do not have access to this employee's data.");
    public static readonly Error ConcurrencyConflict = Error.Conflict("Data.Concurrency", "The record was changed by someone else. Reload and try again.");

    public static Error NotFound(string entity, object id) => Error.NotFound($"{entity}.NotFound", $"{entity} '{id}' was not found.");
}
