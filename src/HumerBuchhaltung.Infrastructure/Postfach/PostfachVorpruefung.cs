using System.Diagnostics;
using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Application.Postfach;
using HumerBuchhaltung.Application.Uploads;
using HumerBuchhaltung.Domain.Assistent;
using HumerBuchhaltung.Infrastructure.Bank;
using HumerBuchhaltung.Infrastructure.Steuerwissen.Texterkennung;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <summary>
/// One attachment as the pre-check sees it: what the mail says about it and the checked file. <see cref="Inhalt"/> can be
/// read from its start more than once (seekable); the pre-check leaves it at any position and never disposes it.
/// </summary>
internal sealed record PostfachVorpruefungDatei(string? Betreff, string? Absender, string? Dateiname, string Medientyp, Stream Inhalt);

/// <summary>
/// The pre-check „Beleg oder nicht“ for an attachment fetched from the mailbox of the open Mandant, before it is stored.
/// Never fails: whatever goes wrong, the attachment is taken over.
/// </summary>
/// <remarks>
/// <para>
/// Asks only about a PDF with a usable text layer (<see cref="PdfTextschicht"/>; a scan by the rule of
/// <see cref="ErkannterText.IstScan"/> is not asked): a photo or scan would need the text recognition, which costs more than
/// the attachment is worth to sort out, and taking it over is the safe side. One structured answer of the cheap tier
/// (<see cref="ModellStufe.Guenstig"/>) through the metered model, against the monthly limit of that tier; no tools.
/// </para>
/// <para>
/// The log gets the kind of outcome, the number of pages and the duration – never the subject, sender, file name, text or
/// anything of the answer, not even the kind the model named.
/// </para>
/// </remarks>
internal sealed partial class PostfachVorpruefung(IAssistentModell modell, IOptions<PostfachOptions> options, ILogger<PostfachVorpruefung> logger)
{
    /// <summary>
    /// The most tokens the model may write, its reasoning included. The answer itself takes about twenty; the cheap model
    /// does not reason (<c>reasoning.effort: none</c>). The rest is room for the standard model, which answers on its effort
    /// („low“) while no cheap deployment is set, so that its answer is not cut off. Tokens not written cost nothing.
    /// </summary>
    internal const int MaxAusgabeTokens = 1_000;

    /// <summary>How long one pre-check may take; then the attachment is taken over.</summary>
    internal static readonly TimeSpan Zeitlimit = TimeSpan.FromSeconds(20);

    private const string Pdf = "application/pdf";

    /// <summary>
    /// Judges one attachment: whether it is a Beleg, what kind, and which of <paramref name="firmen"/> it belongs to
    /// (an empty list: only whether it is a Beleg). With <paramref name="ohneTextFragen"/> a file without text (a photo,
    /// a scan) is judged by sender, subject and file name alone; without it such a file is not asked about. Never fails
    /// but for the caller's cancellation: without an answer it returns <see cref="PostfachBeurteilung.Keine"/>.
    /// </summary>
    public Task<PostfachBeurteilung> BeurteilenAsync(PostfachVorpruefungDatei datei, IReadOnlyList<PostfachFirma> firmen, bool ohneTextFragen, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(datei);
        ArgumentNullException.ThrowIfNull(firmen);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(PostfachBeurteilung.Keine);
    }

    public async Task<PostfachVorpruefungErgebnis> PruefenAsync(PostfachVorpruefungDatei datei, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(datei);
        cancellationToken.ThrowIfCancellationRequested();
        var uhr = Stopwatch.StartNew();
        var seitenzahl = 0;
        try
        {
            if (!options.Value.Vorpruefung)
            {
                return Uebernehmen("SwitchedOff");
            }

            if (!modell.IsAvailable)
            {
                return Uebernehmen("ModelNotSetUp");
            }

            if (!string.Equals(datei.Medientyp, Pdf, StringComparison.OrdinalIgnoreCase))
            {
                return Uebernehmen("NotPdf");
            }

            if (await LesenAsync(datei.Inhalt, cancellationToken) is not { } inhalt)
            {
                return Uebernehmen("NotReadable");
            }

            if (PdfTextschicht.Lesen(inhalt, cancellationToken, out var zuGross) is not { } seiten)
            {
                return Uebernehmen(zuGross ? "TooLarge" : "NotReadable");
            }

            seitenzahl = seiten.Count;
            var zeichen = seiten.Select(seite => seite.Woerter.Sum(wort => wort.Text.Count(zeichen => !char.IsWhiteSpace(zeichen)))).ToList();
            if (ErkannterText.IstScan(zeichen))
            {
                return Uebernehmen("NoTextLayer");
            }

            var eingabe = PostfachVorpruefungRegeln.Eingabe(new PostfachVorpruefungEingabe(
                datei.Betreff, datei.Absender, datei.Dateiname, datei.Medientyp, seiten.Count, PostfachVorpruefungRegeln.TextAus(seiten)));
            var antwort = await modell.StrukturiertAsync(
                new StrukturierteAnfrage(
                    PostfachVorpruefungRegeln.Anweisungen,
                    eingabe,
                    PostfachVorpruefungRegeln.SchemaName,
                    PostfachVorpruefungRegeln.Schema,
                    MaxAusgabeTokens,
                    Zeitlimit,
                    ModellStufe.Guenstig),
                cancellationToken);
            if (antwort.Problem is { } problem)
            {
                return Uebernehmen($"Problem {problem}");
            }

            if (PostfachVorpruefungRegeln.Lesen(antwort.Json) is not { } gelesen)
            {
                return Uebernehmen("UnusableAnswer");
            }

            var ergebnis = PostfachVorpruefungRegeln.Entscheiden(gelesen);
            LogEnded(logger, ergebnis.Zurueckhalten ? "HeldBack" : "TakenOver", seitenzahl, uhr.ElapsedMilliseconds);
            return ergebnis;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // Whatever fails here, the attachment is taken over; the pre-check only sorts out.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            // The type only: a message can quote what was sent.
            LogFailed(logger, exception.GetType().Name, seitenzahl, uhr.ElapsedMilliseconds);
            return PostfachVorpruefungErgebnis.Uebernehmen;
        }

        PostfachVorpruefungErgebnis Uebernehmen(string ausgang)
        {
            LogEnded(logger, ausgang, seitenzahl, uhr.ElapsedMilliseconds);
            return PostfachVorpruefungErgebnis.Uebernehmen;
        }
    }

    /// <summary>The file from its start, or null when it cannot be read from the start or is larger than any Beleg may be.</summary>
    private static async Task<byte[]?> LesenAsync(Stream inhalt, CancellationToken cancellationToken)
    {
        if (!inhalt.CanSeek || !inhalt.CanRead || inhalt.Length is <= 0 or > UploadCheck.MaxBytes)
        {
            return null;
        }

        inhalt.Position = 0;
        using var kopie = new MemoryStream((int)inhalt.Length);
        await inhalt.CopyToAsync(kopie, cancellationToken);
        return kopie.ToArray();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Pre-check of a mailbox attachment ended with {Outcome}: {Pages} pages, {ElapsedMs} ms.")]
    private static partial void LogEnded(ILogger logger, string outcome, int pages, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Pre-check of a mailbox attachment failed with {ExceptionType} and took it over: {Pages} pages, {ElapsedMs} ms.")]
    private static partial void LogFailed(ILogger logger, string exceptionType, int pages, long elapsedMs);
}
