using System.Linq.Expressions;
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
using Microsoft.Extensions.Options;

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
    IOptions<AssistentOptions> options,
    TimeProvider time,
    ILogger<SteuerwissenService> logger,
    ITexterkennung texterkennung) : ISteuerwissenService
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

        var lesung = UnterlagenText.PdfLesen(inhalt, cancellationToken, out var zuUmfangreich);
        if (zuUmfangreich)
        {
            return UnterlageResult<UnterlageView>.Failed(UnterlageFailure.ZuUmfangreich);
        }

        if (lesung is null)
        {
            return UnterlageResult<UnterlageView>.Failed(UnterlageFailure.KeinText);
        }

        if (lesung.Scan)
        {
            // A scan is stored without sections and read in the background. Refused, a mixed PDF keeps its text layer.
            var ablehnung = await ScanPruefenAsync(bereich, lesung.Seiten, cancellationToken);
            if (ablehnung is null)
            {
                return await SpeichernAsync(bereich, geprueft, inhalt, "application/pdf", ".pdf", datei.Dateiname, [], ersetzt, cancellationToken, texterkennung: true);
            }

            if (lesung.Abschnitte.Count == 0)
            {
                return UnterlageResult<UnterlageView>.Failed(ablehnung.Value);
            }
        }

        var abschnitte = lesung.Abschnitte;
        if (abschnitte.Count == 0)
        {
            return UnterlageResult<UnterlageView>.Failed(UnterlageFailure.KeinText);
        }

        if (abschnitte.Count > UnterlagenText.MaxAbschnitte)
        {
            return UnterlageResult<UnterlageView>.Failed(UnterlageFailure.ZuUmfangreich);
        }

        return await SpeichernAsync(bereich, geprueft, inhalt, "application/pdf", ".pdf", datei.Dateiname, abschnitte, ersetzt, cancellationToken);
    }

    /// <summary>
    /// Why a scan of <paramref name="seiten"/> pages cannot be read now, or null: no recognition set up, more pages than one
    /// recognition reads, or not enough pages left in the month (of the Mandant, or of the general Unterlagen).
    /// </summary>
    private async Task<UnterlageFailure?> ScanPruefenAsync(UnterlagenBereich bereich, int seiten, CancellationToken cancellationToken)
    {
        if (!texterkennung.IsAvailable)
        {
            return UnterlageFailure.KeinText;
        }

        if (seiten > options.Value.TexterkennungMaxSeiten)
        {
            return UnterlageFailure.ZuVieleSeiten;
        }

        var (verbraucht, limit) = await verbrauch.TexterkennungMonatAsync(bereich == UnterlagenBereich.Allgemein, cancellationToken);
        return verbraucht + seiten > limit ? UnterlageFailure.TexterkennungLimit : null;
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

        if (abschnitte.Count > UnterlagenText.MaxAbschnitte)
        {
            return UnterlageResult<UnterlageView>.Failed(UnterlageFailure.ZuUmfangreich);
        }

        return await SpeichernAsync(bereich, geprueft, Encoding.UTF8.GetBytes(text!), "text/markdown", ".md", null, abschnitte, ersetzt, cancellationToken);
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

        // First of every section only what the search by meaning needs: its place and its vector, no text.
        var abschnitte = new List<SuchAbschnitt>();
        if (passend.Count > 0)
        {
            var ids = passend.Keys.ToList();
            abschnitte.AddRange((await context.Set<UnterlageAbschnitt>().AsNoTracking()
                    .Where(abschnitt => ids.Contains(abschnitt.UnterlageId))
                    .Select(abschnitt => new { abschnitt.Id, abschnitt.UnterlageId, abschnitt.Nr, abschnitt.Seite, abschnitt.Einbettung })
                    .ToListAsync(cancellationToken))
                .Select(abschnitt => new SuchAbschnitt(UnterlagenBereich.Allgemein, passend[abschnitt.UnterlageId], abschnitt.Id, abschnitt.Nr, abschnitt.Seite, abschnitt.Einbettung)));
        }

        if (passendEigene.Count > 0)
        {
            var ids = passendEigene.Keys.ToList();
            abschnitte.AddRange((await context.Set<MandantUnterlageAbschnitt>().AsNoTracking()
                    .Where(abschnitt => ids.Contains(abschnitt.UnterlageId))
                    .Select(abschnitt => new { abschnitt.Id, abschnitt.UnterlageId, abschnitt.Nr, abschnitt.Seite, abschnitt.Einbettung })
                    .ToListAsync(cancellationToken))
                .Select(abschnitt => new SuchAbschnitt(UnterlagenBereich.Mandant, passendEigene[abschnitt.UnterlageId], abschnitt.Id, abschnitt.Nr, abschnitt.Seite, abschnitt.Einbettung)));
        }

        // By meaning where sections have a vector of the length set and the question gets one; by words always, as a fallback and a help.
        var laenge = options.Value.EmbeddingDimensionen * sizeof(float);
        float[]? frageVektor = null;
        if (abschnitte.Any(abschnitt => abschnitt.Einbettung?.Length == laenge))
        {
            var antwort = await modell.EinbettenAsync(new EinbettungsAnfrage(Zweck, [frage]), cancellationToken);
            frageVektor = antwort.Vektoren is [var vektor] ? vektor : null;
        }

        // Then the text only of sections that hold a word of the question (see SuchRegeln.LikeMuster); for every other one the
        // share of the words is what its title has, as before when the text was read too.
        var suchwoerter = SuchRegeln.Suchwoerter(frage);
        var texte = await WortTexteAsync(suchwoerter, [.. passend.Keys], [.. passendEigene.Keys], cancellationToken);
        var bewertet = abschnitte
            .Select(abschnitt =>
            {
                var bedeutung = frageVektor is null ? null : SuchRegeln.Aehnlichkeit(frageVektor, abschnitt.Einbettung);
                var woerter = texte.TryGetValue(abschnitt.Id, out var text)
                    ? SuchRegeln.Wortanteil(suchwoerter, $"{abschnitt.Unterlage.Titel} {text.Ueberschrift} {text.Text}")
                    : SuchRegeln.Wortanteil(suchwoerter, abschnitt.Unterlage.Titel);
                var passung = bedeutung is { } wert ? (0.8 * wert) + (0.2 * woerter) : woerter;
                var gefunden = bedeutung is { } aehnlich ? aehnlich >= SuchRegeln.MindestAehnlichkeit || woerter >= 0.5 : woerter >= SuchRegeln.MindestWortanteil;
                return (abschnitt, passung, gefunden, nachBedeutung: bedeutung is not null);
            })
            .Where(kandidat => kandidat.gefunden)
            .OrderByDescending(kandidat => kandidat.passung)
            .Take(Math.Clamp(hoechstens, 1, 10))
            .ToList();

        // Last the text of the hits found by meaning or by their title alone.
        await TexteDerTrefferAsync(texte, [.. bewertet.Select(kandidat => kandidat.abschnitt)], cancellationToken);
        var treffer = bewertet
            .Where(kandidat => texte.ContainsKey(kandidat.abschnitt.Id)) // A Unterlage deleted while the search ran has no text any more.
            .Select(kandidat => new SteuerwissenTreffer(
                kandidat.abschnitt.Bereich,
                kandidat.abschnitt.Unterlage.Id,
                kandidat.abschnitt.Unterlage.Titel,
                kandidat.abschnitt.Unterlage.Art,
                kandidat.abschnitt.Unterlage.Herausgeber,
                kandidat.abschnitt.Unterlage.Stand,
                kandidat.abschnitt.Unterlage.JahrVon,
                kandidat.abschnitt.Unterlage.JahrBis,
                kandidat.abschnitt.Nr,
                kandidat.abschnitt.Seite,
                texte[kandidat.abschnitt.Id].Ueberschrift,
                texte[kandidat.abschnitt.Id].Text,
                Math.Round(Math.Clamp(kandidat.passung, 0, 1), 3),
                kandidat.nachBedeutung))
            .ToList();
        LogSearched(logger, jahr, abschnitte.Count, texte.Count, treffer.Count, frageVektor is not null);
        return new SteuerwissenSuche(jahr, treffer, vorhandeneJahre);
    }

    /// <summary>A section as the first step of the search reads it: where it stands and its vector, without its text.</summary>
    private sealed record SuchAbschnitt(UnterlagenBereich Bereich, UnterlageFassung Unterlage, Guid Id, int Nr, int? Seite, byte[]? Einbettung);

    /// <summary>
    /// Heading and text of the sections of these versions that may hold a word of the question – found by the database with a
    /// pattern per word that takes every way of writing it (umlauts, „ss“, accents), so that what is read stays small.
    /// </summary>
    private async Task<Dictionary<Guid, (string? Ueberschrift, string Text)>> WortTexteAsync(
        IReadOnlyList<string> suchwoerter, List<Guid> allgemeine, List<Guid> eigene, CancellationToken cancellationToken)
    {
        var texte = new Dictionary<Guid, (string? Ueberschrift, string Text)>();
        if (suchwoerter.Count == 0)
        {
            return texte;
        }

        var muster = suchwoerter.Select(SuchRegeln.LikeMuster).ToList();
        if (allgemeine.Count > 0)
        {
            foreach (var abschnitt in await context.Set<UnterlageAbschnitt>().AsNoTracking()
                .Where(abschnitt => allgemeine.Contains(abschnitt.UnterlageId))
                .Where(EinesDerMuster<UnterlageAbschnitt>(muster))
                .Select(abschnitt => new { abschnitt.Id, abschnitt.Ueberschrift, abschnitt.Text })
                .ToListAsync(cancellationToken))
            {
                texte[abschnitt.Id] = (abschnitt.Ueberschrift, abschnitt.Text);
            }
        }

        if (eigene.Count > 0)
        {
            foreach (var abschnitt in await context.Set<MandantUnterlageAbschnitt>().AsNoTracking()
                .Where(abschnitt => eigene.Contains(abschnitt.UnterlageId))
                .Where(EinesDerMuster<MandantUnterlageAbschnitt>(muster))
                .Select(abschnitt => new { abschnitt.Id, abschnitt.Ueberschrift, abschnitt.Text })
                .ToListAsync(cancellationToken))
            {
                texte[abschnitt.Id] = (abschnitt.Ueberschrift, abschnitt.Text);
            }
        }

        return texte;
    }

    /// <summary>
    /// „Text or heading like one of the patterns“, as one condition the database evaluates: <c>Text LIKE @p0 OR Ueberschrift
    /// LIKE @p0 OR …</c>. The patterns are parameters; they hold letters, „%“ and „[…]“ only.
    /// </summary>
    private static Expression<Func<TAbschnitt, bool>> EinesDerMuster<TAbschnitt>(IReadOnlyList<string> muster)
        where TAbschnitt : UnterlagenAbschnitt
    {
        var abschnitt = Expression.Parameter(typeof(TAbschnitt), "abschnitt");
        var like = typeof(DbFunctionsExtensions).GetMethod(nameof(DbFunctionsExtensions.Like), [typeof(DbFunctions), typeof(string), typeof(string)])!;
        var functions = Expression.Constant(EF.Functions);
        Expression? bedingung = null;
        foreach (var wort in muster)
        {
            // A captured value, so that the database gets a parameter, not a literal.
            Expression<Func<string>> parameter = () => wort;
            foreach (var feld in new[] { nameof(UnterlagenAbschnitt.Text), nameof(UnterlagenAbschnitt.Ueberschrift) })
            {
                var teil = Expression.Call(like, functions, Expression.Property(abschnitt, feld), parameter.Body);
                bedingung = bedingung is null ? teil : Expression.OrElse(bedingung, teil);
            }
        }

        return Expression.Lambda<Func<TAbschnitt, bool>>(bedingung ?? Expression.Constant(false), abschnitt);
    }
    /// <summary>Adds heading and text of the hits not read yet – a handful at most.</summary>
    private async Task TexteDerTrefferAsync(Dictionary<Guid, (string? Ueberschrift, string Text)> texte, List<SuchAbschnitt> treffer, CancellationToken cancellationToken)
    {
        var allgemeine = treffer.Where(abschnitt => abschnitt.Bereich == UnterlagenBereich.Allgemein && !texte.ContainsKey(abschnitt.Id)).Select(abschnitt => abschnitt.Id).ToList();
        var eigene = treffer.Where(abschnitt => abschnitt.Bereich == UnterlagenBereich.Mandant && !texte.ContainsKey(abschnitt.Id)).Select(abschnitt => abschnitt.Id).ToList();
        if (allgemeine.Count > 0)
        {
            foreach (var abschnitt in await context.Set<UnterlageAbschnitt>().AsNoTracking()
                .Where(abschnitt => allgemeine.Contains(abschnitt.Id))
                .Select(abschnitt => new { abschnitt.Id, abschnitt.Ueberschrift, abschnitt.Text })
                .ToListAsync(cancellationToken))
            {
                texte[abschnitt.Id] = (abschnitt.Ueberschrift, abschnitt.Text);
            }
        }

        if (eigene.Count > 0)
        {
            foreach (var abschnitt in await context.Set<MandantUnterlageAbschnitt>().AsNoTracking()
                .Where(abschnitt => eigene.Contains(abschnitt.Id))
                .Select(abschnitt => new { abschnitt.Id, abschnitt.Ueberschrift, abschnitt.Text })
                .ToListAsync(cancellationToken))
            {
                texte[abschnitt.Id] = (abschnitt.Ueberschrift, abschnitt.Text);
            }
        }
    }

    public Task<AllgemeinerVerbrauchView> AllgemeinerVerbrauchAsync(CancellationToken cancellationToken) => verbrauch.AllgemeinMonatAsync(cancellationToken);

    /// <summary>What a search and preparation are recorded as in the use of the model.</summary>
    internal const string Zweck = "Steuerwissen";

    // --- Deleting -----------------------------------------------------------------------------------

    public async Task<UnterlageResult<UnterlageLoeschung>> LoeschenAsync(UnterlagenBereich bereich, Guid id, int? version, CancellationToken cancellationToken)
    {
        if (version is not { } gelesen)
        {
            return UnterlageResult<UnterlageLoeschung>.Invalid([new FieldError("version", FieldErrorCode.Required)]);
        }

        // All versions of the place, without text: a handful of rows each, and the chain is found among them.
        var alle = await Fassungen(bereich).AsNoTracking()
            .Select(fassung => new { fassung.Id, fassung.ErsetztDurchId, fassung.Version })
            .ToListAsync(cancellationToken);
        var neueste = alle.SingleOrDefault(fassung => fassung.Id == id);
        if (neueste is null)
        {
            return UnterlageResult<UnterlageLoeschung>.Failed(UnterlageFailure.NotFound);
        }

        if (neueste.ErsetztDurchId is not null)
        {
            return UnterlageResult<UnterlageLoeschung>.Failed(UnterlageFailure.Ersetzt);
        }

        if (neueste.Version != gelesen)
        {
            return UnterlageResult<UnterlageLoeschung>.Failed(UnterlageFailure.Stale);
        }

        // Back along the chain: the version the newest replaced, the one that one replaced, and so on.
        var ersetzteVon = alle.Where(fassung => fassung.ErsetztDurchId is not null).ToLookup(fassung => fassung.ErsetztDurchId!.Value, fassung => fassung.Id);
        var kette = new HashSet<Guid>();
        var offen = new Queue<Guid>([id]);
        while (offen.TryDequeue(out var naechste))
        {
            if (kette.Add(naechste))
            {
                foreach (var frueher in ersetzteVon[naechste])
                {
                    offen.Enqueue(frueher);
                }
            }
        }

        var ids = kette.ToList();
        List<UnterlageFassung>? geloescht = null;
        var failure = await context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            context.ChangeTracker.Clear();
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            var zeilen = await Fassungen(bereich).Where(fassung => ids.Contains(fassung.Id)).ToListAsync(cancellationToken);
            if (zeilen.Count != ids.Count || zeilen.Single(fassung => fassung.Id == id) is not { ErsetztDurchId: null } stand || stand.Version != gelesen)
            {
                // Replaced, changed or partly gone meanwhile: the person decides again with what is there now.
                return UnterlageFailure.Stale;
            }

            // The sections hold the text and the vectors and are never recorded in the change log: they go in the database
            // without being loaded. The versions go through the change log, as deleted, with their data.
            if (bereich == UnterlagenBereich.Allgemein)
            {
                await context.Set<UnterlageAbschnitt>().Where(abschnitt => ids.Contains(abschnitt.UnterlageId)).ExecuteDeleteAsync(cancellationToken);
            }
            else
            {
                await context.Set<MandantUnterlageAbschnitt>().Where(abschnitt => ids.Contains(abschnitt.UnterlageId)).ExecuteDeleteAsync(cancellationToken);
            }

            context.RemoveRange(zeilen);
            try
            {
                await context.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                context.ChangeTracker.Clear();
                return UnterlageFailure.Stale;
            }

            await transaction.CommitAsync(cancellationToken);
            geloescht = zeilen;
            return (UnterlageFailure?)null;
        });
        if (failure is { } grund)
        {
            return UnterlageResult<UnterlageLoeschung>.Failed(grund);
        }

        // The rows are gone; a file left behind would be one without a row, reached by nothing, so the files go now.
        foreach (var fassung in geloescht!)
        {
            try
            {
                await documents.DeleteAsync(fassung.Datei, CancellationToken.None);
            }
#pragma warning disable CA1031 // The Unterlage is deleted; a file that could not be removed is only logged and stays unreachable.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                LogFileNotDeleted(logger, fassung.Datei, exception.GetType().Name);
            }
        }

        LogDeleted(logger, id, bereich.ToString(), geloescht.Count);
        var titel = geloescht.Single(fassung => fassung.Id == id).Titel;
        return UnterlageResult<UnterlageLoeschung>.Ok(new UnterlageLoeschung(id, titel, geloescht.Count));
    }

    /// <summary>The versions of a place: the general ones, or those of the open Mandant (the context limits them to it).</summary>
    private IQueryable<UnterlageFassung> Fassungen(UnterlagenBereich bereich)
    {
        if (bereich == UnterlagenBereich.Allgemein)
        {
            return context.Set<Unterlage>();
        }

        _ = MandantId;
        return context.Set<MandantUnterlage>();
    }

    // --- Storing ------------------------------------------------------------------------------------

    private async Task<UnterlageResult<UnterlageView>> SpeichernAsync(
        UnterlagenBereich bereich,
        UnterlageDaten daten,
        byte[] inhalt,
        string mediaType,
        string endung,
        string? dateiname,
        IReadOnlyList<TextAbschnitt> abschnitte,
        Guid? ersetzt,
        CancellationToken cancellationToken,
        bool texterkennung = false)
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
                context.Add(Scan(MandantUnterlage.Create(id, mandant, daten, datei, mediaType, dateiname, jetzt), texterkennung));
                context.AddRange(abschnitte.Select((abschnitt, index) => MandantUnterlageAbschnitt.Create(Guid.CreateVersion7(), mandant, id, index + 1, abschnitt.Seite, abschnitt.Ueberschrift, abschnitt.Text)));
            }
            else
            {
                context.Add(Scan(Unterlage.Create(id, daten, datei, mediaType, dateiname, jetzt), texterkennung));
                context.AddRange(abschnitte.Select((abschnitt, index) => UnterlageAbschnitt.Create(Guid.CreateVersion7(), id, index + 1, abschnitt.Seite, abschnitt.Ueberschrift, abschnitt.Text)));
            }

            if (ersetzt is { } alt)
            {
                // Checked before, but another request may have replaced it meanwhile: then this one does not stand.
                var alte = await LadenAsync(bereich, alt, tracked: true, cancellationToken);
                if (alte is not { ErsetztDurchId: null })
                {
                    await VerwerfenAsync(datei);
                    return UnterlageResult<UnterlageView>.Failed(alte is null ? UnterlageFailure.NotFound : UnterlageFailure.Ersetzt);
                }

                alte.ErsetzenDurch(id);
            }

            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Two new versions of the same one at once: the first stands, the second is answered as replaced.
            await VerwerfenAsync(datei);
            return UnterlageResult<UnterlageView>.Failed(UnterlageFailure.Ersetzt);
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
        return UnterlageResult<UnterlageView>.Ok(View(bereich, gespeichert, abschnitte.Count));
    }

    /// <summary>A scan waits for its text, read in the background before it is prepared.</summary>
    private static T Scan<T>(T unterlage, bool texterkennung)
        where T : UnterlageFassung
    {
        if (texterkennung)
        {
            unterlage.TextErkennen();
        }

        return unterlage;
    }

    /// <summary>Forgets what this request was about to store, and its file: nothing refers to it.</summary>
    private async Task VerwerfenAsync(string datei)
    {
        context.ChangeTracker.Clear();
        await documents.DeleteAsync(datei, CancellationToken.None);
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
        unterlage.Version,
        unterlage.Texterkennung,
        unterlage.TexterkennungProblem);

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

    [LoggerMessage(Level = LogLevel.Information, Message = "Steuerwissen searched for {Year}: {Sections} sections, {TextsRead} texts read, {Hits} hits, by meaning {ByMeaning}.")]
    private static partial void LogSearched(ILogger logger, int year, int sections, int textsRead, int hits, bool byMeaning);

    [LoggerMessage(Level = LogLevel.Information, Message = "Unterlage {UnterlageId} ({Area}) deleted for good with {Versions} versions, their sections and files.")]
    private static partial void LogDeleted(ILogger logger, Guid unterlageId, string area, int versions);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Unterlage deleted, but its file {Datei} could not be removed ({ErrorType}); it stays in the store without a row.")]
    private static partial void LogFileNotDeleted(ILogger logger, string datei, string errorType);
}
