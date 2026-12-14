using IIPL.Shared.Results;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace IIPL.Web.Infrastructure;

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

    /// <summary>Copies a failed result into ModelState so MVC forms show the messages.</summary>
    public static void AddErrors(this ModelStateDictionary modelState, Error error, string? prefix = null)
    {
        if (error.ValidationErrors is { Count: > 0 } errors)
        {
            foreach (var (key, messages) in errors)
            {
                foreach (var m in messages)
                {
                    modelState.AddModelError(string.IsNullOrEmpty(prefix) ? key : $"{prefix}.{key}", m);
                }
            }
        }
        else
        {
            modelState.AddModelError(string.Empty, error.Message);
        }
    }
}
