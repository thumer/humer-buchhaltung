using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Application.Pruefung;
using HumerBuchhaltung.Domain.Audit;
using HumerBuchhaltung.Domain.Pruefung;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Buchhaltung;
using HumerBuchhaltung.Infrastructure.Identity;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Pruefung;

/// <remarks>
/// Every hint comes from the rules of the Fachkern (<see cref="Pruefregeln"/>) and the further sources registered
/// (<see cref="IPruefhinweisgeber"/>) over what <see cref="PruefGrundlagenLader"/> prepares; this service only puts them beside
/// the stored decisions, records the run and stores decisions. Hints are never stored: the same books give the same hints.
/// </remarks>
internal sealed class PruefungService(
    AppDbContext context,
    MandantScope scope,
    IActorProvider actors,
    TimeProvider time,
    PruefGrundlagenLader lader,
    IEnumerable<IPruefhinweisgeber> hinweisgeber,
    IAssistentModell modell,
    PruefDurchsichtSperre durchsichten) : IPruefungService
{
    private Guid MandantId =>
        scope.CurrentMandantId ?? throw new InvalidOperationException("No Mandant is open; the access check must run first.");

    public async Task<PruefungResult<PruefungView>> LaufAsync(int? jahr, string? zeitraum, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var (anfrage, fehler) = await lader.AnfrageAsync(jahr, zeitraum, cancellationToken);
        if (anfrage is null)
        {
            return PruefungResult<PruefungView>.Invalid(fehler!);
        }

        // The view first: it shows the run before this one.
        var view = await AnsehenAsync(anfrage, cancellationToken);
        await LaufErfassenAsync(anfrage.Umfang, view.Zahlen, cancellationToken);
        return PruefungResult<PruefungView>.Ok(view);
    }

    public async Task<PruefungResult<PruefungView>> AnsehenAsync(int? jahr, string? zeitraum, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var (anfrage, fehler) = await lader.AnfrageAsync(jahr, zeitraum, cancellationToken);
        return anfrage is null
            ? PruefungResult<PruefungView>.Invalid(fehler!)
            : PruefungResult<PruefungView>.Ok(await AnsehenAsync(anfrage, cancellationToken));
    }

    /// <summary>The hints of the scope beside the decisions, the last run and the last review as stored; only reads.</summary>
    private async Task<PruefungView> AnsehenAsync(PruefAnfrage anfrage, CancellationToken cancellationToken)
    {
        var (grundlagen, bewertet) = await BewertenAsync(anfrage.Umfang, cancellationToken);
        var zahlen = PruefBewertung.Zaehlen(bewertet);
        var vorher = await LaufLesenAsync(anfrage.Umfang, cancellationToken);
        var durchsicht = await context.Set<PruefDurchsicht>().AsNoTracking().SingleOrDefaultAsync(entry => entry.Umfang == anfrage.Umfang.Kennung, cancellationToken);
        var namen = await NamenAsync([.. bewertet.Select(entry => entry.Entscheidung?.EntschiedenVon), vorher?.GelaufenVon, durchsicht?.DurchgesehenVon], cancellationToken);
        var vorherigerLauf = vorher is null ? null : new PruefLaufView(vorher.GelaufenAm, Name(namen, vorher.GelaufenVon), vorher.Zahlen);
        var umfang = anfrage.Umfang;
        return new PruefungView(
            umfang.Jahr,
            umfang.Zeitraum,
            umfang.Bezeichnung,
            umfang.Von,
            umfang.Bis,
            grundlagen.Heute,
            grundlagen.Regelwerk is not null,
            zahlen,
            [.. bewertet.Where(entry => entry.IstOffen).Select(entry => View(entry, namen))],
            [.. bewertet.Where(entry => entry.Zustand == PruefhinweisZustand.Entschieden).Select(entry => View(entry, namen))],
            anfrage.Zeitraeume,
            vorherigerLauf,
            new PruefDurchsichtStand(
                modell.IsAvailable,
                durchsichten.Laeuft(MandantId),
                durchsicht is null
                    ? null
                    : new PruefDurchsichtLetzte(
                        durchsicht.DurchgesehenAm,
                        Name(namen, durchsicht.DurchgesehenVon),
                        durchsicht.Durchgesehen,
                        durchsicht.Gesamt,
                        durchsicht.Anzahl,
                        durchsicht.DatenStand != PruefDurchsichtRegeln.DatenStand(grundlagen))),
            [.. bewertet.Where(entry => entry.Zustand == PruefhinweisZustand.GeaendertSeitDurchsicht).Select(entry => View(entry, namen))]);
    }

    public async Task<PruefungResult<PruefStandView>> StandAsync(int? jahr, string? zeitraum, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var (anfrage, fehler) = await lader.AnfrageAsync(jahr, zeitraum, cancellationToken);
        if (anfrage is null)
        {
            return PruefungResult<PruefStandView>.Invalid(fehler!);
        }

        var (_, bewertet) = await BewertenAsync(anfrage.Umfang, cancellationToken);
        var zahlen = PruefBewertung.Zaehlen(bewertet);
        var lauf = await LaufLesenAsync(anfrage.Umfang, cancellationToken);
        var namen = await NamenAsync([lauf?.GelaufenVon], cancellationToken);
        var umfang = anfrage.Umfang;
        return PruefungResult<PruefStandView>.Ok(new PruefStandView(
            umfang.Jahr,
            umfang.Zeitraum,
            umfang.Bezeichnung,
            zahlen,
            zahlen.Sauber,
            lauf is null ? null : new PruefLaufView(lauf.GelaufenAm, Name(namen, lauf.GelaufenVon), lauf.Zahlen)));
    }

    public async Task<PruefungResult<IReadOnlyList<PruefEntscheidungView>>> EntscheidenAsync(PruefEntscheidungEingabe eingabe, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eingabe);
        var mandantId = MandantId;
        var (anfrage, fehler) = await lader.AnfrageAsync(eingabe.Jahr, eingabe.Zeitraum, cancellationToken);
        var schluessel = (eingabe.Schluessel ?? []).Where(entry => !string.IsNullOrWhiteSpace(entry)).Distinct(StringComparer.Ordinal).ToList();
        List<FieldError> errors = [.. Pruefentscheidung.Validate(eingabe.Begruendung)];
        if (fehler is not null)
        {
            errors.Insert(0, fehler);
        }

        if (schluessel.Count == 0)
        {
            errors.Add(new FieldError("schluessel", FieldErrorCode.Required));
        }
        else if (schluessel.Count > PruefEntscheidungEingabe.MaxSchluessel)
        {
            errors.Add(new FieldError("schluessel", FieldErrorCode.TooMany, PruefEntscheidungEingabe.MaxSchluessel));
        }

        if (errors.Count > 0 || anfrage is null)
        {
            return PruefungResult<IReadOnlyList<PruefEntscheidungView>>.Invalid([.. errors]);
        }

        // Only what the rules find now can be decided: the key and the stand come from them, never from the request.
        var (_, bewertet) = await BewertenAsync(anfrage.Umfang, cancellationToken);
        var hinweise = bewertet.ToDictionary(entry => entry.Hinweis.Schluessel, entry => entry.Hinweis, StringComparer.Ordinal);
        if (schluessel.Any(entry => !hinweise.ContainsKey(entry)))
        {
            return PruefungResult<IReadOnlyList<PruefEntscheidungView>>.Failed(PruefungFailure.NichtMehrAktuell);
        }

        // Several at once only for plain hints: an error or a finding to look at is decided on its own, with its own reason.
        if (schluessel.Count > 1 && schluessel.Any(key => hinweise[key].Schwere != PruefSchwere.Hinweis))
        {
            return PruefungResult<IReadOnlyList<PruefEntscheidungView>>.Invalid(new FieldError("schluessel", FieldErrorCode.Inconsistent));
        }

        var confirmation = BuchungChecks.Confirm(actors, time);
        var bestehend = await context.Set<Pruefentscheidung>().Where(entscheidung => schluessel.Contains(entscheidung.Schluessel)).ToDictionaryAsync(entscheidung => entscheidung.Schluessel, StringComparer.Ordinal, cancellationToken);
        var entschieden = new List<Pruefentscheidung>();
        foreach (var key in schluessel)
        {
            if (bestehend.TryGetValue(key, out var entscheidung))
            {
                entscheidung.Erneuern(hinweise[key], eingabe.Begruendung!, confirmation);
            }
            else
            {
                entscheidung = Pruefentscheidung.Create(Guid.CreateVersion7(), mandantId, hinweise[key], eingabe.Begruendung!, confirmation);
                context.Add(entscheidung);
            }

            entschieden.Add(entscheidung);
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Someone decided one of them at the same moment (one decision per key, and its version).
            context.ChangeTracker.Clear();
            return PruefungResult<IReadOnlyList<PruefEntscheidungView>>.Failed(PruefungFailure.Stale);
        }

        var namen = await NamenAsync([confirmation.UserId], cancellationToken);
        return PruefungResult<IReadOnlyList<PruefEntscheidungView>>.Ok([.. entschieden.Select(entscheidung => View(entscheidung, namen))]);
    }

    public async Task<PruefungResult<PruefEntscheidungView>> ZuruecknehmenAsync(Guid id, int? version, CancellationToken cancellationToken)
    {
        _ = MandantId;
        var entscheidung = await context.Set<Pruefentscheidung>().SingleOrDefaultAsync(entry => entry.Id == id, cancellationToken);
        if (entscheidung is null)
        {
            return PruefungResult<PruefEntscheidungView>.Failed(PruefungFailure.NotFound);
        }

        if (version is { } gelesen && gelesen != entscheidung.Version)
        {
            return PruefungResult<PruefEntscheidungView>.Failed(PruefungFailure.Stale);
        }

        var namen = await NamenAsync([entscheidung.EntschiedenVon], cancellationToken);
        var view = View(entscheidung, namen);
        context.Remove(entscheidung);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            context.ChangeTracker.Clear();
            return PruefungResult<PruefEntscheidungView>.Failed(PruefungFailure.Stale);
        }

        return PruefungResult<PruefEntscheidungView>.Ok(view);
    }

    /// <summary>The hints of the scope from every source, beside the stored decisions.</summary>
    private async Task<(PruefGrundlagen Grundlagen, IReadOnlyList<BewerteterPruefhinweis> Bewertet)> BewertenAsync(PruefUmfang umfang, CancellationToken cancellationToken)
    {
        var grundlagen = await lader.LadenAsync(umfang, cancellationToken);
        var hinweise = new List<Pruefhinweis>(Pruefregeln.Pruefe(grundlagen));
        foreach (var geber in hinweisgeber)
        {
            hinweise.AddRange(await geber.HinweiseAsync(grundlagen, cancellationToken));
        }

        var entscheidungen = await context.Set<Pruefentscheidung>().AsNoTracking().ToListAsync(cancellationToken);
        return (grundlagen, PruefBewertung.Bewerten(Pruefregeln.Ordnen(hinweise), entscheidungen));
    }

    private Task<Prueflauf?> LaufLesenAsync(PruefUmfang umfang, CancellationToken cancellationToken) =>
        context.Set<Prueflauf>().AsNoTracking().SingleOrDefaultAsync(lauf => lauf.Umfang == umfang.Kennung, cancellationToken);

    /// <summary>Overwrites the last run of the scope. A run at the same moment may win; the record is a log, not a lock.</summary>
    private async Task LaufErfassenAsync(PruefUmfang umfang, PruefZahlen zahlen, CancellationToken cancellationToken)
    {
        var actor = actors.Current;
        var lauf = await context.Set<Prueflauf>().SingleOrDefaultAsync(entry => entry.Umfang == umfang.Kennung, cancellationToken);
        if (lauf is null)
        {
            lauf = Prueflauf.Create(Guid.CreateVersion7(), MandantId, umfang.Kennung);
            context.Add(lauf);
        }

        lauf.Erfassen(time.GetUtcNow(), actor.Kind == AuditActorKind.User ? actor.Id : null, zahlen);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            context.ChangeTracker.Clear();
        }
    }

    private async Task<Dictionary<Guid, string>> NamenAsync(IReadOnlyCollection<Guid?> ids, CancellationToken cancellationToken)
    {
        var wanted = ids.OfType<Guid>().Distinct().ToList();
        return wanted.Count == 0
            ? []
            : await context.Set<AppUser>().AsNoTracking()
                .Where(user => wanted.Contains(user.Id))
                .ToDictionaryAsync(user => user.Id, user => user.DisplayName, cancellationToken);
    }

    private static string? Name(Dictionary<Guid, string> namen, Guid? id) => id is { } key ? namen.GetValueOrDefault(key) : null;

    private static PruefhinweisView View(BewerteterPruefhinweis entry, Dictionary<Guid, string> namen) =>
        new(
            entry.Hinweis.Schluessel,
            entry.Hinweis.Regel,
            Pruefregeln.Titel(entry.Hinweis.Regel),
            entry.Hinweis.Schwere,
            entry.Hinweis.Quelle,
            entry.Hinweis.Text,
            [.. entry.Hinweis.Verweise.Select(PruefVerweisView.From)],
            entry.Zustand,
            entry.Entscheidung is { } entscheidung ? View(entscheidung, namen) : null);

    private static PruefEntscheidungView View(Pruefentscheidung entscheidung, Dictionary<Guid, string> namen) =>
        new(entscheidung.Id, entscheidung.Schluessel, entscheidung.Regel, entscheidung.Begruendung, Name(namen, entscheidung.EntschiedenVon), entscheidung.EntschiedenAm, entscheidung.Version);
}
