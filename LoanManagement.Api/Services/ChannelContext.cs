using LoanManagement.Api.Models;
using LoanManagement.Api.Services.Nca;

namespace LoanManagement.Api.Services;

// Requirement 10.15: the channel a request came through, taken from the X-Channel header. The default is the website for
// consumers and the staff channel for signed-in staff, so existing clients need no change.
public interface IChannelContext
{
    ApplicationChannel Channel { get; }
}

public class ChannelContext(IHttpContextAccessor accessor) : IChannelContext
{
    public const string Header = "X-Channel";

    public ApplicationChannel Channel
    {
        get
        {
            var http = accessor.HttpContext;
            if (http is null) return ApplicationChannel.Website;
            if (ChannelPolicy.Parse(http.Request.Headers[Header].ToString()) is { } named) return named;
            return IsStaff(http) ? ApplicationChannel.Staff : ApplicationChannel.Website;
        }
    }

    private static bool IsStaff(HttpContext http) =>
        http.User.Identity?.IsAuthenticated == true && !http.User.IsInRole(Roles.Applicant);
}

// Refuses a request whose X-Channel header is not a known channel, or that claims a staff channel without being staff.
public class ChannelMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var text = context.Request.Headers[ChannelContext.Header].ToString();
        if (!string.IsNullOrWhiteSpace(text))
        {
            var channel = ChannelPolicy.Parse(text);
            if (channel is null)
            {
                await Refuse(context, StatusCodes.Status400BadRequest, $"The {ChannelContext.Header} header must be one of: {string.Join(", ", Enum.GetNames<ApplicationChannel>())}.");
                return;
            }
            var staff = context.User.Identity?.IsAuthenticated == true && !context.User.IsInRole(Roles.Applicant);
            if (ChannelPolicy.IsStaffChannel(channel.Value) && !staff)
            {
                await Refuse(context, StatusCodes.Status403Forbidden, "That channel can only be used by staff.");
                return;
            }
        }
        await next(context);
    }

    private static async Task Refuse(HttpContext context, int status, string detail)
    {
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/problem+json";
        await context.Response.WriteAsJsonAsync(new { status, title = "Channel not accepted", detail });
    }
}
