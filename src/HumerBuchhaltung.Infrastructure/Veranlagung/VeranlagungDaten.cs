using HumerBuchhaltung.Application.Veranlagung;
using HumerBuchhaltung.Domain.Anlagen;
using HumerBuchhaltung.Domain.Anlagenverzeichnis;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Domain.Veranlagung;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Veranlagung;

/// <summary>Where a step of the Fachkern comes from: a Buchung (the day it counts) or a Wirtschaftsgut (its Inbetriebnahme).</summary>
internal sealed record VeranlagungHerkunft(VeranlagungQuelle Art, DateOnly Datum, bool MitBeleg);

/// <summary>The carry-forward of furniture into a year and where it comes from.</summary>
internal sealed record MobiliarVortrag(decimal Betrag, MobiliarVortragQuelle Quelle, int? AusJahr, bool AusEinreichung);

/// <summary>
/// Everything of the open Mandant the Arbeitnehmerveranlagung of the years up to one year is calculated from, read once per
/// request, and the calculation of the Fachkern per year (each year once). Turns the stored data into the plain input of the
/// Fachkern (<see cref="VeranlagungGrundlagen"/>) and calculates no amount itself.
/// </summary>
/// <remarks>
/// <para>
/// A Buchung counts in the year the Einnahmen-Ausgaben-Rechnung would count it (<see cref="Periodenzuordnung.EinnahmenAusgabenJahr"/>:
/// the year of payment, or the neighbouring year it was assigned to), when it is confirmed (no Vorschlag) and paid. A Storno is
/// a Buchung of its own with the negated amounts and counts in its own year of payment, as in the Einnahmen-Ausgaben-Rechnung.
/// Each Position whose Kategorie has a line becomes one <see cref="VeranlagungPosition"/>: its gross amount, positive for an
/// Ausgabe, negative for an Einnahme (a refund); in the line of the Nebeneinkünfte the other way round and without
/// Privatanteil. A Position counted in a neighbouring year is dated on the first or last day of that year, because the Fachkern
/// takes only days of the year.
/// </para>
/// <para>
/// A Wirtschaftsgut with a line of work equipment is one <see cref="VeranlagungArbeitsmittel"/>. Its purchase Buchung
/// (<see cref="Wirtschaftsgut.BuchungId"/>) and a Storno of it count no more as Positionen – as in the Einnahmen-Ausgaben-Rechnung,
/// the link decides – and not among the Buchungen without line either.
/// </para>
/// <para>
/// A confirmed Buchung without day of payment counts nowhere yet (§ 19 EStG); those dated in a year with a Position in a line
/// are named per year (<see cref="NichtBezahltIn"/>) so that an expense does not go missing unnoticed.
/// </para>
/// </remarks>
internal sealed class VeranlagungDaten
{
    private readonly List<Lohnzettel> _lohnzettel;
    private readonly Dictionary<int, List<VeranlagungPosition>> _positionen;
    private readonly Dictionary<int, (HashSet<Guid> Buchungen, decimal Summe)> _ohneZeile;
    private readonly Dictionary<int, (HashSet<Guid> Buchungen, decimal Summe)> _nichtBezahlt;
    private readonly List<Wirtschaftsgut> _arbeitsmittel;
    private readonly HashSet<Guid> _mitBeleg;
    private readonly Dictionary<int, VeranlagungJahr> _einstellungen;
    private readonly List<VeranlagungEinreichung> _einreichungen;
    private readonly Dictionary<Guid, VeranlagungHerkunft> _herkunft;
    private readonly Dictionary<int, VeranlagungBerechnung> _berechnungen = [];

    private VeranlagungDaten(
        List<Lohnzettel> lohnzettel,
        Dictionary<int, List<VeranlagungPosition>> positionen,
        Dictionary<int, (HashSet<Guid> Buchungen, decimal Summe)> ohneZeile,
        Dictionary<int, (HashSet<Guid> Buchungen, decimal Summe)> nichtBezahlt,
        List<Wirtschaftsgut> arbeitsmittel,
        HashSet<Guid> mitBeleg,
        Dictionary<int, VeranlagungJahr> einstellungen,
        List<VeranlagungEinreichung> einreichungen,
        Dictionary<Guid, VeranlagungHerkunft> herkunft)
    {
        _lohnzettel = lohnzettel;
        _positionen = positionen;
        _ohneZeile = ohneZeile;
        _nichtBezahlt = nichtBezahlt;
        _arbeitsmittel = arbeitsmittel;
        _mitBeleg = mitBeleg;
        _einstellungen = einstellungen;
        _einreichungen = einreichungen;
        _herkunft = herkunft;
    }

    /// <summary>The years the application has rules of the Veranlagung for.</summary>
    public static IReadOnlyList<int> JahreMitRegeln => [.. Regelwerke.Jahre.Where(HatRegeln).Order()];

    public static bool HatRegeln(int jahr) => Regelwerke.Exists(jahr) && Regelwerke.ForJahr(jahr).Veranlagung is not null;

    /// <summary>Reads what the years up to <paramref name="bisJahr"/> need; the context limits everything to the open Mandant.</summary>
    public static async Task<VeranlagungDaten> LoadAsync(AppDbContext context, int bisJahr, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var erstes = Math.Min(bisJahr, JahreMitRegeln.DefaultIfEmpty(bisJahr).First());

        // A payment within the turn of the year can count in the neighbouring year: a month on either side is enough.
        var von = new DateOnly(erstes - 1, 12, 1);
        var bis = new DateOnly(bisJahr + 1, 1, 31);
        var buchungen = await context.Set<Buchung>().AsNoTracking()
            .Where(buchung => buchung.Status != BuchungStatus.Vorschlag && buchung.Zahlungsdatum >= von && buchung.Zahlungsdatum <= bis)
            .ToListAsync(cancellationToken);
        var kategorien = await context.Set<Kategorie>().AsNoTracking().ToDictionaryAsync(kategorie => kategorie.Id, cancellationToken);
        var arbeitsmittel = await context.Set<Wirtschaftsgut>().AsNoTracking()
            .Where(gut => gut.VeranlagungZeile != null)
            .OrderBy(gut => gut.Inbetriebnahme)
            .ThenBy(gut => gut.Id)
            .ToListAsync(cancellationToken);
        var mitBeleg = (await context.Set<Beleg>().AsNoTracking()
            .Where(beleg => beleg.BuchungId != null && beleg.VerworfenAm == null)
            .Select(beleg => beleg.BuchungId!.Value)
            .Distinct()
            .ToListAsync(cancellationToken)).ToHashSet();
        var lohnzettel = await context.Set<Lohnzettel>().AsNoTracking()
            .Where(entry => entry.Jahr <= bisJahr)
            .OrderBy(entry => entry.Von)
            .ThenBy(entry => entry.CreatedAt)
            .ToListAsync(cancellationToken);
        var einstellungen = await context.Set<VeranlagungJahr>().AsNoTracking().ToDictionaryAsync(entry => entry.Jahr, cancellationToken);
        var einreichungen = await context.Set<VeranlagungEinreichung>().AsNoTracking()
            .OrderByDescending(entry => entry.RecordedAt)
            .ToListAsync(cancellationToken);

        var anschaffungen = arbeitsmittel.Select(gut => gut.BuchungId).OfType<Guid>().ToHashSet();
        var positionen = new Dictionary<int, List<VeranlagungPosition>>();
        var ohneZeile = new Dictionary<int, (HashSet<Guid> Buchungen, decimal Summe)>();
        var herkunft = arbeitsmittel.ToDictionary(
            gut => gut.Id,
            gut => new VeranlagungHerkunft(VeranlagungQuelle.Wirtschaftsgut, gut.Inbetriebnahme, gut.BuchungId is { } id && mitBeleg.Contains(id)));

        bool IstAnschaffung(Buchung buchung) => anschaffungen.Contains(buchung.Id) || (buchung.StornoVonId is { } original && anschaffungen.Contains(original));

        // Unpaid Buchungen dated in a year: they count nowhere yet (§ 19 EStG) and are only named. A Buchung cancelled before
        // anything was paid is not open, as in the Einnahmen-Ausgaben-Rechnung: nobody is going to pay it.
        var unbezahlt = await context.Set<Buchung>().AsNoTracking()
            .Where(buchung => buchung.Status != BuchungStatus.Vorschlag && buchung.Zahlungsdatum == null
                && buchung.Belegdatum >= new DateOnly(erstes, 1, 1) && buchung.Belegdatum <= new DateOnly(bisJahr, 12, 31))
            .ToListAsync(cancellationToken);
        var unbezahltIds = unbezahlt.Select(buchung => buchung.Id).ToHashSet();
        var storniertVorZahlung = unbezahlt
            .Where(buchung => buchung.StornoVonId is { } original && unbezahltIds.Contains(original))
            .SelectMany(buchung => new[] { buchung.Id, buchung.StornoVonId!.Value })
            .ToHashSet();
        var nichtBezahlt = new Dictionary<int, (HashSet<Guid> Buchungen, decimal Summe)>();
        foreach (var buchung in unbezahlt.Where(buchung => !storniertVorZahlung.Contains(buchung.Id) && !IstAnschaffung(buchung)))
        {
            foreach (var position in buchung.Positionen)
            {
                if (kategorien.TryGetValue(position.KategorieId, out var kategorie) && kategorie.VeranlagungZeile is { } zeile)
                {
                    var jahr = buchung.Belegdatum.Year;
                    var bisher = nichtBezahlt.TryGetValue(jahr, out var eintrag) ? eintrag : ([], 0m);
                    bisher.Buchungen.Add(buchung.Id);
                    nichtBezahlt[jahr] = (bisher.Buchungen, bisher.Summe + Vorzeichen(buchung, zeile, position.Brutto));
                }
            }
        }

        foreach (var buchung in buchungen.OrderBy(buchung => buchung.Zahlungsdatum).ThenBy(buchung => buchung.Belegdatum).ThenBy(buchung => buchung.CreatedAt))
        {
            var zaehltIn = Periodenzuordnung.EinnahmenAusgabenJahr(buchung.Zahlungsdatum, buchung.StornoVonId is null ? buchung.EaJahr : null, buchung.Leistungsdatum);
            if (zaehltIn is not { } jahr || IstAnschaffung(buchung))
            {
                continue;
            }

            var datum = Tag(buchung.Zahlungsdatum!.Value, jahr);
            var belegt = mitBeleg.Contains(buchung.Id);
            foreach (var position in buchung.Positionen.OrderBy(position => position.Nr))
            {
                if (!kategorien.TryGetValue(position.KategorieId, out var kategorie) || kategorie.VeranlagungZeile is not { } zeile)
                {
                    var bisher = ohneZeile.TryGetValue(jahr, out var eintrag) ? eintrag : ([], 0m);
                    bisher.Buchungen.Add(buchung.Id);
                    ohneZeile[jahr] = (bisher.Buchungen, bisher.Summe + position.Brutto);
                    continue;
                }

                var betrag = Vorzeichen(buchung, zeile, position.Brutto);
                var privatanteil = zeile == VeranlagungZeile.Nebeneinkuenfte || buchung.Art == BuchungArt.Einnahme ? null : position.PrivatanteilProzent;
                var bezeichnung = Checker.Clean(position.Bezeichnung) ?? buchung.DisplayLabel;
                Liste(positionen, jahr).Add(new VeranlagungPosition(zeile, datum, betrag, new VeranlagungReferenz(buchung.Id, bezeichnung), privatanteil, belegt));
                herkunft[buchung.Id] = new VeranlagungHerkunft(VeranlagungQuelle.Buchung, datum, belegt);
            }
        }

        return new VeranlagungDaten(lohnzettel, positionen, ohneZeile, nichtBezahlt, arbeitsmittel, mitBeleg, einstellungen, einreichungen, herkunft);
    }

    /// <summary>
    /// The gross amount of a Position as it counts in its line: positive for an Ausgabe, negative for an Einnahme (a refund); in
    /// the line of the Nebeneinkünfte the other way round.
    /// </summary>
    private static decimal Vorzeichen(Buchung buchung, VeranlagungZeile zeile, decimal brutto) =>
        (zeile == VeranlagungZeile.Nebeneinkuenfte) == (buchung.Art == BuchungArt.Einnahme) ? brutto : -brutto;

    /// <summary>Where a step of the Fachkern comes from, by the ID of its reference; null for an unknown ID.</summary>
    public VeranlagungHerkunft? Herkunft(Guid id) => _herkunft.GetValueOrDefault(id);

    public VeranlagungJahr? Einstellungen(int jahr) => _einstellungen.GetValueOrDefault(jahr);

    public IReadOnlyList<Lohnzettel> LohnzettelIn(int jahr) => [.. _lohnzettel.Where(entry => entry.Jahr == jahr)];

    public IReadOnlyList<VeranlagungPosition> PositionenIn(int jahr) => _positionen.TryGetValue(jahr, out var liste) ? liste : [];

    /// <summary>Buchungen of the year with a Position whose Kategorie has no line, and the gross amounts of those Positionen.</summary>
    public VeranlagungOhneZeile OhneZeileIn(int jahr) =>
        _ohneZeile.TryGetValue(jahr, out var eintrag) ? new VeranlagungOhneZeile(eintrag.Buchungen.Count, eintrag.Summe) : new VeranlagungOhneZeile(0, 0m);

    /// <summary>
    /// Confirmed Buchungen dated in the year and not paid, with a Position whose Kategorie has a line, and the gross amounts of
    /// those Positionen (signed as they would count). A purchase of work equipment is not among them.
    /// </summary>
    public VeranlagungNichtBezahlt NichtBezahltIn(int jahr) =>
        _nichtBezahlt.TryGetValue(jahr, out var eintrag) ? new VeranlagungNichtBezahlt(eintrag.Buchungen.Count, eintrag.Summe) : new VeranlagungNichtBezahlt(0, 0m);

    /// <summary>Every Einreichung of the year, the newest first.</summary>
    public IReadOnlyList<VeranlagungEinreichung> EinreichungenIn(int jahr) => [.. _einreichungen.Where(entry => entry.Jahr == jahr)];

    public VeranlagungEinreichung? Gueltige(int jahr) => VeranlagungEinreichung.Gueltige(EinreichungenIn(jahr));

    /// <summary>
    /// The work equipment the Veranlagung of the year sees: everything with a line, except what was taken over into these books
    /// only at the end of the year or later (its plan starts after the year). What was put into use after the year, or left
    /// before it, the Fachkern skips itself.
    /// </summary>
    public IReadOnlyList<VeranlagungArbeitsmittel> ArbeitsmittelFuer(int jahr) =>
    [
        .. _arbeitsmittel
            .Where(gut => gut.UebernahmeStichtag is not { } stichtag || stichtag.Year < jahr)
            .Select(gut => new VeranlagungArbeitsmittel(
                gut.VeranlagungZeile!.Value,
                new VeranlagungReferenz(gut.Id, gut.Bezeichnung),
                gut.Inbetriebnahme,
                gut.Anschaffungskosten,
                gut.NutzungsdauerJahre,
                gut.PrivatanteilProzent,
                gut is { UebernahmeStichtag: { } tag, UebernahmeBuchwert: { } buchwert } ? new Anfangsbestand(tag.Year, buchwert) : null,
                gut.AbgangDatum,
                gut.BuchungId is { } id && _mitBeleg.Contains(id))),
    ];

    /// <summary>Whether anything of the year is recorded: a Lohnzettel, a Position, settings, or work equipment in use.</summary>
    public bool HatDaten(int jahr) =>
        _lohnzettel.Any(entry => entry.Jahr == jahr)
        || PositionenIn(jahr).Count > 0
        || _einstellungen.ContainsKey(jahr)
        || _arbeitsmittel.Any(gut => gut.Inbetriebnahme.Year <= jahr && (gut.AbgangDatum is not { } abgang || abgang.Year >= jahr));

    /// <summary>
    /// The carry-forward of furniture into the year: the start value entered for the year; else the carry-forward into the
    /// next year of the year before – from its valid Einreichung, otherwise as calculated now (and so on back, as long as
    /// there are rules and data); else none.
    /// </summary>
    public MobiliarVortrag Vortrag(int jahr)
    {
        if (Einstellungen(jahr)?.MobiliarVortragStart is { } start)
        {
            return new MobiliarVortrag(start, MobiliarVortragQuelle.Eingegeben, null, false);
        }

        var vorjahr = jahr - 1;
        if (!HatRegeln(vorjahr) || !HatDaten(vorjahr))
        {
            return new MobiliarVortrag(0m, MobiliarVortragQuelle.Keiner, null, false);
        }

        return Gueltige(vorjahr) is { } eingereicht
            ? new MobiliarVortrag(eingereicht.MobiliarVortragInsFolgejahr, MobiliarVortragQuelle.AusVorjahr, vorjahr, true)
            : new MobiliarVortrag(Berechnen(vorjahr).Mobiliar.VortragInsFolgejahr, MobiliarVortragQuelle.AusVorjahr, vorjahr, false);
    }

    /// <summary>What the Fachkern is given for the year.</summary>
    public VeranlagungGrundlagen Grundlagen(int jahr) =>
        new(
            jahr,
            [.. LohnzettelIn(jahr).Select(Fuer)],
            PositionenIn(jahr),
            ArbeitsmittelFuer(jahr),
            Vortrag(jahr).Betrag,
            Einstellungen(jahr)?.TelearbeitVereinbart ?? false);

    /// <summary>The Veranlagung of the year by the Fachkern, calculated once; the year must have rules.</summary>
    public VeranlagungBerechnung Berechnen(int jahr)
    {
        if (!_berechnungen.TryGetValue(jahr, out var berechnung))
        {
            berechnung = VeranlagungRechner.Berechnen(Regelwerke.ForJahr(jahr), Grundlagen(jahr));
            _berechnungen[jahr] = berechnung;
        }

        return berechnung;
    }

    /// <summary>
    /// What a Lohnzettel is for. „Sonstige“ is read as other payments of § 69 EStG (such as Insolvenz-Entgelt): an assumption,
    /// because the Lohnzettel names no more; such payments make the Veranlagung compulsory.
    /// </summary>
    public static BezugsArt Art(LohnzettelArt art) => art switch
    {
        LohnzettelArt.Arbeitgeber => BezugsArt.Arbeitgeber,
        LohnzettelArt.Pension => BezugsArt.Pension,
        LohnzettelArt.Krankenkasse => BezugsArt.Krankengeld,
        LohnzettelArt.Arbeitsmarktservice => BezugsArt.Arbeitslosengeld,
        LohnzettelArt.Sonstige => BezugsArt.SonstigeBezuegeNach69,
        _ => throw new ArgumentOutOfRangeException(nameof(art), art, "Unknown kind of Lohnzettel."),
    };

    private static VeranlagungLohnzettel Fuer(Lohnzettel lohnzettel) =>
        new(
            lohnzettel.BezugsauszahlendeStelle,
            Art(lohnzettel.Art),
            lohnzettel.Von,
            lohnzettel.Bis,
            lohnzettel.SteuerpflichtigeBezuege,
            lohnzettel.AnrechenbareLohnsteuer,
            lohnzettel.HomeofficeTage,
            lohnzettel.HomeofficePauschaleArbeitgeber,
            lohnzettel.Pendlerpauschale,
            lohnzettel.Pendlereuro);

    /// <summary>The day of payment, or the first or last day of the year it was assigned to.</summary>
    private static DateOnly Tag(DateOnly zahlung, int jahr) =>
        zahlung.Year == jahr ? zahlung : zahlung.Year < jahr ? new DateOnly(jahr, 1, 1) : new DateOnly(jahr, 12, 31);

    private static List<VeranlagungPosition> Liste(Dictionary<int, List<VeranlagungPosition>> positionen, int jahr)
    {
        if (!positionen.TryGetValue(jahr, out var liste))
        {
            liste = [];
            positionen[jahr] = liste;
        }

        return liste;
    }
}
