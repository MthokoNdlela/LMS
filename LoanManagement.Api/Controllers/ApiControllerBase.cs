using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LoanManagement.Api.Controllers;

[ApiController]
[Authorize]
public abstract class ApiControllerBase : ControllerBase
{
    protected static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    protected ObjectResult ConflictProblem(string detail) =>
        Problem(statusCode: StatusCodes.Status409Conflict, detail: detail);

    protected ActionResult FromResult<T>(LoanManagement.Api.Services.ServiceResult<T> result) =>
        result.Ok ? Ok(result.Value) : Problem(statusCode: result.Status, detail: result.Error);

    protected ActionResult Invalid(string field, string message)
    {
        ModelState.AddModelError(field, message);
        return ValidationProblem(ModelState);
    }
}
