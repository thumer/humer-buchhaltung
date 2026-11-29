using HumerBuchhaltung.Api.Auth;
using HumerBuchhaltung.Application.Mandanten;

namespace HumerBuchhaltung.Api.Mandanten;

/// <summary>
/// The access check of the Mandantentrennung. A user without access gets the same answer as
/// for a Mandant that does not exist, and being an administrator makes no difference.
/// </summary>
internal sealed class MandantAccessFilter(IMandantAccessService directory, MandantScope scope) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var userId = http.User.ToCurrentUser().Id;
        var mandant = Guid.TryParse(http.GetRouteValue("mandantId")?.ToString(), out var mandantId)
            ? await directory.FindForUserAsync(userId, mandantId, http.RequestAborted)
            : null;

        if (mandant is null)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Mandant nicht gefunden",
                detail: "Diesen Mandanten gibt es nicht, oder er ist diesem Zugang nicht zugeordnet.");
        }

        // From here on every query of this request sees the data of this one Mandant.
        scope.Open(mandant.Id);
        http.Items[typeof(MandantSummary)] = mandant;
        return await next(context);
    }

    /// <summary>The Mandant the filter opened for this request.</summary>
    public static MandantSummary OpenMandant(HttpContext context) =>
        context.Items[typeof(MandantSummary)] as MandantSummary
        ?? throw new InvalidOperationException("No Mandant is open; the endpoint is not part of the Mandant group.");
}
