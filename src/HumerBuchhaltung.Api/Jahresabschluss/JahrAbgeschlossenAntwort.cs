using HumerBuchhaltung.Api.Buchhaltung;
using HumerBuchhaltung.Application.Jahresabschluss;

namespace HumerBuchhaltung.Api.Jahresabschluss;

/// <summary>
/// The one place that answers <see cref="JahrAbgeschlossenException"/>: a step that got past its service's check and was
/// stopped by the rule on saving (it was saved at the very moment the year was closed). It gets the same answer as the
/// services' own refusal – 409 „Jahr abgeschlossen“ with the sentence that says what to do instead – never an error.
/// A middleware, so that it leaves no trace on the endpoints and needs nothing from them.
/// </summary>
internal static class JahrAbgeschlossenAntwort
{
    public static IApplicationBuilder UseJahrAbgeschlossenAntwort(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            try
            {
                await next(context);
            }
            catch (JahrAbgeschlossenException abgeschlossen) when (!context.Response.HasStarted)
            {
                await SchreibenAsync(context, abgeschlossen);
            }
        });

    /// <summary>Writes the answer of the refusal for <paramref name="abgeschlossen"/>.</summary>
    internal static Task SchreibenAsync(HttpContext context, JahrAbgeschlossenException abgeschlossen)
    {
        context.Response.Clear();
        return TypedResults.Problem(
            statusCode: StatusCodes.Status409Conflict,
            title: "Jahr abgeschlossen",
            detail: abgeschlossen.Jahr > 0
                ? BuchungAnswers.JahrAbgeschlossen(abgeschlossen.Jahr)
                : "Das Jahr ist abgeschlossen. Dort wird nichts mehr gebucht, geändert oder gelöscht. Korrekturen laufen als Storno oder als neue Buchung mit einem Datum im offenen Jahr.")
            .ExecuteAsync(context);
    }
}
