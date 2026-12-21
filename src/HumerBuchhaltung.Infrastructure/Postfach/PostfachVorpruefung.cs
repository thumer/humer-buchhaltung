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
/// One attachment as the judgement sees it: what the mail says about it and the checked file. <see cref="Inhalt"/> can be
/// read from its start more than once (seekable); the judgement reads it from position 0, leaves it at any position and
/// never disposes it – setting it back is the caller's business.
/// </summary>
internal sealed record PostfachVorpruefungDatei(string? Betreff, string? Absender, string? Dateiname, string Medientyp, Stream Inhalt);

/// <summary>
/// The judgement of an attachment fetched from a mailbox, before it is stored: whether it is a Beleg, what kind, and which
/// of the Mandanten of its folder it belongs to. Never fails but for the caller's cancellation: when the service cannot be
/// asked right now there is no judgement (<see cref="PostfachBeurteilung.Keine"/>), when this document can never be judged
/// (text too large, held back by the content filter, unusable answer) it is <see cref="PostfachBeurteilung.Unbeurteilbar"/>;
/// the caller decides what either means for its folder.
/// </summary>
/// <remarks>
/// <para>
/// A PDF with a usable text layer (<see cref="PdfTextschicht"/>; not a scan by the rule of <see cref="ErkannterText.IstScan"/>)
/// is judged on the start of its text. A file without text – a photo, a scan, a PDF that cannot be read – is judged only
/// when the caller asks for it (<c>ohneTextFragen</c>), and then by sender, subject, file name and media type alone; its
/// Mandant is never confirmed, since there is no text to look for marks in. The text recognition is not used: it costs more
/// than the attachment is worth to sort out.
/// </para>
/// <para>
/// One structured answer of the cheap tier (<see cref="ModellStufe.Guenstig"/>) through the metered model, counted for the
/// Mandant open in the caller's scope against the monthly limit of that tier; no tools. The model only names a Mandant by
/// its position in the list; whether it is certain decides <see cref="PostfachMerkmalRegeln"/> from the text.
/// </para>
/// <para>
/// The log gets the kind of outcome, the number of pages, the number of Mandanten and the duration – never the subject,
/// sender, file name, text or anything of the answer, not even the kind or the Mandant the model named.
/// </para>
/// </remarks>
internal sealed partial class PostfachVorpruefung(IAssistentModell modell, IOptions<PostfachOptions> options, ILogger<PostfachVorpruefung> logger)
{
    /// <summary>
    /// The most tokens the model may write, its reasoning included. The answer itself takes about thirty; the cheap model
    /// does not reason (<c>reasoning.effort: none</c>). The rest is room for the standard model, which answers on its effort
    /// („low“) while no cheap deployment is set, so that its answer is not cut off. Tokens not written cost nothing.
    /// </summary>
    internal const int MaxAusgabeTokens = 1_000;

    /// <summary>How long one judgement may take; then there is none.</summary>
    internal static readonly TimeSpan Zeitlimit = TimeSpan.FromSeconds(20);

    private const string Pdf = "application/pdf";

    /// <summary>
    /// Judges one attachment: whether it is a Beleg, what kind, and which of <paramref name="firmen"/> it belongs to
    /// (an empty list: only whether it is a Beleg). With <paramref name="ohneTextFragen"/> a file without text (a photo,
    /// a scan) is judged by sender, subject and file name alone; without it such a file is not asked about. Never fails
    /// but for the caller's cancellation: without an answer it returns <see cref="PostfachBeurteilung.Keine"/>.
    /// </summary>
    public async Task<PostfachBeurteilung> BeurteilenAsync(PostfachVorpruefungDatei datei, IReadOnlyList<PostfachFirma> firmen, bool ohneTextFragen, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(datei);
        ArgumentNullException.ThrowIfNull(firmen);
        cancellationToken.ThrowIfCancellationRequested();
        var uhr = Stopwatch.StartNew();
        var seitenzahl = 0;
        try
        {
            if (!options.Value.Vorpruefung)
            {
                return Keine("SwitchedOff");
            }

            if (!modell.IsAvailable)
            {
                return Keine("ModelNotSetUp");
            }

            if (!Lesbar(datei.Inhalt))
            {
                return Keine("NotReadable");
            }

            int? seiten = null;
            string? text = null;
            if (string.Equals(datei.Medientyp, Pdf, StringComparison.OrdinalIgnoreCase))
            {
                var inhalt = await LesenAsync(datei.Inhalt, cancellationToken);
                if (PdfTextschicht.Lesen(inhalt, cancellationToken, out var zuGross) is { } gelesen)
                {
                    seitenzahl = gelesen.Count;
                    seiten = gelesen.Count;
                    var zeichen = gelesen.Select(seite => seite.Woerter.Sum(wort => wort.Text.Count(zeichen => !char.IsWhiteSpace(zeichen)))).ToList();
                    text = ErkannterText.IstScan(zeichen) ? null : PostfachVorpruefungRegeln.TextAus(gelesen);
                }
                else if (zuGross)
                {
                    return Unbeurteilbar("TextTooLarge");
                }
            }

            if (text is null && !ohneTextFragen)
            {
                return Keine("NoText");
            }

            var antwort = await modell.StrukturiertAsync(
                new StrukturierteAnfrage(
                    PostfachVorpruefungRegeln.Anweisungen,
                    PostfachVorpruefungRegeln.Eingabe(new PostfachVorpruefungEingabe(datei.Betreff, datei.Absender, datei.Dateiname, datei.Medientyp, seiten, text), firmen),
                    PostfachVorpruefungRegeln.SchemaName,
                    PostfachVorpruefungRegeln.Schema(firmen.Count),
                    MaxAusgabeTokens,
                    Zeitlimit,
                    ModellStufe.Guenstig),
                cancellationToken);
            if (antwort.Problem is { } problem)
            {
                // The filter and a cut-off answer are about this document; everything else is about the service right now.
                return problem is ModellProblem.Gefiltert or ModellProblem.ZuLang ? Unbeurteilbar($"Problem {problem}") : Keine($"Problem {problem}");
            }

            if (PostfachVorpruefungRegeln.Lesen(antwort.Json, firmen.Count) is not { } gelesenAntwort)
            {
                return Unbeurteilbar("UnusableAnswer");
            }

            // Without text, the marks cannot confirm anything: the Mandant stays the model's guess.
            var beurteilung = PostfachVorpruefungRegeln.Beurteilen(gelesenAntwort, firmen, text);
            LogEnded(logger, text is null ? "JudgedWithoutText" : "Judged", seitenzahl, firmen.Count, uhr.ElapsedMilliseconds);
            return beurteilung;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // Whatever fails here, there is no judgement; the caller decides what that means.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            // The type only: a message can quote what was sent.
            LogFailed(logger, exception.GetType().Name, seitenzahl, firmen.Count, uhr.ElapsedMilliseconds);
            return PostfachBeurteilung.Keine;
        }

        PostfachBeurteilung Keine(string ausgang)
        {
            LogEnded(logger, ausgang, seitenzahl, firmen.Count, uhr.ElapsedMilliseconds);
            return PostfachBeurteilung.Keine;
        }

        PostfachBeurteilung Unbeurteilbar(string ausgang)
        {
            LogEnded(logger, $"NotJudgeable {ausgang}", seitenzahl, firmen.Count, uhr.ElapsedMilliseconds);
            return PostfachBeurteilung.Unbeurteilbar;
        }
    }

    /// <summary>
    /// The pre-check „Beleg oder nicht“ for a folder of one Mandant: the judgement without Mandanten and without asking about
    /// files without text; only a clear „no“ holds back. A passage until the import asks <see cref="BeurteilenAsync"/>.
    /// </summary>
    public async Task<PostfachVorpruefungErgebnis> PruefenAsync(PostfachVorpruefungDatei datei, CancellationToken cancellationToken) =>
        PostfachVorpruefungRegeln.Ergebnis(await BeurteilenAsync(datei, [], ohneTextFragen: false, cancellationToken));

    /// <summary>Whether the file can be read from its start and is no larger than any Beleg may be.</summary>
    private static bool Lesbar(Stream inhalt) =>
        inhalt.CanSeek && inhalt.CanRead && inhalt.Length is > 0 and <= UploadCheck.MaxBytes;

    /// <summary>The file from its start (see <see cref="Lesbar"/>).</summary>
    private static async Task<byte[]> LesenAsync(Stream inhalt, CancellationToken cancellationToken)
    {
        inhalt.Position = 0;
        using var kopie = new MemoryStream((int)inhalt.Length);
        await inhalt.CopyToAsync(kopie, cancellationToken);
        return kopie.ToArray();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Judgement of a mailbox attachment ended with {Outcome}: {Pages} pages, {Mandanten} Mandanten, {ElapsedMs} ms.")]
    private static partial void LogEnded(ILogger logger, string outcome, int pages, int mandanten, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Judgement of a mailbox attachment failed with {ExceptionType}: {Pages} pages, {Mandanten} Mandanten, {ElapsedMs} ms.")]
    private static partial void LogFailed(ILogger logger, string exceptionType, int pages, int mandanten, long elapsedMs);
}
