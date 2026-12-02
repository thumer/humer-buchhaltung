using System.Text;
using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Application.Backup;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Application.Steuerwissen;
using HumerBuchhaltung.Application.Uploads;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Domain.Steuerwissen;
using HumerBuchhaltung.Infrastructure.Assistent;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HumerBuchhaltung.Infrastructure.Steuerwissen;

/// <remarks>
/// <para>
/// General Unterlagen are written only through the administration (the controller checks the right); those of a Mandant only
/// with that Mandant open, and every query of them is limited to it by the context. The search reads general ones and those of
/// the open Mandant, never another's.
/// </para>
/// <para>
/// A new version is checked, cut into sections and stored with its file in one request; its vectors are made in the
/// background (<see cref="UnterlagenVorbereitung"/>), so a long book does not keep the person waiting. Until they are there the
/// search goes by words. The log gets IDs, counts and durations – never a title, a text or a question.
/// </para>
/// </remarks>
internal sealed partial class SteuerwissenService(
    AppDbContext context,
    MandantScope scope,
    IDocumentStore documents,
    IAssistentModell modell,
    AssistentVerbrauchService verbrauch,
    UnterlagenWarteschlange warteschlange,
    TimeProvider time,
    ILogger<SteuerwissenService> logger) : ISteuerwissenService
{
    private Guid MandantId =>
        scope.CurrentMandantId ?? throw new InvalidOperationException("No Mandant is open; the access check must run first.");

    public async Task<IReadOnlyList<UnterlageView>> AllgemeineAsync(int? jahr, CancellationToken cancellationToken)
    {
        var liste = await context.Set<Unterlage>().AsNoTracking()
            .Where(unterlage => jahr == null || (unterlage.JahrVon <= jahr && unterlage.JahrBis >= jahr))
            .OrderByDescending(unterlage => unterlage.JahrBis).ThenBy(unterlage => unterlage.Titel).ThenByDescending(unterlage => unterlage.AngelegtAm)
            .Select(unterlage => new { Unterlage = unterlage, Abschnitte = context.Set<UnterlageAbschnitt>().Count(abschnitt => abschnitt.UnterlageId == unterlage.Id) })
            .ToListAsync(cancellationToken);
        return [.. liste.Select(entry => View(UnterlagenBereich.Allgemein, entry.Unterlage, entry.Abschnitte))];
    }

    public async Task<IReadOnlyList<UnterlageView>> EigeneAsync(int? jahr, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var liste = await context.Set<MandantUnterlage>().AsNoTracking()
            .Where(unterlage => jahr == null || (unterlage.JahrVon <= jahr && unterlage.JahrBis >= jahr))
            .OrderByDescending(unterlage => unterlage.JahrBis).ThenBy(unterlage => unterlage.Titel).ThenByDescending(unterlage => unterlage.AngelegtAm)
            .Select(unterlage => new { Unterlage = unterlage, Abschnitte = context.Set<MandantUnterlageAbschnitt>().Count(abschnitt => abschnitt.UnterlageId == unterlage.Id) })
            .ToListAsync(cancellationToken);
        return [.. liste.Select(entry => View(UnterlagenBereich.Mandant, entry.Unterlage, entry.Abschnitte))];
    }

    public async Task<UnterlageDetail?> GetAsync(UnterlagenBereich bereich, Guid id, CancellationToken cancellationToken)
    {
        if (await LadenAsync(bereich, id, tracked: false, cancellationToken) is not { } unterlage)
        {
            return null;
        }

        var abschnitte = await AbschnitteAsync(bereich, id, cancellationToken);
        var ersetzt = unterlage.ErsetztDurchId is { } neu && await LadenAsync(bereich, neu, tracked: false, cancellationToken) is { } neuere
            ? View(bereich, neuere, await AnzahlAsync(bereich, neu, cancellationToken))
            : null;
        return new UnterlageDetail(
            View(bereich, unterlage, abschnitte.Count),
            [.. abschnitte.Select(abschnitt => new UnterlageAbschnittView(abschnitt.Nr, abschnitt.Seite, abschnitt.Ueberschrift, abschnitt.Text))],
            ersetzt);
    }

    public async Task<UnterlageOriginal?> OriginalAsync(UnterlagenBereich bereich, Guid id, CancellationToken cancellationToken)
    {
        if (await LadenAsync(bereich, id, tracked: false, cancellationToken) is not { } unterlage
            || await documents.OpenReadAsync(unterlage.Datei, cancellationToken) is not { } inhalt)
        {
            return null;
        }

        var name = unterlage.Dateiname ?? (unterlage.MediaType == "application/pdf" ? "unterlage.pdf" : "unterlage.md");
        return new UnterlageOriginal(name, unterlage.MediaType, inhalt);
    }

    public async Task<UnterlageResult<UnterlageView>> HochladenAsync(UnterlagenBereich bereich, UnterlageEingabe daten, UnterlageUpload datei, Guid? ersetzt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(datei);
        if (Daten(daten) is not { } geprueft)
        {
            return UnterlageResult<UnterlageView>.Invalid(Fehler(daten));
        }

        if (await ErsetzbarAsync(bereich, ersetzt, cancellationToken) is { } nichtErsetzbar)
        {
            return nichtErsetzbar;
        }

        var inhalt = await LesenAsync(datei.Inhalt, UploadCheck.MaxBytes, cancellationToken);
        if (inhalt is null)
        {
            return UnterlageResult<UnterlageView>.Failed(UnterlageFailure.ZuGross);
        }

        var pruefung = UploadCheck.Inspect(datei.Dateiname, inhalt.Length, inhalt.AsSpan(0, Math.Min(UploadCheck.HeaderLength, inhalt.Length)));
        if (pruefung.Problem is UploadProblem.Empty)
        {
            return UnterlageResult<UnterlageView>.Failed(UnterlageFailure.Leer);
        }

        if (pruefung.Problem is UploadProblem.TooLarge)
        {
            return UnterlageResult<UnterlageView>.Failed(UnterlageFailure.ZuGross);
        }

        if (!pruefung.IsAccepted || pruefung.Kind != UploadKind.Pdf)
        {
            return UnterlageResult<UnterlageView>.Failed(UnterlageFailure.Format);
        }

        var abschnitte = UnterlagenText.AusPdf(inhalt, cancellationToken, out var zuUmfangreich);
        if (zuUmfangreich)
        {
            return UnterlageResult<UnterlageView>.Failed(UnterlageFailure.ZuUmfangreich);
        }

        if (abschnitte is not { Count: > 0 })
        {
            return UnterlageResult<UnterlageView>.Failed(UnterlageFailure.KeinText);
        }

        return UnterlageResult<UnterlageView>.Ok(await SpeichernAsync(bereich, geprueft, inhalt, "application/pdf", ".pdf", datei.Dateiname, abschnitte, ersetzt, cancellationToken));
    }

    public async Task<UnterlageResult<UnterlageView>> TextAsync(UnterlagenBereich bereich, UnterlageTextEingabe eingabe, Guid? ersetzt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        var text = eingabe.Text?.Trim();
        var fehler = new List<FieldError>(Fehler(eingabe.Daten));
        if (string.IsNullOrEmpty(text))
        {
            fehler.Add(new FieldError("text", FieldErrorCode.Required));
        }
        else if (text.Length > UnterlageTextEingabe.MaxZeichen)
        {
            fehler.Add(new FieldError("text", FieldErrorCode.TooLong, UnterlageTextEingabe.MaxZeichen));
        }

        if (fehler.Count > 0 || Daten(eingabe.Daten) is not { } geprueft)
        {
            return UnterlageResult<UnterlageView>.Invalid(fehler);
        }

        if (await ErsetzbarAsync(bereich, ersetzt, cancellationToken) is { } nichtErsetzbar)
        {
            return nichtErsetzbar;
        }

        var abschnitte = UnterlagenText.AusText(text!);
        if (abschnitte.Count == 0)
        {
            return UnterlageResult<UnterlageView>.Invalid([new FieldError("text", FieldErrorCode.Required)]);
        }

        return UnterlageResult<UnterlageView>.Ok(await SpeichernAsync(bereich, geprueft, Encoding.UTF8.GetBytes(text!), "text/markdown", ".md", null, abschnitte, ersetzt, cancellationToken));
    }

    public async Task<UnterlageResult<UnterlageView>> AendernAsync(UnterlagenBereich bereich, Guid id, UnterlageAenderung aenderung, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(aenderung);
        if (aenderung.Version is not { } version)
        {
            return UnterlageResult<UnterlageView>.Invalid([new FieldError("version", FieldErrorCode.Required)]);
        }

        var eingabe = new UnterlageEingabe(aenderung.Titel, aenderung.Art, aenderung.JahrVon, aenderung.JahrBis, aenderung.Herausgeber, aenderung.QuelleAdresse, aenderung.Stand);
        if (Daten(eingabe) is not { } geprueft)
        {
            return UnterlageResult<UnterlageView>.Invalid(Fehler(eingabe));
        }

        if (await LadenAsync(bereich, id, tracked: true, cancellationToken) is not { } unterlage)
        {
            return UnterlageResult<UnterlageView>.Failed(UnterlageFailure.NotFound);
        }

        if (unterlage.Version != version)
        {
            return UnterlageResult<UnterlageView>.Failed(UnterlageFailure.Stale);
        }

        if (unterlage.ErsetztDurchId is not null)
        {
            return UnterlageResult<UnterlageView>.Failed(UnterlageFailure.Ersetzt);
        }

        unterlage.Aendern(geprueft);
        if (aenderung.Aktiv is { } aktiv && aktiv != unterlage.Aktiv)
        {
            unterlage.Aktivieren(aktiv);
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return UnterlageResult<UnterlageView>.Failed(UnterlageFailure.Stale);
        }

        return UnterlageResult<UnterlageView>.Ok(View(bereich, unterlage, await AnzahlAsync(bereich, id, cancellationToken)));
    }

    public async Task<UnterlageResult<UnterlageView>> VorbereitenAsync(UnterlagenBereich bereich, Guid id, CancellationToken cancellationToken)
    {
        if (await LadenAsync(bereich, id, tracked: true, cancellationToken) is not { } unterlage)
        {
            return UnterlageResult<UnterlageView>.Failed(UnterlageFailure.NotFound);
        }

        unterlage.NeuVorbereiten();
        await context.SaveChangesAsync(cancellationToken);
        warteschlange.Einreihen(bereich == UnterlagenBereich.Mandant ? MandantId : null, id);
        return UnterlageResult<UnterlageView>.Ok(View(bereich, unterlage, await AnzahlAsync(bereich, id, cancellationToken)));
    }

    public async Task<SteuerwissenSuche> SuchenAsync(string frage, int jahr, int hoechstens, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(frage);
        var mitMandant = scope.CurrentMandantId is not null;

        // Searched are only versions that are active, not replaced, and apply to the year.
        var allgemein = await context.Set<Unterlage>().AsNoTracking()
            .Where(unterlage => unterlage.Aktiv && unterlage.ErsetztDurchId == null)
            .ToListAsync(cancellationToken);
        var eigene = mitMandant
            ? await context.Set<MandantUnterlage>().AsNoTracking().Where(unterlage => unterlage.Aktiv && unterlage.ErsetztDurchId == null).ToListAsync(cancellationToken)
            : [];
        var vorhandeneJahre = allgemein.Cast<UnterlageFassung>().Concat(eigene)
            .SelectMany(unterlage => Enumerable.Range(unterlage.JahrVon, Math.Min(unterlage.JahrBis - unterlage.JahrVon + 1, 50)))
            .Distinct().Order().ToList();
        var passend = allgemein.Where(unterlage => unterlage.GiltFuer(jahr)).ToDictionary(unterlage => unterlage.Id);
        var passendEigene = eigene.Where(unterlage => unterlage.GiltFuer(jahr)).ToDictionary(unterlage => unterlage.Id);

        var abschnitte = new List<(UnterlagenBereich Bereich, UnterlageFassung Unterlage, UnterlagenAbschnitt Abschnitt)>();
        if (passend.Count > 0)
        {
            var ids = passend.Keys.ToList();
            abschnitte.AddRange((await context.Set<UnterlageAbschnitt>().AsNoTracking().Where(abschnitt => ids.Contains(abschnitt.UnterlageId)).ToListAsync(cancellationToken))
                .Select(abschnitt => (UnterlagenBereich.Allgemein, (UnterlageFassung)passend[abschnitt.UnterlageId], (UnterlagenAbschnitt)abschnitt)));
        }

        if (passendEigene.Count > 0)
        {
            var ids = passendEigene.Keys.ToList();
            abschnitte.AddRange((await context.Set<MandantUnterlageAbschnitt>().AsNoTracking().Where(abschnitt => ids.Contains(abschnitt.UnterlageId)).ToListAsync(cancellationToken))
                .Select(abschnitt => (UnterlagenBereich.Mandant, (UnterlageFassung)passendEigene[abschnitt.UnterlageId], (UnterlagenAbschnitt)abschnitt)));
        }

        // By meaning where the sections have vectors and the question gets one; by words always, as a fallback and a help.
        float[]? frageVektor = null;
        if (abschnitte.Any(entry => entry.Abschnitt.Einbettung is not null))
        {
            var antwort = await modell.EinbettenAsync(new EinbettungsAnfrage(Zweck, [frage]), cancellationToken);
            frageVektor = antwort.Vektoren is [var vektor] ? vektor : null;
        }

        var suchwoerter = SuchRegeln.Suchwoerter(frage);
        var treffer = abschnitte
            .Select(entry =>
            {
                var bedeutung = frageVektor is null ? null : SuchRegeln.Aehnlichkeit(frageVektor, entry.Abschnitt.Einbettung);
                var woerter = SuchRegeln.Wortanteil(suchwoerter, $"{entry.Unterlage.Titel} {entry.Abschnitt.Ueberschrift} {entry.Abschnitt.Text}");
                var passung = bedeutung is { } wert ? (0.8 * wert) + (0.2 * woerter) : woerter;
                var gefunden = bedeutung is { } aehnlich ? aehnlich >= SuchRegeln.MindestAehnlichkeit || woerter >= 0.5 : woerter >= SuchRegeln.MindestWortanteil;
                return (entry, passung, gefunden, nachBedeutung: bedeutung is not null);
            })
            .Where(kandidat => kandidat.gefunden)
            .OrderByDescending(kandidat => kandidat.passung)
            .Take(Math.Clamp(hoechstens, 1, 10))
            .Select(kandidat => new SteuerwissenTreffer(
                kandidat.entry.Bereich,
                kandidat.entry.Unterlage.Id,
                kandidat.entry.Unterlage.Titel,
                kandidat.entry.Unterlage.Art,
                kandidat.entry.Unterlage.Herausgeber,
                kandidat.entry.Unterlage.Stand,
                kandidat.entry.Unterlage.JahrVon,
                kandidat.entry.Unterlage.JahrBis,
                kandidat.entry.Abschnitt.Nr,
                kandidat.entry.Abschnitt.Seite,
                kandidat.entry.Abschnitt.Ueberschrift,
                kandidat.entry.Abschnitt.Text,
                Math.Round(Math.Clamp(kandidat.passung, 0, 1), 3),
                kandidat.nachBedeutung))
            .ToList();
        LogSearched(logger, jahr, abschnitte.Count, treffer.Count, frageVektor is not null);
        return new SteuerwissenSuche(jahr, treffer, vorhandeneJahre);
    }

    public Task<AllgemeinerVerbrauchView> AllgemeinerVerbrauchAsync(CancellationToken cancellationToken) => verbrauch.AllgemeinMonatAsync(cancellationToken);

    /// <summary>What a search and preparation are recorded as in the use of the model.</summary>
    internal const string Zweck = "Steuerwissen";

    // --- Storing ------------------------------------------------------------------------------------

    private async Task<UnterlageView> SpeichernAsync(
        UnterlagenBereich bereich,
        UnterlageDaten daten,
        byte[] inhalt,
        string mediaType,
        string endung,
        string? dateiname,
        IReadOnlyList<TextAbschnitt> abschnitte,
        Guid? ersetzt,
        CancellationToken cancellationToken)
    {
        var id = Guid.CreateVersion7();
        var mandantId = bereich == UnterlagenBereich.Mandant ? MandantId : (Guid?)null;
        var datei = $"{(mandantId is null ? "unterlage" : "mandant-unterlage")}-{id:N}{endung}";
        var jetzt = time.GetUtcNow();
        using (var stream = new MemoryStream(inhalt, writable: false))
        {
            await documents.WriteAsync(datei, stream, cancellationToken);
        }

        try
        {
            if (mandantId is { } mandant)
            {
                context.Add(MandantUnterlage.Create(id, mandant, daten, datei, mediaType, dateiname, jetzt));
                context.AddRange(abschnitte.Select((abschnitt, index) => MandantUnterlageAbschnitt.Create(Guid.CreateVersion7(), mandant, id, index + 1, abschnitt.Seite, abschnitt.Ueberschrift, abschnitt.Text)));
            }
            else
            {
                context.Add(Unterlage.Create(id, daten, datei, mediaType, dateiname, jetzt));
                context.AddRange(abschnitte.Select((abschnitt, index) => UnterlageAbschnitt.Create(Guid.CreateVersion7(), id, index + 1, abschnitt.Seite, abschnitt.Ueberschrift, abschnitt.Text)));
            }

            if (ersetzt is { } alt && await LadenAsync(bereich, alt, tracked: true, cancellationToken) is { } alte)
            {
                alte.ErsetzenDurch(id);
            }

            await context.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            // Nothing refers to the file; it goes, so that no stranger stays in the store.
            await documents.DeleteAsync(datei, CancellationToken.None);
            throw;
        }

        LogStored(logger, id, bereich.ToString(), abschnitte.Count, inhalt.Length);
        warteschlange.Einreihen(mandantId, id);
        var gespeichert = (await LadenAsync(bereich, id, tracked: false, cancellationToken))!;
        return View(bereich, gespeichert, abschnitte.Count);
    }

    private async Task<UnterlageResult<UnterlageView>?> ErsetzbarAsync(UnterlagenBereich bereich, Guid? ersetzt, CancellationToken cancellationToken)
    {
        if (ersetzt is not { } id)
        {
            return null;
        }

        var alte = await LadenAsync(bereich, id, tracked: false, cancellationToken);
        return alte is null ? UnterlageResult<UnterlageView>.Failed(UnterlageFailure.NotFound)
            : alte.ErsetztDurchId is not null ? UnterlageResult<UnterlageView>.Failed(UnterlageFailure.Ersetzt)
            : null;
    }

    /// <summary>The whole stream, or null when it is longer than <paramref name="hoechstens"/>.</summary>
    private static async Task<byte[]?> LesenAsync(Stream stream, long hoechstens, CancellationToken cancellationToken)
    {
        using var puffer = new MemoryStream();
        var block = new byte[81920];
        int gelesen;
        while ((gelesen = await stream.ReadAsync(block, cancellationToken)) > 0)
        {
            if (puffer.Length + gelesen > hoechstens)
            {
                return null;
            }

            puffer.Write(block, 0, gelesen);
        }

        return puffer.ToArray();
    }

    // --- Reading ------------------------------------------------------------------------------------

    private async Task<UnterlageFassung?> LadenAsync(UnterlagenBereich bereich, Guid id, bool tracked, CancellationToken cancellationToken)
    {
        if (bereich == UnterlagenBereich.Allgemein)
        {
            var allgemein = tracked ? context.Set<Unterlage>() : context.Set<Unterlage>().AsNoTracking();
            return await allgemein.SingleOrDefaultAsync(unterlage => unterlage.Id == id, cancellationToken);
        }

        _ = MandantId;
        var eigene = tracked ? context.Set<MandantUnterlage>() : context.Set<MandantUnterlage>().AsNoTracking();
        return await eigene.SingleOrDefaultAsync(unterlage => unterlage.Id == id, cancellationToken);
    }

    private async Task<List<UnterlagenAbschnitt>> AbschnitteAsync(UnterlagenBereich bereich, Guid id, CancellationToken cancellationToken) =>
        bereich == UnterlagenBereich.Allgemein
            ? [.. await context.Set<UnterlageAbschnitt>().AsNoTracking().Where(abschnitt => abschnitt.UnterlageId == id).OrderBy(abschnitt => abschnitt.Nr).ToListAsync(cancellationToken)]
            : [.. await context.Set<MandantUnterlageAbschnitt>().AsNoTracking().Where(abschnitt => abschnitt.UnterlageId == id).OrderBy(abschnitt => abschnitt.Nr).ToListAsync(cancellationToken)];

    private Task<int> AnzahlAsync(UnterlagenBereich bereich, Guid id, CancellationToken cancellationToken) =>
        bereich == UnterlagenBereich.Allgemein
            ? context.Set<UnterlageAbschnitt>().CountAsync(abschnitt => abschnitt.UnterlageId == id, cancellationToken)
            : context.Set<MandantUnterlageAbschnitt>().CountAsync(abschnitt => abschnitt.UnterlageId == id, cancellationToken);

    internal static UnterlageView View(UnterlagenBereich bereich, UnterlageFassung unterlage, int abschnitte) => new(
        unterlage.Id,
        bereich,
        unterlage.Titel,
        unterlage.Art,
        unterlage.JahrVon,
        unterlage.JahrBis,
        unterlage.Herausgeber,
        unterlage.QuelleAdresse,
        unterlage.Stand,
        unterlage.Aktiv,
        unterlage.ErsetztDurchId,
        unterlage.Durchsuchbar,
        unterlage.Dateiname,
        unterlage.MediaType,
        unterlage.Vorbereitung,
        unterlage.Eingebettet,
        unterlage.AngelegtAm,
        abschnitte,
        unterlage.Version);

    // --- Checks -------------------------------------------------------------------------------------

    private static UnterlageDaten? Daten(UnterlageEingabe eingabe) =>
        Fehler(eingabe).Count == 0
            ? new UnterlageDaten(eingabe.Titel!, eingabe.Art!.Value, eingabe.JahrVon!.Value, eingabe.JahrBis ?? eingabe.JahrVon!.Value, eingabe.Herausgeber!, eingabe.QuelleAdresse, eingabe.Stand!.Value)
            : null;

    private static List<FieldError> Fehler(UnterlageEingabe eingabe)
    {
        var fehler = new List<FieldError>();
        if (eingabe.Art is null)
        {
            fehler.Add(new FieldError("art", FieldErrorCode.Required));
        }

        if (eingabe.JahrVon is null)
        {
            fehler.Add(new FieldError("jahrVon", FieldErrorCode.Required));
        }

        if (eingabe.Stand is null)
        {
            fehler.Add(new FieldError("stand", FieldErrorCode.Required));
        }

        var daten = new UnterlageDaten(
            eingabe.Titel ?? string.Empty,
            eingabe.Art ?? UnterlageArt.Sonstiges,
            eingabe.JahrVon ?? UnterlageFassung.ErstesJahr,
            eingabe.JahrBis ?? eingabe.JahrVon ?? UnterlageFassung.ErstesJahr,
            eingabe.Herausgeber ?? string.Empty,
            eingabe.QuelleAdresse,
            eingabe.Stand ?? default);
        foreach (var (feld, code) in UnterlageFassung.Pruefen(daten))
        {
            if (fehler.All(eintrag => eintrag.Field != feld))
            {
                fehler.Add(new FieldError(feld, code switch
                {
                    "Required" => FieldErrorCode.Required,
                    "TooLong" => FieldErrorCode.TooLong,
                    "OutOfRange" => FieldErrorCode.OutOfRange,
                    _ => FieldErrorCode.InvalidValue,
                }));
            }
        }

        return fehler;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Unterlage {UnterlageId} ({Area}) stored with {Sections} sections, {Bytes} bytes.")]
    private static partial void LogStored(ILogger logger, Guid unterlageId, string area, int sections, int bytes);

    [LoggerMessage(Level = LogLevel.Information, Message = "Steuerwissen searched for {Year}: {Sections} sections, {Hits} hits, by meaning {ByMeaning}.")]
    private static partial void LogSearched(ILogger logger, int year, int sections, int hits, bool byMeaning);
}
