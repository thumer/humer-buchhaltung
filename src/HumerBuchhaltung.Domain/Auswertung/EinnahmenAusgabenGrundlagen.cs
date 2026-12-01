using HumerBuchhaltung.Domain.Anlagen;
using HumerBuchhaltung.Domain.Anlagenverzeichnis;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Auswertung;

/// <summary>
/// One Position of a Buchung as the Einnahmen-Ausgaben-Rechnung reads it: the dates that decide the
/// year, the net amount as on the Beleg, the private share and what it belongs to.
/// </summary>
/// <param name="Storno">Set on a Storno: the Buchung it cancels. Its amounts are negative already.</param>
/// <param name="Netto">Net amount as on the Beleg, negative on a Storno. The Umsatzsteuer is no income and no expense (net method).</param>
/// <param name="EaJahr">The neighbouring year a person assigned the Buchung to (<see cref="Buchung.EaJahr"/>); null: the year of payment.</param>
/// <param name="Umsatzsteuer">The Umsatzsteuer as on the Beleg, negative on a Storno.</param>
/// <param name="VorsteuerAbziehbar">
/// False when the Mandant may not deduct Vorsteuer for this Ausgabe (a Kleinunternehmer, or no Unternehmer at all): its
/// Umsatzsteuer is then part of the expense (§ 6 Z 11 EStG; EStR 2000 Rz 737, 748–749), so it counts gross.
/// </param>
public sealed record EinnahmenAusgabenPosition(
    Guid BuchungId,
    int Nr,
    BuchungArt Art,
    BuchungStatus Status,
    Guid? StornoVonId,
    DateOnly Belegdatum,
    DateOnly? Leistungsdatum,
    DateOnly? Zahlungsdatum,
    Guid KategorieId,
    Guid? TechnischeAnlageId,
    decimal Netto,
    decimal? PrivatanteilProzent,
    int? EaJahr = null,
    decimal Umsatzsteuer = 0m,
    bool VorsteuerAbziehbar = true)
{
    public KategorieKind Seite => Art == BuchungArt.Einnahme ? KategorieKind.Einnahme : KategorieKind.Ausgabe;

    /// <summary>An Ausgabe whose Umsatzsteuer is part of the expense: it counts gross.</summary>
    public bool ZaehltBrutto => Art == BuchungArt.Ausgabe && !VorsteuerAbziehbar && Umsatzsteuer != 0m;

    /// <summary>
    /// The positions of a Buchung, with whether the Mandant may deduct their Vorsteuer: not when the Steuerprofil valid on the
    /// day of payment (before payment: the Leistungsdatum, else the Belegdatum) is that of a Kleinunternehmer or of no
    /// Unternehmer. That is the day the Einnahmen-Ausgaben-Rechnung counts it, and under Istbesteuerung the day the UVA would
    /// count its Vorsteuer. Without any Steuerprofil on that day the Vorsteuer counts as deductible, as before.
    /// </summary>
    public static IEnumerable<EinnahmenAusgabenPosition> From(Buchung buchung, IReadOnlyList<Steuerprofil> profile)
    {
        ArgumentNullException.ThrowIfNull(buchung);
        ArgumentNullException.ThrowIfNull(profile);
        var tag = buchung.Zahlungsdatum ?? buchung.Leistungsdatum ?? buchung.Belegdatum;
        var abziehbar = Steuerprofil.ValidOn(profile, tag)?.Umsatzsteuer is not (UmsatzsteuerStatus.Kleinunternehmer or UmsatzsteuerStatus.KeinUnternehmer);
        return From(buchung).Select(position => position with { VorsteuerAbziehbar = abziehbar });
    }

    public static IEnumerable<EinnahmenAusgabenPosition> From(Buchung buchung)
    {
        ArgumentNullException.ThrowIfNull(buchung);
        return buchung.Positionen.Select(position => new EinnahmenAusgabenPosition(
            buchung.Id,
            position.Nr,
            buchung.Art,
            buchung.Status,
            buchung.StornoVonId,
            buchung.Belegdatum,
            buchung.Leistungsdatum,
            buchung.Zahlungsdatum,
            position.KategorieId,
            buchung.TechnischeAnlageId,
            position.Netto,
            position.PrivatanteilProzent,
            buchung.EaJahr,
            position.Umsatzsteuer));
    }
}

/// <summary>What the calculation needs to know of a Kategorie: its line per year and how its payments count.</summary>
public sealed record EinnahmenAusgabenKategorie(
    Guid Id,
    KategorieKind Kind,
    IReadOnlyList<AuswertungszeileZuordnung> Auswertungszeilen,
    bool RegelmaessigWiederkehrend,
    bool NichtAnsetzbar)
{
    public string? ZeileFor(int jahr) => Auswertungszeilen.FirstOrDefault(entry => entry.Jahr == jahr)?.Zeile;

    public static EinnahmenAusgabenKategorie From(Kategorie kategorie)
    {
        ArgumentNullException.ThrowIfNull(kategorie);
        return new(kategorie.Id, kategorie.Kind, kategorie.Auswertungszeilen, kategorie.RegelmaessigWiederkehrend, kategorie.NichtAnsetzbar);
    }
}

/// <summary>
/// The line of one Wirtschaftsgut in the asset register of the year, as the register calculated it:
/// its depreciation and, in the year it leaves, the remaining book value that leaves with it.
/// </summary>
/// <param name="ScheidetAus">It leaves the business in this year (Abgang).</param>
/// <param name="AbgangErloes">The proceeds of the Abgang, or the value on withdrawal.</param>
/// <param name="AbgangBuchungId">The Buchung of the proceeds, when there is one.</param>
public sealed record AbschreibungImJahr(
    Guid WirtschaftsgutId,
    Guid? TechnischeAnlageId,
    decimal Abschreibung,
    bool ScheidetAus,
    decimal Restbuchwert,
    decimal? AbgangErloes,
    Guid? AbgangBuchungId)
{
    public static AbschreibungImJahr From(Wirtschaftsgut gut, AnlagenverzeichnisZeile zeile)
    {
        ArgumentNullException.ThrowIfNull(gut);
        ArgumentNullException.ThrowIfNull(zeile);
        var scheidetAus = zeile.Verlauf == AnlageVerlauf.ScheidetAus;
        return new(gut.Id, gut.TechnischeAnlageId, zeile.Abschreibung, scheidetAus, zeile.Abgang, scheidetAus ? gut.AbgangErloes : null, scheidetAus ? gut.AbgangBuchungId : null);
    }
}

/// <summary>A Wirtschaftsgut whose purchase is booked in these books: the Buchung it names and what it cost.</summary>
public sealed record Anschaffung(Guid WirtschaftsgutId, Guid BuchungId, decimal Anschaffungskosten);

/// <summary>The share of one person in the result from a given day on; all shares of one day add up to 100 %.</summary>
public sealed record BeteiligungsAnteil(Guid PersonId, DateOnly GueltigAb, decimal Prozent)
{
    public static BeteiligungsAnteil From(Beteiligung beteiligung)
    {
        ArgumentNullException.ThrowIfNull(beteiligung);
        return new(beteiligung.PersonId, beteiligung.ValidFrom, beteiligung.SharePercent);
    }
}

/// <summary>
/// Everything the Einnahmen-Ausgaben-Rechnung of a year is made from. The positions may include
/// those of neighbouring years, unpaid ones and Vorschläge: the calculation decides what counts.
/// </summary>
/// <param name="Beteiligungen">In the order the persons are named; on a tie this order decides who gets an odd cent.</param>
public sealed record EinnahmenAusgabenGrundlagen(
    IReadOnlyList<EinnahmenAusgabenPosition> Positionen,
    IReadOnlyList<EinnahmenAusgabenKategorie> Kategorien,
    IReadOnlyList<AbschreibungImJahr> Abschreibungen,
    IReadOnlyList<Anschaffung> Anschaffungen,
    IReadOnlyList<BeteiligungsAnteil> Beteiligungen);
