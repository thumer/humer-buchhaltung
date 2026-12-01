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

    /// <summary>
    /// The one deliberate exception, for a stored Beleg (PDF or picture) served by the API: the
    /// Belegprüfung shows a PDF in a frame of its own page, which the general policy forbids for
    /// every answer (frame-ancestors 'none', X-Frame-Options DENY). Such a file may be framed by
    /// the application's own pages and by nothing else, and in return it may load nothing at all
    /// (default-src 'none'): no script, no connection, no form. The pages keep the general policy,
    /// which already allows frames of their own address (frame-src falls back to default-src 'self').
    /// </summary>
    public const string StoredDocumentContentSecurityPolicy =
        "default-src 'none'; " +
        "img-src 'self'; " +
        "style-src 'unsafe-inline'; " +
        "base-uri 'none'; " +
        "form-action 'none'; " +
        "frame-ancestors 'self'";

    /// <summary>
    /// Replaces the headers of <see cref="UseSecurityHeaders"/> for the answer that carries a stored
    /// Beleg; call it before the body starts. Everything else stays: no sniffing, no referrer, no
    /// cache. Only this application's pages may embed the file (<see cref="StoredDocumentContentSecurityPolicy"/>).
    /// </summary>
    public static void ForStoredDocument(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        var headers = response.Headers;
        headers.ContentSecurityPolicy = StoredDocumentContentSecurityPolicy;
        headers.XFrameOptions = "SAMEORIGIN";
        headers["Cross-Origin-Resource-Policy"] = "same-origin";
    }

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
