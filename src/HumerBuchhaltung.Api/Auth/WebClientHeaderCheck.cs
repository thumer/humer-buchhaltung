namespace HumerBuchhaltung.Api.Auth;

/// <summary>
/// Protection against cross-site request forgery. The session cookie is SameSite=Strict, and on
/// top of that every changing request must carry a custom header. A page on another origin
/// cannot add that header without a CORS permission, which this API never grants.
/// </summary>
/// <remarks>
/// A middleware rather than a filter, so that it covers every endpoint under /api, including the
/// fallback for unknown paths, without anybody having to remember it. It runs after authorization:
/// a request without a session still learns first that it has to sign in.
/// </remarks>
internal static class WebClientHeaderCheck
{
    public const string HeaderName = "X-HB-Client";

    private static readonly PathString ApiPath = "/api";

    /// <summary>Whether requests to <paramref name="path"/> go through the check.</summary>
    public static bool Covers(PathString path) => path.StartsWithSegments(ApiPath);

    public static IApplicationBuilder UseWebClientHeaderCheck(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            var request = context.Request;
            if (Covers(request.Path) && IsChanging(request.Method) && !request.Headers.ContainsKey(HeaderName))
            {
                await TypedResults.Problem(
                        statusCode: StatusCodes.Status400BadRequest,
                        title: "Anfrage abgelehnt",
                        detail: "Die Anfrage stammt nicht von der Oberfläche der Anwendung.")
                    .ExecuteAsync(context);
                return;
            }

            await next(context);
        });

    private static bool IsChanging(string method) =>
        !(HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method));
}
