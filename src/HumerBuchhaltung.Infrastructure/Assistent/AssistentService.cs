using System.Text.Json;
using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Assistent;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Pruefung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Infrastructure.Assistent;

/// <remarks>
/// <para>
/// Every query is limited to the open Mandant by the context itself; the tools reach data only through the services of the
/// application in the same scope. Nothing the model writes is carried out: a card changes the books only through
/// <see cref="UebernehmenAsync"/>, called by a person.
/// </para>
/// <para>
/// Once the question is stored, the answer runs to its end with its own time limit, whatever happens to the request (the
/// person may leave the page); the thread shows it when it is opened again. One answer at a time per thread: the mark on the
/// thread is guarded by its version, so two questions at the same moment cannot both start.
/// </para>
/// </remarks>
internal sealed partial class AssistentService(
    AppDbContext context,
    MandantScope scope,
    IActorProvider actors,
    IAssistentModell modell,
    IEnumerable<IAssistentWerkzeug> werkzeuge,
    IVorschlagService vorschlaege,
    IBuchungService buchungen,
    IAssistentVerbrauchService verbrauch,
    IOptions<AssistentOptions> options,
    TimeProvider time,
    ILogger<AssistentService> logger) : IAssistentService
{
    /// <summary>The calm sentence for an answer that ended with the process (a restart while it ran).</summary>
    internal const string VerlorenSatz = "Die Antwort ging verloren, weil die Anwendung inzwischen neu gestartet wurde. Bitte die Frage noch einmal stellen.";

    private readonly AssistentOptions _options = options.Value;

    private Guid MandantId =>
        scope.CurrentMandantId ?? throw new InvalidOperationException("No Mandant is open; the access check must run first.");

    private Guid Person => actors.Current.Id ?? throw new InvalidOperationException("The Assistent is used by a signed-in person only.");

    /// <summary>A mark older than this is left over from a process that ended in the middle of an answer.</summary>
    private TimeSpan LaengsterLauf => _options.Gesamtzeit + TimeSpan.FromMinutes(1);

    private DateOnly Heute => AssistentVerbrauchService.Heute(time);

    public async Task<AssistentStatus> StatusAsync(CancellationToken cancellationToken)
    {
        _ = MandantId;
        return new AssistentStatus(modell.IsAvailable, modell.IsAvailable ? modell.Quelle : null, await verbrauch.MonatAsync(cancellationToken));
    }

    public async Task<IReadOnlyList<AssistentThreadKopf>> ListAsync(bool archiviert, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var threads = await context.Set<AssistentThread>().AsNoTracking()
            .Where(thread => archiviert ? thread.ArchiviertAm != null : thread.ArchiviertAm == null)
            .OrderByDescending(thread => thread.ZuletztAktivAm)
            .Take(200)
            .Select(thread => new { Thread = thread, Nachrichten = context.Set<AssistentNachricht>().Count(nachricht => nachricht.ThreadId == thread.Id) })
            .ToListAsync(cancellationToken);
        var namen = await NamenAsync(threads.Select(entry => entry.Thread.AngelegtVon), cancellationToken);
        var jetzt = time.GetUtcNow();
        return [.. threads.Select(entry => Kopf(entry.Thread, entry.Nachrichten, namen, jetzt))];
    }

    public async Task<AssistentResult<AssistentThreadView>> CreateAsync(AssistentThreadEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        var titel = eingabe.Titel?.Trim();
        if (titel is { Length: > AssistentThread.TitelMaxLength })
        {
            return AssistentResult<AssistentThreadView>.Invalid(new FieldError("titel", FieldErrorCode.TooLong, AssistentThread.TitelMaxLength));
        }

        if (eingabe.Pruefhinweis is { } bezug && BezugFehler(bezug) is { } fehler)
        {
            return AssistentResult<AssistentThreadView>.Invalid(fehler);
        }

        var thread = AssistentThread.Create(Guid.CreateVersion7(), MandantId, string.IsNullOrEmpty(titel) ? AssistentRegeln.NeuerThread : titel, Person, time.GetUtcNow());
        if (eingabe.Pruefhinweis is { } hinweis)
        {
            thread.ZuPruefhinweis(hinweis.Jahr, string.IsNullOrWhiteSpace(hinweis.Zeitraum) ? null : hinweis.Zeitraum.Trim(), hinweis.Schluessel.Trim());
        }

        context.Add(thread);
        await context.SaveChangesAsync(cancellationToken);
        return AssistentResult<AssistentThreadView>.Ok((await GetAsync(thread.Id, cancellationToken))!);
    }

    public async Task<AssistentThreadView?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var mandantId = MandantId;
        var thread = await context.Set<AssistentThread>().AsNoTracking().SingleOrDefaultAsync(entry => entry.Id == id, cancellationToken);
        if (thread is null)
        {
            return null;
        }

        // An answer that ended with the process (a restart while it ran) is closed now, with a sentence instead of the answer.
        if (thread.LaeuftSeit is not null && !thread.Laeuft(time.GetUtcNow(), LaengsterLauf))
        {
            await VerloreneAntwortAbschliessenAsync(mandantId, id, cancellationToken);
            thread = await context.Set<AssistentThread>().AsNoTracking().SingleAsync(entry => entry.Id == id, cancellationToken);
        }

        var nachrichten = await context.Set<AssistentNachricht>().AsNoTracking()
            .Where(nachricht => nachricht.ThreadId == id)
            .OrderBy(nachricht => nachricht.ErstelltAm).ThenBy(nachricht => nachricht.Id)
            .ToListAsync(cancellationToken);
        var karten = await context.Set<AssistentKarte>().AsNoTracking()
            .Where(karte => karte.ThreadId == id)
            .OrderBy(karte => karte.Id)
            .ToListAsync(cancellationToken);
        var namen = await NamenAsync(
            [thread.AngelegtVon, .. thread.LaeuftFuer is { } fuer ? new[] { fuer } : Array.Empty<Guid>(), .. nachrichten.Select(n => n.VerfasserId).OfType<Guid>(), .. karten.Select(k => k.ErledigtVon).OfType<Guid>()],
            cancellationToken);
        var verweise = await VerweiseAsync(nachrichten, cancellationToken);
        var jetzt = time.GetUtcNow();
        var laeuft = thread.Laeuft(jetzt, LaengsterLauf);
        return new AssistentThreadView(
            Kopf(thread, nachrichten.Count, namen, jetzt),
            [
                .. nachrichten.Select(nachricht => new AssistentNachrichtView(
                    nachricht.Id,
                    nachricht.Rolle,
                    nachricht.Art,
                    nachricht.VerfasserId is { } verfasser ? namen.GetValueOrDefault(verfasser, "Person") : null,
                    nachricht.ErstelltAm,
                    nachricht.Text,
                    verweise[nachricht.Id],
                    JsonSerializer.Deserialize<List<string>>(nachricht.Schritte, AssistentLauf.Json) ?? [],
                    [.. karten.Where(karte => karte.NachrichtId == nachricht.Id).Select(karte => KarteView(karte, namen))],
                    nachricht.EingabeTokens + nachricht.AusgabeTokens)),
            ],
            laeuft ? new AssistentLaufView(thread.LaeuftSeit!.Value, thread.LaeuftFuer is { } person ? namen.GetValueOrDefault(person) : null, thread.LaufSchritt) : null);
    }

    /// <summary>
    /// The citations of each message as they were written, those of a Unterlage deleted for good since marked as no longer
    /// there: their label is a copy and stays readable, only the way to the Unterlage is gone.
    /// </summary>
    private async Task<Dictionary<Guid, List<AssistentVerweis>>> VerweiseAsync(List<AssistentNachricht> nachrichten, CancellationToken cancellationToken)
    {
        var verweise = nachrichten.ToDictionary(nachricht => nachricht.Id, nachricht => JsonSerializer.Deserialize<List<AssistentVerweis>>(nachricht.Verweise, AssistentLauf.Json) ?? []);
        var zitiert = verweise.Values.SelectMany(liste => liste).Where(verweis => verweis.Art is VerweisArt.Unterlage or VerweisArt.EigeneUnterlage).ToList();
        if (zitiert.Count == 0)
        {
            return verweise;
        }

        var allgemeine = zitiert.Where(verweis => verweis.Art == VerweisArt.Unterlage).Select(UnterlageIdOf).OfType<Guid>().Distinct().ToList();
        var eigene = zitiert.Where(verweis => verweis.Art == VerweisArt.EigeneUnterlage).Select(UnterlageIdOf).OfType<Guid>().Distinct().ToList();
        var allgemeineDa = (await context.Set<Domain.Steuerwissen.Unterlage>().AsNoTracking().Where(unterlage => allgemeine.Contains(unterlage.Id)).Select(unterlage => unterlage.Id).ToListAsync(cancellationToken)).ToHashSet();
        var eigeneDa = (await context.Set<Domain.Steuerwissen.MandantUnterlage>().AsNoTracking().Where(unterlage => eigene.Contains(unterlage.Id)).Select(unterlage => unterlage.Id).ToListAsync(cancellationToken)).ToHashSet();
        bool Fehlt(AssistentVerweis verweis) => UnterlageIdOf(verweis) is { } id && verweis.Art switch
        {
            VerweisArt.Unterlage => !allgemeineDa.Contains(id),
            VerweisArt.EigeneUnterlage => !eigeneDa.Contains(id),
            _ => false,
        };

        return verweise.ToDictionary(entry => entry.Key, entry => entry.Value.Select(verweis => Fehlt(verweis) ? verweis with { NichtMehrHinterlegt = true } : verweis).ToList());

        // „<Unterlage>:<Abschnitt>“, as the tool of the Steuerwissen writes it.
        static Guid? UnterlageIdOf(AssistentVerweis verweis) => Guid.TryParse(verweis.Kennung.Split(':')[0], out var id) ? id : null;
    }

    public async Task<AssistentResult<AssistentThreadKopf>> UpdateAsync(Guid id, AssistentThreadAenderung aenderung, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(aenderung);
        _ = MandantId;
        if (aenderung.Version is not { } version)
        {
            return AssistentResult<AssistentThreadKopf>.Invalid(new FieldError("version", FieldErrorCode.Required));
        }

        var titel = aenderung.Titel?.Trim();
        if (aenderung.Titel is not null && string.IsNullOrEmpty(titel))
        {
            return AssistentResult<AssistentThreadKopf>.Invalid(new FieldError("titel", FieldErrorCode.Required));
        }

        if (titel is { Length: > AssistentThread.TitelMaxLength })
        {
            return AssistentResult<AssistentThreadKopf>.Invalid(new FieldError("titel", FieldErrorCode.TooLong, AssistentThread.TitelMaxLength));
        }

        var thread = await context.Set<AssistentThread>().SingleOrDefaultAsync(entry => entry.Id == id, cancellationToken);
        if (thread is null)
        {
            return AssistentResult<AssistentThreadKopf>.Failed(AssistentFailure.NotFound);
        }

        if (thread.Version != version)
        {
            return AssistentResult<AssistentThreadKopf>.Failed(AssistentFailure.Stale);
        }

        if (titel is not null && titel != thread.Titel)
        {
            thread.Rename(titel);
        }

        switch (aenderung.Archiviert)
        {
            case true when thread.ArchiviertAm is null:
                thread.Archivieren(time.GetUtcNow());
                break;
            case false when thread.ArchiviertAm is not null:
                thread.Zurueckholen();
                break;
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return AssistentResult<AssistentThreadKopf>.Failed(AssistentFailure.Stale);
        }

        var anzahl = await context.Set<AssistentNachricht>().CountAsync(nachricht => nachricht.ThreadId == id, cancellationToken);
        return AssistentResult<AssistentThreadKopf>.Ok(Kopf(thread, anzahl, await NamenAsync([thread.AngelegtVon], cancellationToken), time.GetUtcNow()));
    }

    public async Task<AssistentResult<AssistentThreadView>> SendenAsync(Guid threadId, AssistentFrage frage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(frage);
        var mandantId = MandantId;
        var person = Person;
        var text = frage.Text?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return AssistentResult<AssistentThreadView>.Invalid(new FieldError("text", FieldErrorCode.Required));
        }

        if (text.Length > AssistentRegeln.MaxFrageZeichen)
        {
            return AssistentResult<AssistentThreadView>.Invalid(new FieldError("text", FieldErrorCode.TooLong, AssistentRegeln.MaxFrageZeichen));
        }

        // An answer that ended with the process is closed first, so that its sentence stands before the new question.
        if (await context.Set<AssistentThread>().AsNoTracking().Where(entry => entry.Id == threadId).Select(entry => entry.LaeuftSeit).SingleOrDefaultAsync(cancellationToken) is { } seit
            && time.GetUtcNow() - seit >= LaengsterLauf)
        {
            await VerloreneAntwortAbschliessenAsync(mandantId, threadId, cancellationToken);
        }

        // Two tries: a rename by someone else at the same moment changes the version, too, and is no reason to refuse.
        AssistentThread? thread = null;
        AssistentNachricht? gestellt = null;
        var limitErreicht = false;
        for (var versuch = 1; gestellt is null; versuch++)
        {
            context.ChangeTracker.Clear();
            thread = await context.Set<AssistentThread>().SingleOrDefaultAsync(entry => entry.Id == threadId, cancellationToken);
            if (thread is null)
            {
                return AssistentResult<AssistentThreadView>.Failed(AssistentFailure.NotFound);
            }

            if (thread.ArchiviertAm is not null)
            {
                return AssistentResult<AssistentThreadView>.Failed(AssistentFailure.Archiviert);
            }

            if (!modell.IsAvailable)
            {
                return AssistentResult<AssistentThreadView>.Failed(AssistentFailure.NichtEingerichtet);
            }

            var jetzt = time.GetUtcNow();
            if (thread.Laeuft(jetzt, LaengsterLauf))
            {
                return await LaeuftAsync(thread, cancellationToken);
            }

            limitErreicht = (await verbrauch.MonatAsync(cancellationToken)).LimitErreicht;
            var nachricht = AssistentNachricht.Frage(Guid.CreateVersion7(), mandantId, thread.Id, person, jetzt, text);
            context.Add(nachricht);
            if (thread.Titel == AssistentRegeln.NeuerThread)
            {
                thread.Rename(AssistentRegeln.TitelAus(text));
            }

            if (limitErreicht)
            {
                // Nothing goes outside: the question stays, the answer is a sentence.
                thread.Beenden(jetzt);
                context.Add(AssistentNachricht.Antwort(
                    Guid.CreateVersion7(), mandantId, thread.Id, AssistentNachrichtArt.Limit, jetzt.AddTicks(1), LimitSatz(), "[]", "[]", null, 0, 0, 0, 0));
            }
            else
            {
                thread.Starten(person, jetzt, "liest die Frage");
            }

            try
            {
                await context.SaveChangesAsync(cancellationToken);
                gestellt = nachricht;
            }
            catch (DbUpdateConcurrencyException) when (versuch == 1)
            {
            }
            catch (DbUpdateConcurrencyException)
            {
                context.ChangeTracker.Clear();
                var aktuell = await context.Set<AssistentThread>().AsNoTracking().SingleAsync(entry => entry.Id == threadId, cancellationToken);
                return await LaeuftAsync(aktuell, cancellationToken);
            }
        }

        if (limitErreicht)
        {
            LogLimitReached(logger, threadId);
            return AssistentResult<AssistentThreadView>.Ok((await GetAsync(threadId, cancellationToken))!);
        }

        // From here the question is stored and the answer runs to its end, whatever happens to the request.
        var ct = CancellationToken.None;
        LaufErgebnis ergebnis;
        try
        {
            var (verlauf, gekuerzt) = await VerlaufAsync(threadId, gestellt.Id, text, ct);
            var lauf = new AssistentLauf(modell, werkzeuge, _options, logger);
            ergebnis = await lauf.AusfuehrenAsync(threadId, verlauf, gekuerzt, new AssistentLaufKontext(Heute), schritt => SchrittAsync(threadId, schritt), ct);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogRunFailed(logger, threadId, exception.GetType().Name);
            ergebnis = new LaufErgebnis(AssistentNachrichtArt.Fehler, AssistentLauf.Satz(ModellProblem.NichtErreichbar), [], [], [], ModellVerbrauch.Keiner, 0);
        }

        await AbschliessenAsync(mandantId, threadId, ergebnis, ct);
        return AssistentResult<AssistentThreadView>.Ok((await GetAsync(threadId, ct))!);
    }

    public async Task<AssistentResult<AssistentKarteView>> VerwerfenAsync(Guid karteId, AssistentKartenSchritt schritt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(schritt);
        var (karte, refusal) = await OffeneKarteAsync(karteId, schritt, cancellationToken);
        if (karte is null)
        {
            return refusal!;
        }

        karte.Verwerfen(Person, time.GetUtcNow());
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return AssistentResult<AssistentKarteView>.Failed(AssistentFailure.Stale);
        }

        return AssistentResult<AssistentKarteView>.Ok(KarteView(karte, await NamenAsync([Person], cancellationToken)));
    }

    public async Task<AssistentResult<AssistentKarteView>> UebernehmenAsync(Guid karteId, AssistentKartenSchritt schritt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(schritt);
        var person = Person;
        var (karte, refusal) = await OffeneKarteAsync(karteId, schritt, cancellationToken);
        if (karte is null)
        {
            return refusal!;
        }

        var inhalt = Inhalt(karte);
        var threadTitel = await context.Set<AssistentThread>().AsNoTracking().Where(thread => thread.Id == karte.ThreadId).Select(thread => thread.Titel).SingleAsync(cancellationToken);

        // The change of the books and the state of the card are one step: either both stand, or neither.
        var (ergebnisId, abgelehnt, stale) = await context.Database.CreateExecutionStrategy().ExecuteAsync(async Task<(Guid? Id, BuchungResult? Refused, bool Stale)> () =>
        {
            context.ChangeTracker.Clear();
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            var zeile = await context.Set<AssistentKarte>().SingleAsync(entry => entry.Id == karteId, cancellationToken);
            if (!zeile.IstOffen || zeile.Version != schritt.Version)
            {
                return (null, null, true);
            }

            Guid? id;
            BuchungResult? refused;
            if (zeile.Art == AssistentKartenArt.BuchungAnlegen)
            {
                var eingereicht = await vorschlaege.ProposeAsync(
                    new VorschlaegeEinreichen(Herkunft.Assistent, Urheber, [new VorschlagEingabe(Daten(inhalt), inhalt.BelegId is { } belegId ? [belegId] : null)]),
                    cancellationToken);
                id = eingereicht.Succeeded ? eingereicht.Ids[0] : null;
                refused = eingereicht.Succeeded ? null
                    : eingereicht.Fehler.Count > 0 ? eingereicht.Fehler[0].Result
                    : BuchungResult.Invalid(eingereicht.Errors, []);
            }
            else
            {
                (id, refused) = await KategorieAendernAsync(zeile, inhalt, cancellationToken);
            }

            if (refused is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return (null, refused, false);
            }

            zeile.Uebernehmen(person, time.GetUtcNow(), id!.Value);
            try
            {
                await context.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                await transaction.RollbackAsync(cancellationToken);
                return (null, null, true);
            }

            await transaction.CommitAsync(cancellationToken);
            return (id, null, false);
        });

        context.ChangeTracker.Clear();
        if (stale)
        {
            return AssistentResult<AssistentKarteView>.Failed(AssistentFailure.Stale);
        }

        if (abgelehnt is not null)
        {
            // What the books refuse now they will refuse again: the card closes and says why.
            var zeile = await context.Set<AssistentKarte>().SingleAsync(entry => entry.Id == karteId, cancellationToken);
            if (zeile.IstOffen)
            {
                zeile.NichtMehrMoeglich(person, time.GetUtcNow(), Grund(abgelehnt));
                try
                {
                    await context.SaveChangesAsync(cancellationToken);
                }
                catch (DbUpdateConcurrencyException)
                {
                    return AssistentResult<AssistentKarteView>.Failed(AssistentFailure.Stale);
                }
            }

            LogCardRefused(logger, karteId, abgelehnt.Failure?.ToString() ?? "-");
            return AssistentResult<AssistentKarteView>.Refused(abgelehnt);
        }

        LogCardTaken(logger, karteId, ergebnisId!.Value);
        var erledigt = await context.Set<AssistentKarte>().AsNoTracking().SingleAsync(entry => entry.Id == karteId, cancellationToken);
        return AssistentResult<AssistentKarteView>.Ok(KarteView(erledigt, await NamenAsync([person], cancellationToken)));
    }

    // --- Cards --------------------------------------------------------------------------------------

    private async Task<(AssistentKarte? Karte, AssistentResult<AssistentKarteView>? Refusal)> OffeneKarteAsync(Guid karteId, AssistentKartenSchritt schritt, CancellationToken cancellationToken)
    {
        _ = MandantId;
        if (schritt.Version is not { } version)
        {
            return (null, AssistentResult<AssistentKarteView>.Invalid(new FieldError("version", FieldErrorCode.Required)));
        }

        var karte = await context.Set<AssistentKarte>().SingleOrDefaultAsync(entry => entry.Id == karteId, cancellationToken);
        if (karte is null)
        {
            return (null, AssistentResult<AssistentKarteView>.Failed(AssistentFailure.NotFound));
        }

        if (!karte.IstOffen)
        {
            return (null, AssistentResult<AssistentKarteView>.Failed(AssistentFailure.KarteErledigt));
        }

        return karte.Version != version ? (null, AssistentResult<AssistentKarteView>.Failed(AssistentFailure.Stale)) : (karte, null);
    }

    /// <summary>
    /// Changes the Kategorie of the Buchung of the card through the books: only the version the card was drafted from, with
    /// the Positionen of the card set to their new Kategorie and everything else as it is now.
    /// </summary>
    private async Task<(Guid? Id, BuchungResult? Refused)> KategorieAendernAsync(AssistentKarte karte, KartenInhalt inhalt, CancellationToken cancellationToken)
    {
        var buchung = await buchungen.GetAsync(karte.BuchungId!.Value, cancellationToken);
        if (buchung is null)
        {
            return (null, BuchungResult.Failed(BuchungFailure.NotFound));
        }

        if (buchung.Version != karte.BuchungVersion)
        {
            return (null, BuchungResult.Failed(BuchungFailure.Stale));
        }

        var neu = inhalt.Positionen.Where(position => position.Nr is not null).ToDictionary(position => position.Nr!.Value, position => position.KategorieId);
        var eingabe = new BuchungEingabe(
            buchung.Art,
            buchung.GeschaeftspartnerId,
            buchung.Belegnummer,
            buchung.Belegdatum,
            buchung.Leistungsdatum,
            buchung.Zahlungsdatum,
            buchung.Zahlungsweg,
            buchung.TechnischeAnlageId,
            buchung.Begruendung,
            [
                .. buchung.Positionen.Select(position => new BuchungPositionData(
                    position.Bezeichnung,
                    neu.GetValueOrDefault(position.Nr, position.KategorieId),
                    position.Steuerschluessel,
                    position.Netto,
                    position.Umsatzsteuer,
                    position.Brutto,
                    position.PrivatanteilProzent)),
            ],
            TrotzdemSpeichern: true,
            Version: buchung.Version);
        var result = await buchungen.UpdateAsync(buchung.Id, eingabe, cancellationToken);
        return result.Value is { } view ? (view.Id, null) : (null, result);
    }

    private static BuchungData Daten(KartenInhalt inhalt) => new(
        inhalt.Art,
        inhalt.GeschaeftspartnerId,
        inhalt.Belegnummer,
        inhalt.Belegdatum,
        inhalt.Leistungsdatum,
        inhalt.Zahlungsdatum,
        inhalt.Zahlungsweg,
        null,
        inhalt.Begruendung,
        [.. inhalt.Positionen.Select(position => new BuchungPositionData(position.Bezeichnung, position.KategorieId, position.Steuerschluessel, position.Netto, position.Umsatzsteuer, position.Brutto, null))]);

    /// <summary>
    /// The Urheber of a Vorschlag from a card: the Assistent, nothing more. The title of a thread is the beginning of a
    /// question and may name a person; it does not travel into the data of the books.
    /// </summary>
    private const string Urheber = "Assistent";

    /// <summary>Why a card is no longer possible, in one sentence; the answer to the request says the details.</summary>
    private static string Grund(BuchungResult result) => result.Failure switch
    {
        BuchungFailure.NotFound => "Die Buchung gibt es nicht mehr.",
        BuchungFailure.Stale => "Die Buchung wurde inzwischen geändert. Bitte den Assistenten noch einmal fragen.",
        BuchungFailure.Locked => "Die Buchung gehört inzwischen zu einem abgeschlossenen Jahr; korrigiert wird im offenen Jahr.",
        BuchungFailure.Duplicate => "Diesen Beleg gibt es schon als Buchung.",
        BuchungFailure.Invalid => "Die Angaben bestehen die Prüfung nicht (mehr).",
        _ => "Das lässt sich nicht mehr übernehmen.",
    };

    private static KartenInhalt Inhalt(AssistentKarte karte) =>
        JsonSerializer.Deserialize<KartenInhalt>(karte.Daten, AssistentLauf.Json) ?? throw new InvalidOperationException("A stored card has no content.");

    private static AssistentKarteView KarteView(AssistentKarte karte, IReadOnlyDictionary<Guid, string> namen) => new(
        karte.Id,
        karte.Art,
        karte.Stand,
        Inhalt(karte),
        karte.BuchungId,
        karte.ErgebnisId,
        karte.ErledigtVon is { } von ? namen.GetValueOrDefault(von, "Person") : null,
        karte.ErledigtAm,
        karte.Grund,
        karte.Version);

    // --- Run ----------------------------------------------------------------------------------------

    /// <summary>
    /// The thread as the model reads it with the new question: the latest questions and answers within the limits (older
    /// ones left out, which the instructions then say), the marks of earlier answers replaced by the names they stood for.
    /// Calm sentences of failures and limits are no part of it.
    /// </summary>
    private async Task<(IReadOnlyList<ModellEintrag> Verlauf, bool Gekuerzt)> VerlaufAsync(Guid threadId, Guid frageId, string frage, CancellationToken cancellationToken)
    {
        var frueher = await context.Set<AssistentNachricht>().AsNoTracking()
            .Where(nachricht => nachricht.ThreadId == threadId && nachricht.Id != frageId && (nachricht.Art == AssistentNachrichtArt.Frage || nachricht.Art == AssistentNachrichtArt.Antwort))
            .OrderByDescending(nachricht => nachricht.ErstelltAm).ThenByDescending(nachricht => nachricht.Id)
            .Take(_options.MaxVerlaufNachrichten + 1)
            .ToListAsync(cancellationToken);
        var verlauf = new List<ModellEintrag>();
        var zeichen = frage.Length;
        var gekuerzt = frueher.Count > _options.MaxVerlaufNachrichten;
        foreach (var nachricht in frueher.Take(_options.MaxVerlaufNachrichten))
        {
            var text = nachricht.Rolle == AssistentRolle.Assistent
                ? AssistentRegeln.OhneMarken(nachricht.Text, JsonSerializer.Deserialize<List<AssistentVerweis>>(nachricht.Verweise, AssistentLauf.Json) ?? [])
                : nachricht.Text;
            if (zeichen + text.Length > _options.MaxVerlaufZeichen)
            {
                gekuerzt = true;
                break;
            }

            zeichen += text.Length;
            verlauf.Insert(0, new ModellText(nachricht.Rolle == AssistentRolle.Person ? ModellRolle.Person : ModellRolle.Assistent, text));
        }

        verlauf.Add(new ModellText(ModellRolle.Person, frage));
        return (verlauf, gekuerzt);
    }

    /// <summary>What the Assistent does now, for everyone who looks at the thread. Best effort: a missed step changes nothing.</summary>
    private async Task SchrittAsync(Guid threadId, string schritt)
    {
        for (var versuch = 1; versuch <= 2; versuch++)
        {
            var thread = await context.Set<AssistentThread>().SingleAsync(entry => entry.Id == threadId);
            thread.Schritt(schritt);
            try
            {
                await context.SaveChangesAsync();
                return;
            }
            catch (DbUpdateConcurrencyException)
            {
                context.ChangeTracker.Clear();
            }
        }
    }

    /// <summary>
    /// Stores the answer with its cards and frees the thread, in one save; retried when someone renamed the thread meanwhile.
    /// When that fails for good, the thread is freed with a calm sentence instead, as far as the database lets it; the tokens
    /// are counted already (the metered model recorded them with each call).
    /// </summary>
    private async Task AbschliessenAsync(Guid mandantId, Guid threadId, LaufErgebnis ergebnis, CancellationToken cancellationToken)
    {
        var antwortId = Guid.CreateVersion7();
        for (var versuch = 1; versuch <= 3; versuch++)
        {
            try
            {
                context.ChangeTracker.Clear();
                var jetzt = time.GetUtcNow();
                var thread = await context.Set<AssistentThread>().SingleAsync(entry => entry.Id == threadId, cancellationToken);
                thread.Beenden(jetzt);
                context.Add(Antwort(antwortId, mandantId, threadId, ergebnis, jetzt));
                foreach (var entwurf in ergebnis.Karten)
                {
                    context.Add(AssistentKarte.Create(
                        Guid.CreateVersion7(),
                        mandantId,
                        threadId,
                        antwortId,
                        entwurf.Art,
                        entwurf.Titel,
                        JsonSerializer.Serialize(entwurf.Inhalt, AssistentLauf.Json),
                        entwurf.BuchungId,
                        entwurf.BuchungVersion));
                }

                await context.SaveChangesAsync(cancellationToken);
                return;
            }
            catch (DbUpdateConcurrencyException) when (versuch < 3)
            {
            }
            catch (Exception exception) when (exception is DbUpdateException or InvalidOperationException or JsonException)
            {
                LogSaveFailed(logger, threadId, exception.GetType().Name);
                break;
            }
        }

        await FreigebenAsync(mandantId, threadId, AssistentLauf.Satz(ModellProblem.NichtErreichbar), cancellationToken);
    }

    /// <summary>Closes an answer that ended with the process: the sentence instead of the answer, and the thread is free again.</summary>
    private Task VerloreneAntwortAbschliessenAsync(Guid mandantId, Guid threadId, CancellationToken cancellationToken)
    {
        LogLostAnswer(logger, threadId);
        return FreigebenAsync(mandantId, threadId, VerlorenSatz, cancellationToken);
    }

    /// <summary>Frees the thread with a sentence in it. Best effort: when even this fails, the mark expires and the next look tries again.</summary>
    private async Task FreigebenAsync(Guid mandantId, Guid threadId, string satz, CancellationToken cancellationToken)
    {
        try
        {
            context.ChangeTracker.Clear();
            var thread = await context.Set<AssistentThread>().SingleAsync(entry => entry.Id == threadId, cancellationToken);
            if (thread.LaeuftSeit is null)
            {
                return;
            }

            var jetzt = time.GetUtcNow();
            thread.Beenden(jetzt);
            context.Add(Antwort(Guid.CreateVersion7(), mandantId, threadId, new LaufErgebnis(AssistentNachrichtArt.Fehler, satz, [], [], [], ModellVerbrauch.Keiner, 0), jetzt));
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is DbUpdateException or InvalidOperationException)
        {
            LogSaveFailed(logger, threadId, exception.GetType().Name);
        }
        finally
        {
            context.ChangeTracker.Clear();
        }
    }

    private AssistentNachricht Antwort(Guid id, Guid mandantId, Guid threadId, LaufErgebnis ergebnis, DateTimeOffset jetzt) =>
        AssistentNachricht.Antwort(
            id,
            mandantId,
            threadId,
            ergebnis.Art,
            jetzt,
            ergebnis.Text,
            JsonSerializer.Serialize(ergebnis.Verweise, AssistentLauf.Json),
            JsonSerializer.Serialize(ergebnis.Schritte, AssistentLauf.Json),
            modell.Quelle,
            ergebnis.Verbrauch.Eingabe,
            ergebnis.Verbrauch.GecachteEingabe,
            ergebnis.Verbrauch.Ausgabe,
            ergebnis.Aufrufe);

    private async Task<AssistentResult<AssistentThreadView>> LaeuftAsync(AssistentThread thread, CancellationToken cancellationToken)
    {
        var fuer = thread.LaeuftFuer is { } person ? (await NamenAsync([person], cancellationToken)).GetValueOrDefault(person) : null;
        return new AssistentResult<AssistentThreadView>(null, AssistentFailure.Laeuft, [], Fuer: fuer);
    }

    private string LimitSatz() =>
        $"Das Monatslimit für den Assistenten ist erreicht ({_options.MonatslimitTokens:N0} Tokens). Die Frage ist gespeichert, aber nicht an das Sprachmodell gegangen. Im nächsten Monat geht es wieder; bis dahin die Daten bitte auf den Seiten selbst ansehen.";

    // --- Shapes -------------------------------------------------------------------------------------

    private AssistentThreadKopf Kopf(AssistentThread thread, int nachrichten, IReadOnlyDictionary<Guid, string> namen, DateTimeOffset jetzt) => new(
        thread.Id,
        thread.Titel,
        thread.AngelegtAm,
        namen.GetValueOrDefault(thread.AngelegtVon, "Person"),
        thread.ZuletztAktivAm,
        thread.ArchiviertAm is not null,
        nachrichten,
        thread.Laeuft(jetzt, LaengsterLauf),
        thread.Version,
        thread.PruefhinweisSchluessel is { } schluessel && thread.PruefhinweisJahr is { } jahr ? new AssistentPruefhinweisBezug(jahr, thread.PruefhinweisZeitraum, schluessel) : null);

    /// <summary>
    /// What is wrong with the Prüfhinweis a new thread is to refer to: a key of the shape of one, a year of the Prüfung, a
    /// period of that year or none. Whether the hint is found now is up to the page of the Prüfung; the thread only keeps the way back.
    /// </summary>
    private static FieldError? BezugFehler(AssistentPruefhinweisBezug bezug)
    {
        if (string.IsNullOrWhiteSpace(bezug.Schluessel) || bezug.Schluessel.Trim().Length > Pruefhinweis.SchluesselMaxLength)
        {
            return new FieldError("pruefhinweis.schluessel", FieldErrorCode.InvalidValue);
        }

        if (bezug.Jahr is < 2000 or > 2100)
        {
            return new FieldError("pruefhinweis.jahr", FieldErrorCode.InvalidValue);
        }

        return string.IsNullOrWhiteSpace(bezug.Zeitraum) || (Voranmeldungszeitraum.TryParse(bezug.Zeitraum.Trim(), out var zeitraum) && zeitraum.Jahr == bezug.Jahr)
            ? null
            : new FieldError("pruefhinweis.zeitraum", FieldErrorCode.InvalidValue);
    }

    /// <summary>The names of the people as they are now; a person without name appears as „Person“.</summary>
    private async Task<IReadOnlyDictionary<Guid, string>> NamenAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken)
    {
        var gesucht = ids.Distinct().ToList();
        return gesucht.Count == 0
            ? new Dictionary<Guid, string>()
            : await context.Users.AsNoTracking().Where(user => gesucht.Contains(user.Id)).ToDictionaryAsync(user => user.Id, user => user.DisplayName, cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The answer in thread {ThreadId} could not be stored ({ExceptionType}); the thread is freed with a sentence as far as possible.")]
    private static partial void LogSaveFailed(ILogger logger, Guid threadId, string exceptionType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The answer in thread {ThreadId} ended with the process; closed with a sentence.")]
    private static partial void LogLostAnswer(ILogger logger, Guid threadId);

    [LoggerMessage(Level = LogLevel.Information, Message = "The monthly limit of the Assistent is reached; question in thread {ThreadId} answered with the limit sentence.")]
    private static partial void LogLimitReached(ILogger logger, Guid threadId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Assistent answer in thread {ThreadId} failed with {ExceptionType}; a calm sentence stands in the thread.")]
    private static partial void LogRunFailed(ILogger logger, Guid threadId, string exceptionType);

    [LoggerMessage(Level = LogLevel.Information, Message = "Assistent card {KarteId} taken over; result {ErgebnisId}.")]
    private static partial void LogCardTaken(ILogger logger, Guid karteId, Guid ergebnisId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Assistent card {KarteId} refused by the books ({Failure}) and closed.")]
    private static partial void LogCardRefused(ILogger logger, Guid karteId, string failure);
}
