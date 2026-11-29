using HumerBuchhaltung.Api.Auth;
using HumerBuchhaltung.Application.Identity;
using Microsoft.AspNetCore.Mvc.Filters;

namespace HumerBuchhaltung.Api.Users;

/// <summary>
/// The administrator right in the session can be a few minutes old. Before anything is done to
/// other users it is checked against the database, so that a withdrawn right ends at once.
/// Applied together with the policy <see cref="AuthPolicies.Admin"/> by <see cref="AdminApiController"/>;
/// as a resource filter it runs before the request body is read.
/// </summary>
internal sealed class ActiveAdminFilter(IUserAdministrationService administration) : IAsyncResourceFilter
{
    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        var http = context.HttpContext;
        if (!await administration.IsActiveAdminAsync(http.User.ToCurrentUser().Id, http.RequestAborted))
        {
            context.Result = new HttpResultAction(TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden));
            return;
        }

        await next();
    }
}
