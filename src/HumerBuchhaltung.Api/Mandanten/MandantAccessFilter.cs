using HumerBuchhaltung.Api.Auth;
using HumerBuchhaltung.Application.Mandanten;
using Microsoft.AspNetCore.Mvc.Filters;

namespace HumerBuchhaltung.Api.Mandanten;

/// <summary>
/// The access check of the Mandantentrennung. A user without access gets the same answer as
/// for a Mandant that does not exist, and being an administrator makes no difference.
/// Applied by <see cref="MandantScopedController"/>; as a resource filter it runs before the
/// request body is read.
/// </summary>
internal sealed class MandantAccessFilter(IMandantAccessService directory, MandantScope scope) : IAsyncResourceFilter
{
    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        var http = context.HttpContext;
        var userId = http.User.ToCurrentUser().Id;
        var mandant = Guid.TryParse(http.GetRouteValue(MandantScopedController.MandantIdParameter)?.ToString(), out var mandantId)
            ? await directory.FindForUserAsync(userId, mandantId, http.RequestAborted)
            : null;

        if (mandant is null)
        {
            context.Result = new HttpResultAction(TypedResults.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Mandant nicht gefunden",
                detail: "Diesen Mandanten gibt es nicht, oder er ist diesem Zugang nicht zugeordnet."));
            return;
        }

        // From here on every query of this request sees the data of this one Mandant.
        scope.Open(mandant.Id);
        http.Items[typeof(MandantSummary)] = mandant;
        await next();
    }

    /// <summary>The Mandant the filter opened for this request.</summary>
    public static MandantSummary OpenMandant(HttpContext context) =>
        context.Items[typeof(MandantSummary)] as MandantSummary
        ?? throw new InvalidOperationException("No Mandant is open; the controller does not derive from MandantScopedController.");
}
