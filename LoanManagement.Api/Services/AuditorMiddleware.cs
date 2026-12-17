using LoanManagement.Api.Data;
using LoanManagement.Api.Models;

namespace LoanManagement.Api.Services;

// Requirement 9.7: an auditor can read anything they are allowed to see and change nothing, and every request they
// make is written to the audit log. The end date of the account is checked when the token is validated (Program.cs).
public class AuditorMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, AppDbContext db)
    {
        if (!context.User.IsInRole(Roles.Auditor))
        {
            await next(context);
            return;
        }

        var request = $"{context.Request.Method} {context.Request.Path}{context.Request.QueryString}";
        var readOnly = HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method) || HttpMethods.IsOptions(context.Request.Method);

        db.AuditRequest(readOnly ? "Auditor.Read" : "Auditor.ChangeRefused", request, readOnly);
        await db.SaveChangesAsync(context.RequestAborted);

        if (!readOnly)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        await next(context);
    }
}
