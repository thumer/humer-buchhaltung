namespace HumerBuchhaltung.Api.Operations;

/// <summary>
/// Response headers that tell the browser what this application never does: load code or
/// send data anywhere else, appear inside another site, or have its type guessed.
/// </summary>
internal static class SecurityHeaders
{
    /// <summary>
    /// Everything comes from the application's own address. Two exceptions: inline styles,
    /// which the dialog and menu building blocks set to position themselves, and images from
    /// data: addresses, which is how the QR code of the second factor is shown.
    /// </summary>
    public const string ContentSecurityPolicy =
        "default-src 'self'; " +
        "script-src 'self'; " +
        "style-src 'self' 'unsafe-inline'; " +
        "img-src 'self' data: blob:; " +
        "font-src 'self'; " +
        "connect-src 'self'; " +
        "object-src 'none'; " +
        "base-uri 'self'; " +
        "form-action 'self'; " +
        "frame-ancestors 'none'";

    /// <summary>The camera stays available for scanning Belege later; everything else is switched off.</summary>
    public const string PermissionsPolicy =
        "camera=(self), microphone=(), geolocation=(), payment=(), usb=(), " +
        "publickey-credentials-get=(self), publickey-credentials-create=(self)";

    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            var headers = context.Response.Headers;
            headers.ContentSecurityPolicy = ContentSecurityPolicy;
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers["Referrer-Policy"] = "no-referrer";
            headers["Permissions-Policy"] = PermissionsPolicy;
            headers["Cross-Origin-Opener-Policy"] = "same-origin";

            // Answers of the API contain personal and tax data: no cache keeps a copy, neither
            // the browser's nor one on the way. Files of the web app carry their own rules.
            if (context.Request.Path.StartsWithSegments("/api"))
            {
                headers.CacheControl = "no-store";
            }

            await next();
        });
}
