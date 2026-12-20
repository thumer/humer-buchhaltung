using System.Globalization;
using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Jahresabschluss;
using HumerBuchhaltung.Domain.Audit;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Buchhaltung;

/// <summary>
/// What a Buchung has to pass before it counts, in one place for every way it comes about: entered
/// by hand (<see cref="BuchungService"/>) or confirmed from the Eingang (<c>VorschlagService</c>).
/// The shape of the fields, the references within the open Mandant, the rules of its year, the lock
/// of reported periods and the same document booked twice. One instance per request: what it reads
/// (Kategorien, existing references) is read once.
/// </summary>
internal sealed class BuchungChecks(AppDbContext context)
{
    public const string BelegIdsField = "belegIds";

    private readonly Dictionary<(Type Type, Guid Id), bool> _exists = [];
    private Dictionary<Guid, Kategorie>? _kategorien;

    /// <summary>The signed-in person confirms: no Buchung without a person.</summary>
    public static Confirmation Confirm(IActorProvider actors, TimeProvider time)
    {
        var actor = actors.Current;
        if (actor.Kind != AuditActorKind.User || actor.Id is not { } userId)
        {
            throw new InvalidOperationException("A Buchung is entered and confirmed by a signed-in person only.");
        }

        return new Confirmation(userId, time.GetUtcNow());
    }

    /// <summary>
    /// The shape of the fields and the references within the open Mandant: what every Buchung needs to
    /// be stored at all, a Vorschlag included. The rules of the year are not part of it.
    /// </summary>
    public async Task<List<FieldError>> ShapeAndReferencesAsync(BuchungData data, IReadOnlyList<FieldError> more, CancellationToken cancellationToken)
    {
        var errors = Buchung.Validate(data).Concat(more).ToList();
        if (errors.Count > 0)
        {
            return errors;
        }

        foreach (var reference in Buchung.References(data))
        {
            if (!await ExistsAsync(reference.EntityType, reference.Id, cancellationToken))
            {
                errors.Add(new FieldError(reference.Field, FieldErrorCode.UnknownReference));
            }
        }

        return errors;
    }

    /// <summary>
    /// The shape of the fields, the references within the open Mandant and the rules of the year
    /// the Buchung belongs to. Returns the refusal, or the Stichtag of a valid input.
    /// </summary>
    public async Task<(BuchungResult? Invalid, BuchungStichtag? Stichtag)> CheckAsync(
        BuchungData data,
        BuchungPerioden perioden,
        IReadOnlyList<FieldError> more,
        CancellationToken cancellationToken)
    {
        var errors = await ShapeAndReferencesAsync(data, more, cancellationToken);
        if (errors.Count > 0)
        {
            return (BuchungResult.Invalid(errors, []), null);
        }

        var art = data.Art!.Value;
        var stichtag = perioden.Stichtag(art, data.Belegdatum!.Value, data.Leistungsdatum, data.Zahlungsdatum, data.Positionen!.Select(position => Checker.Clean(position?.Steuerschluessel)));
        var ruleErrors = Rules(data, art, stichtag, await KategorienAsync(cancellationToken));
        ruleErrors.AddRange(StatusRules(data, stichtag, perioden));
        if (ruleErrors.Count > 0)
        {
            return (BuchungResult.Invalid([], ruleErrors), null);
        }

        // Whether a report can contain it at all decides whether a reported period locks it (BuchungPerioden).
        var ohneUva = BuchungPerioden.BeruehrtKeineKennzahl(data.Positionen!.Select(position => Checker.Clean(position!.Steuerschluessel)!), stichtag.Tag.Year);
        return (null, stichtag with { OhneUva = ohneUva });
    }

    /// <summary>
    /// A key reserved for one Umsatzsteuer status (<see cref="Steuerschluessel.NurFuerUmsatzsteuer"/>, „KU“ for a
    /// Kleinunternehmer) only where the Steuerprofil on the day of the service (else the Belegdatum) has that status, so that
    /// an ordinary sale of a business taxed regularly never drops out of the UVA with it.
    /// </summary>
    private static List<BuchungRuleError> StatusRules(BuchungData data, BuchungStichtag stichtag, BuchungPerioden perioden)
    {
        var jahr = stichtag.Tag.Year;
        if (!Regelwerke.Exists(jahr))
        {
            return [];
        }

        var regelwerk = Regelwerke.ForJahr(jahr);
        var status = perioden.UmsatzsteuerStatusOn(data.Leistungsdatum ?? data.Belegdatum!.Value);
        var errors = new List<BuchungRuleError>();
        var positionen = data.Positionen!;
        for (var index = 0; index < positionen.Count; index++)
        {
            if (Checker.Clean(positionen[index]?.Steuerschluessel) is { } code
                && regelwerk.TryGetSteuerschluessel(code, out var key)
                && !key.PasstZu(status))
            {
                errors.Add(new BuchungRuleError(string.Create(CultureInfo.InvariantCulture, $"positionen.{index}.steuerschluessel"), BuchungRule.SteuerschluesselNurFuerStatus, code, key.NurFuerUmsatzsteuer?.ToString()));
            }
        }

        return errors;
    }

    /// <summary>
    /// The lock of a closed year (S1-14): the first closed year among those a Buchung with these dates counts in
    /// (<see cref="JahresabschlussRegel.Jahre(BuchungStichtag, BuchungPerioden, int?, DateOnly?)"/>)
    /// and the <paramref name="weitere"/> years the step names itself (the date of a document the application writes now);
    /// null when none is closed. <paramref name="field"/> is the date that put it there; a closed year of payment names the
    /// Zahlungsdatum.
    /// </summary>
    public async Task<BuchungSperre?> AbgeschlossenAsync(
        BuchungStichtag stichtag,
        BuchungPerioden perioden,
        int? eaJahr,
        DateOnly? zahlungsdatum,
        string? field,
        CancellationToken cancellationToken,
        params int[] weitere)
    {
        var abgeschlossen = await Jahresabschluss.Jahresabschluesse.JahreAsync(context, cancellationToken);
        var jahre = JahresabschlussRegel.Jahre(stichtag, perioden, eaJahr, zahlungsdatum).Concat(weitere);
        return JahresabschlussRegel.ErstesAbgeschlossenes(jahre, abgeschlossen) is { } jahr
            ? new BuchungSperre(null, field is null ? null : eaJahr is null && zahlungsdatum?.Year == jahr ? "zahlungsdatum" : field, null, jahr)
            : null;
    }

    /// <summary>
    /// The lock of a closed year for a stored Buchung as it counts now; see
    /// <see cref="AbgeschlossenAsync(BuchungStichtag, BuchungPerioden, int?, DateOnly?, string?, CancellationToken, int[])"/>.
    /// A Vorschlag counts nowhere, so no closed year locks it: it can always be rejected (confirming it is checked anew).
    /// </summary>
    public async Task<BuchungSperre?> AbgeschlossenAsync(Buchung buchung, BuchungPerioden perioden, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(buchung);
        ArgumentNullException.ThrowIfNull(perioden);
        return buchung.Status == BuchungStatus.Vorschlag
            ? null
            : await AbgeschlossenAsync(perioden.Stichtag(buchung), perioden, buchung.EaJahr, buchung.Zahlungsdatum, null, cancellationToken);
    }

    /// <summary>The report that locks the day that decides, or null while its period is open (or it belongs to none yet).</summary>
    public static BuchungSperre? Sperre(BuchungStichtag stichtag, string? field, BuchungPerioden perioden) =>
        perioden.GemeldetIn(stichtag) is { } meldung ? new BuchungSperre(meldung.Bezeichnung, field, null) : null;

    /// <summary>
    /// Where a Buchung entered or changed with this Stichtag (its own dates) goes (<see cref="BuchungPerioden.Einordnen"/>):
    /// its own open period; for positions of a reported period that feed only Vorsteuer the open period it is caught up in
    /// (the Stichtag returned carries it); otherwise the lock of the reported period, which takes it only as a Nachtrag.
    /// </summary>
    public static (BuchungSperre? Sperre, BuchungStichtag Stichtag) Einordnen(BuchungData data, BuchungStichtag stichtag, string? field, BuchungPerioden perioden, DateOnly? bisherNachgeholtAb = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        var einordnung = perioden.Einordnen(stichtag, data.Positionen ?? [], bisherNachgeholtAb);
        return einordnung switch
        {
            { NachholenIn: { } zeitraum } => (null, stichtag with { NachgeholtAb = zeitraum.Von }),
            { Gemeldet: { } meldung } => (new BuchungSperre(meldung.Bezeichnung, field, null), stichtag),
            _ => (null, stichtag),
        };
    }

    /// <summary>Whether every Kategorie named is regelmäßig wiederkehrend: only then a Buchung may count in a neighbouring year.</summary>
    public async Task<bool> AlleWiederkehrendAsync(IEnumerable<Guid> kategorieIds, CancellationToken cancellationToken)
    {
        var kategorien = await KategorienAsync(cancellationToken);
        var ids = kategorieIds.ToList();
        return ids.Count > 0 && ids.All(id => kategorien.TryGetValue(id, out var kategorie) && kategorie.RegelmaessigWiederkehrend);
    }

    /// <summary>The Kategorien of the open Mandant by ID, read once per request.</summary>
    public Task<Dictionary<Guid, Kategorie>> KategorienLesenAsync(CancellationToken cancellationToken) => KategorienAsync(cancellationToken);

    /// <summary>
    /// The Buchungen that already stand for the same business case as <paramref name="neu"/>, by the rule
    /// <see cref="Geschaeftsfall"/>: likely or sure, best first, at most <see cref="MaxDoppelte"/>. Only Buchungen that count
    /// (no Storno, not cancelled, no Vorschlag): booking a document anew after its Storno is right. Booking it again would
    /// count it twice. <paramref name="nurGleicheNummer"/> stops only for the same Belegnummer (an invoice the application
    /// writes, whose number is new by itself).
    /// </summary>
    public async Task<IReadOnlyList<GeschaeftsfallTreffer>> DoppelteAsync(
        GeschaeftsfallSeite neu,
        BuchungPerioden perioden,
        CancellationToken cancellationToken,
        bool nurGleicheNummer = false)
    {
        ArgumentNullException.ThrowIfNull(neu);
        // The Kurzform shows the Stichtag, which depends on the keys: read with the Positionen. (No IgnoreAutoIncludes anywhere
        // in the query, also not in the subquery: it would apply to the whole query.)
        var kandidaten = (await Geschaeftsfaelle.KandidatenAsync(
                Geschaeftsfaelle.Zaehlende(context),
                neu.Brutto is { } brutto ? [brutto] : [],
                neu.GeschaeftspartnerId is { } partner ? [partner] : [],
                cancellationToken))
            .Where(buchung => Geschaeftsfaelle.Vergleichbar(neu, buchung))
            .ToList();
        var kurzformen = await Geschaeftsfaelle.KurzformenAsync(context, kandidaten, perioden, cancellationToken);
        return
        [
            .. Geschaeftsfaelle.Vergleichen(neu, kurzformen, GeschaeftsfallStaerke.Wahrscheinlich)
                .Where(entry => !nurGleicheNummer || entry.Vergleich.Gruende.Contains(GeschaeftsfallGrund.GleicheBelegnummer))
                .Take(MaxDoppelte)
                .Select(entry => Geschaeftsfaelle.Treffer(entry.Buchung, entry.Vergleich)),
        ];
    }

    /// <summary>The most counterparts a refused Buchung names.</summary>
    public const int MaxDoppelte = 10;

    /// <summary>
    /// The Belege a new Buchung or Vorschlag takes along, tracked so that they are laid to it with the
    /// same save. Each must be in the open Mandant (the context sees no other), wait for the
    /// Belegprüfung, not be discarded and not be the PDF of a Lohnzettel; otherwise the whole input is refused and nothing
    /// changes.
    /// </summary>
    public async Task<(BuchungResult? Invalid, List<Beleg> Belege)> BelegeZumErfassenAsync(IReadOnlyList<Guid>? ids, CancellationToken cancellationToken)
    {
        var wanted = (ids ?? []).Distinct().ToList();
        if (wanted.Count == 0)
        {
            return (null, []);
        }

        if (wanted.Count > BuchungEingabe.MaxBelege)
        {
            return (BuchungResult.Invalid([new FieldError(BelegIdsField, FieldErrorCode.TooMany, BuchungEingabe.MaxBelege)], []), []);
        }

        var belege = await context.Set<Beleg>().Where(beleg => wanted.Contains(beleg.Id)).ToListAsync(cancellationToken);
        BuchungRule? rule = belege.Count < wanted.Count ? BuchungRule.BelegUnbekannt
            : belege.Any(beleg => beleg.VerworfenAm is not null) ? BuchungRule.BelegVerworfen
            : belege.Any(beleg => beleg.BuchungId is not null) ? BuchungRule.BelegSchonZugeordnet
            : await Belege.BelegZuordnung.BeimLohnzettel(context).AnyAsync(id => wanted.Contains(id), cancellationToken) ? BuchungRule.BelegBeimLohnzettel
            : null;
        return rule is { } broken ? (BuchungResult.Invalid([], [new BuchungRuleError(BelegIdsField, broken)]), []) : (null, belege);
    }

    private static List<BuchungRuleError> Rules(BuchungData data, BuchungArt art, BuchungStichtag stichtag, IReadOnlyDictionary<Guid, Kategorie> kategorien)
    {
        var jahr = stichtag.Tag.Year;
        if (!Regelwerke.Exists(jahr))
        {
            // Without the rules of the year, rates and Kennzahlen would be guesses.
            return [new BuchungRuleError(stichtag.Field, BuchungRule.KeinRegelwerk, Jahr: jahr)];
        }

        var regelwerk = Regelwerke.ForJahr(jahr);
        var kind = art == BuchungArt.Einnahme ? KategorieKind.Einnahme : KategorieKind.Ausgabe;
        var errors = new List<BuchungRuleError>();
        var positionen = data.Positionen!;
        for (var index = 0; index < positionen.Count; index++)
        {
            var position = positionen[index];
            string Field(string name) => string.Create(CultureInfo.InvariantCulture, $"positionen.{index}.{name}");

            var kategorie = kategorien[position.KategorieId!.Value];
            if (kategorie.Kind != kind)
            {
                errors.Add(new BuchungRuleError(Field("kategorieId"), BuchungRule.KategoriePasstNicht, kategorie.Name, Art: art));
            }

            var code = Checker.Clean(position.Steuerschluessel)!;
            if (!regelwerk.TryGetSteuerschluessel(code, out var key))
            {
                errors.Add(new BuchungRuleError(Field("steuerschluessel"), BuchungRule.SteuerschluesselUnbekannt, code, Jahr: jahr));
            }
            else if (key.Kind != kind)
            {
                errors.Add(new BuchungRuleError(Field("steuerschluessel"), BuchungRule.SteuerschluesselPasstNicht, key.Label, Art: art));
            }
            else if (kategorie.NichtAnsetzbar && key.UvaZuordnungen.Count > 0)
            {
                // Kept for information only (own work of the partners, costs of the land): no cost of the business, so no
                // Vorsteuer either (§ 12 Abs. 1 UStG needs a service to the business). Only a key that feeds no Kennzahl.
                errors.Add(new BuchungRuleError(Field("steuerschluessel"), BuchungRule.KategorieNichtAnsetzbar, kategorie.Name, kategorie.Hinweis));
            }
            else if (key.NurFuerZeile is { } zeile && kategorie.AuswertungszeileFor(jahr) != zeile)
            {
                // A key reserved for one line (the Eigenverbrauch) would otherwise take an ordinary sale out of the UVA.
                errors.Add(new BuchungRuleError(Field("steuerschluessel"), BuchungRule.SteuerschluesselNurFuerZeile, key.Label, ZeilenLabel(regelwerk, zeile), jahr));
            }
            else if (key.RatePercent == 0m && position.Umsatzsteuer != 0m)
            {
                errors.Add(new BuchungRuleError(Field("umsatzsteuer"), BuchungRule.UmsatzsteuerOhneSatz, key.Label));
            }

            if (art == BuchungArt.Einnahme && position.PrivatanteilProzent is > 0m)
            {
                errors.Add(new BuchungRuleError(Field("privatanteilProzent"), BuchungRule.PrivatanteilNurBeiAusgabe));
            }
        }

        // An innergemeinschaftlicher Erwerb counts by its invoice (Art. 19 Abs. 2 BMR); a position feeding other Kennzahlen
        // would count by payment or Leistung. One Buchung counts in one period, so they cannot share one. Without Kennzahl
        // (VSt0) a position may stay with the Erwerb.
        if (ErwerbGemischt(positionen.Select(position => Checker.Clean(position!.Steuerschluessel)), regelwerk) is { } erwerb)
        {
            errors.Add(new BuchungRuleError(string.Create(CultureInfo.InvariantCulture, $"positionen.{erwerb.Index}.steuerschluessel"), BuchungRule.ErwerbGemischt, erwerb.Label));
        }

        // No money flows only where the partners take something privately: the Eigenverbrauch, an Einnahme of its line.
        var eigenverbrauch = Domain.Eigenverbrauch.EigenverbrauchJahr.Auswertungszeile;
        if (data.Zahlungsweg == Zahlungsweg.Entnahme
            && (art != BuchungArt.Einnahme || positionen.Any(position => kategorien[position!.KategorieId!.Value].AuswertungszeileFor(jahr) != eigenverbrauch)))
        {
            errors.Add(new BuchungRuleError("zahlungsweg", BuchungRule.EntnahmeNurEigenverbrauch, Hinweis: ZeilenLabel(regelwerk, eigenverbrauch), Jahr: jahr));
        }

        return errors;
    }

    /// <summary>
    /// When an innergemeinschaftlicher Erwerb shares the positions with a key that feeds other Kennzahlen: the first such
    /// other position and the label of the Erwerb's key; else null. Unknown keys are left to their own check.
    /// </summary>
    public static (int Index, string Label)? ErwerbGemischt(IEnumerable<string?> steuerschluessel, Jahresregelwerk regelwerk)
    {
        ArgumentNullException.ThrowIfNull(regelwerk);
        var keys = steuerschluessel.Select(code => code is not null && regelwerk.TryGetSteuerschluessel(code, out var key) ? key : null).ToList();
        if (keys.FirstOrDefault(key => key is { IsInnergemeinschaftlicherErwerb: true }) is not { } erwerb)
        {
            return null;
        }

        var andere = keys.FindIndex(key => key is { IsInnergemeinschaftlicherErwerb: false, UvaZuordnungen.Count: > 0 });
        return andere < 0 ? null : (andere, erwerb.Label);
    }

    private static string ZeilenLabel(Jahresregelwerk regelwerk, string zeile) =>
        regelwerk.Gliederung.TryGet(zeile, out var line) ? line.Label : zeile;

    private async Task<Dictionary<Guid, Kategorie>> KategorienAsync(CancellationToken cancellationToken) =>
        _kategorien ??= await context.Set<Kategorie>().AsNoTracking().ToDictionaryAsync(kategorie => kategorie.Id, cancellationToken);

    private async Task<bool> ExistsAsync(Type type, Guid id, CancellationToken cancellationToken)
    {
        if (type == typeof(Kategorie))
        {
            return (await KategorienAsync(cancellationToken)).ContainsKey(id);
        }

        if (!_exists.TryGetValue((type, id), out var exists))
        {
            exists = type == typeof(Geschaeftspartner)
                ? await context.Set<Geschaeftspartner>().AnyAsync(partner => partner.Id == id, cancellationToken)
                : await context.Set<TechnischeAnlage>().AnyAsync(anlage => anlage.Id == id, cancellationToken);
            _exists[(type, id)] = exists;
        }

        return exists;
    }
}
