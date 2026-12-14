using IIPL.Shared.Results;
using Microsoft.AspNetCore.Mvc;

namespace IIPL.API.Infrastructure;

public static class ResultExtensions
{
    public static int ToStatusCode(this Error error) => error.Type switch
    {
        ErrorType.Validation => StatusCodes.Status400BadRequest,
        ErrorType.NotFound => StatusCodes.Status404NotFound,
        ErrorType.Conflict => StatusCodes.Status409Conflict,
        ErrorType.Forbidden => StatusCodes.Status403Forbidden,
        ErrorType.Unauthorized => StatusCodes.Status401Unauthorized,
        _ => StatusCodes.Status422UnprocessableEntity,
    };

    /// <summary>RFC 7807 problem response for an expected failure.</summary>
    public static ObjectResult Problem(this ControllerBase controller, Error error)
    {
        var problem = new ProblemDetails
        {
            Status = error.ToStatusCode(),
            Title = error.Message,
            Type = "https://iipl.local/errors/" + error.Code,
        };
        problem.Extensions["code"] = error.Code;
        problem.Extensions["traceId"] = controller.HttpContext.TraceIdentifier;
        if (error.ValidationErrors is not null)
        {
            problem.Extensions["errors"] = error.ValidationErrors;
        }

        return new ObjectResult(problem) { StatusCode = problem.Status, ContentTypes = { "application/problem+json" } };
    }

    public static IActionResult ToActionResult<T>(this ControllerBase controller, Result<T> result) =>
        result.IsSuccess ? controller.Ok(result.Value) : controller.Problem(result.Error);

    public static IActionResult ToActionResult(this ControllerBase controller, Result result) =>
        result.IsSuccess ? controller.NoContent() : controller.Problem(result.Error);
}
