namespace HumerBuchhaltung.Api.Auth;

/// <summary>
/// Protection against cross-site request forgery. The session cookie is SameSite=Strict, and on
/// top of that every changing request must carry a custom header. A page on another origin
/// cannot add that header without a CORS permission, which this API never grants.
/// </summary>
internal sealed class WebClientHeaderFilter : IEndpointFilter
{
    public const string HeaderName = "X-HB-Client";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var request = context.HttpContext.Request;
        var isReadOnly = HttpMethods.IsGet(request.Method)
            || HttpMethods.IsHead(request.Method)
            || HttpMethods.IsOptions(request.Method);

        if (!isReadOnly && !request.Headers.ContainsKey(HeaderName))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Anfrage abgelehnt",
                detail: "Die Anfrage stammt nicht von der Oberfläche der Anwendung.");
        }

        return await next(context);
    }
}
