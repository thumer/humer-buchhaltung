namespace HumerBuchhaltung.Api.Operations;

internal static class WebAppFiles
{
    private static readonly TimeSpan OneYear = TimeSpan.FromDays(365);

    /// <summary>
    /// Files under /assets carry a hash of their content in the name and never change, so
    /// browsers may keep them. The page itself is always asked for again; that is how a new
    /// version reaches everyone at the next visit.
    /// </summary>
    public static StaticFileOptions Options { get; } = new()
    {
        OnPrepareResponse = context =>
        {
            var isHashedAsset = context.Context.Request.Path.StartsWithSegments("/assets");
            context.Context.Response.Headers.CacheControl = isHashedAsset
                ? $"public, max-age={(int)OneYear.TotalSeconds}, immutable"
                : "no-cache";
        },
    };
}
