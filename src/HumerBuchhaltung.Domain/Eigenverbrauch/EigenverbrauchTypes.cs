using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Eigenverbrauch;

/// <summary>
/// The three quantities of electricity at the house meter of a Standort in a year. From them:
/// consumption of the site = Zukauf + Erzeugung − Verkauf; self-consumed PV electricity = Erzeugung − Verkauf.
/// </summary>
public enum EigenverbrauchMenge
{
    /// <summary>Bought from the supplier (Netzbezug).</summary>
    Zukauf,

    /// <summary>Produced by the PV plants of the site.</summary>
    Erzeugung,

    /// <summary>Fed into the grid and sold.</summary>
    Verkauf,
}

/// <summary>Where a figure for a quantity comes from. Stored as text, so that a new kind is a new member, not a change of the schema.</summary>
public enum EigenverbrauchQuellenArt
{
    /// <summary>Meter reading at the start and at the end of the period; the quantity is the difference.</summary>
    Zaehlerstand,

    /// <summary>Sum of the supplier's invoices.</summary>
    Lieferantenrechnungen,

    /// <summary>The data of the grid operator (smart meter portal, annual statement).</summary>
    Netzbetreiber,

    /// <summary>The portal of the inverter.</summary>
    Wechselrichterportal,

    Sonstige,
}

/// <summary>
/// How the self-consumed electricity is valued: a choice per year and site, with the family's way as the start of a year
/// without predecessor. Stored as text, so that a later method (by tariff zone, by quarter-hour) is a new member; its
/// parameters go where those of <see cref="EigenerWert"/> are kept (<see cref="EigenverbrauchJahr.EigenerWert"/>, a text column).
/// </summary>
public enum Bewertungsmethode
{
    /// <summary>
    /// „Zukaufspreis aus den Lieferantenrechnungen“: the average energy price from the supplier's invoices of the year, sum of
    /// the energy cost net ÷ sum of kWh bought, across a change of supplier or tariff during the year.
    /// </summary>
    Durchschnittspreis,

    /// <summary>
    /// „Eigener Wert je kWh“: a value per kWh a person states with its source – the family takes the average feed-in price of
    /// the year as their portal shows it. Invoices are not needed; entered ones are shown for comparison.
    /// </summary>
    EigenerWert,
}

/// <summary>
/// The own value per kWh of <see cref="Bewertungsmethode.EigenerWert"/>: in Cent (up to three decimals), where it comes from
/// („Durchschnittlicher Einspeisepreis laut Portal“), and whether it was carried over from last year and still waits for a
/// person to confirm it for this year (<see cref="ZuPruefen"/>).
/// </summary>
public sealed record EigenverbrauchEigenerWert(decimal Cent, string Quelle, bool ZuPruefen = false)
{
    /// <summary>How the change log shows it: „2.9 Cent je kWh (Durchschnittlicher Einspeisepreis laut Portal)“.</summary>
    public override string ToString() =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Cent} Cent je kWh ({Quelle}){(ZuPruefen ? ", für das Jahr zu prüfen" : string.Empty)}");
}

/// <summary>
/// Which parts of the supplier's price count for the average price. The amounts entered per
/// invoice line (<see cref="EigenverbrauchRechnungszeile.EnergiekostenNetto"/>) are the net cost
/// of exactly these parts. Stored as text, for example "Energiepreis, Grundpreis".
/// </summary>
[Flags]
public enum Preisbestandteile
{
    /// <summary>The price per kWh of the energy itself.</summary>
    Energiepreis = 1,

    /// <summary>The supplier's fixed fee (Grundpreis, Grundgebühr).</summary>
    Grundpreis = 2,

    /// <summary>Grid fees of the grid operator.</summary>
    Netzentgelte = 4,

    /// <summary>Levies and taxes on electricity (Elektrizitätsabgabe, Ökostrom).</summary>
    AbgabenUndSteuern = 8,
}

/// <summary>How the Eigenverbrauch is treated for Umsatzsteuer: a stated choice with its reason, because it is an open tax question.</summary>
public enum EigenverbrauchUmsatzsteuer
{
    /// <summary>No Umsatzsteuer on the Eigenverbrauch; how the family has stated it so far.</summary>
    KeineUmsatzsteuer,

    /// <summary>Umsatzsteuer at the rate of <see cref="EigenverbrauchJahr.Steuerschluessel"/>.</summary>
    Umsatzsteuerpflichtig,
}

/// <summary>
/// The settings of a year and site, as entered: the valuation (for an own value its Cent and source), the price parts of
/// the supplier's invoices that count and why, the Umsatzsteuer treatment and why, and a note.
/// </summary>
/// <param name="EigenerWertZuPruefen">
/// Set for a year that carried an own value over from last year and has not been confirmed for itself; a person's change of
/// the settings confirms it.
/// </param>
public sealed record EigenverbrauchJahrData(
    Bewertungsmethode? Methode,
    decimal? EigenerWertCent,
    string? EigenerWertQuelle,
    Preisbestandteile? Preisbestandteile,
    string? PreisbestandteileBegruendung,
    EigenverbrauchUmsatzsteuer? Umsatzsteuer,
    string? Steuerschluessel,
    string? UmsatzsteuerBegruendung,
    string? Note,
    bool EigenerWertZuPruefen = false)
{
    /// <summary>
    /// The start value of a new year when there is no last year to carry over: the family's way, an own value per kWh (still
    /// to be entered), for the supplier's invoices the energy price only, no Umsatzsteuer as stated so far, with the reasons in words.
    /// </summary>
    public static EigenverbrauchJahrData Standard { get; } = new(
        Bewertungsmethode.EigenerWert,
        null,
        null,
        Eigenverbrauch.Preisbestandteile.Energiepreis,
        EigenverbrauchJahr.StandardBegruendungPreisbestandteile,
        EigenverbrauchUmsatzsteuer.KeineUmsatzsteuer,
        null,
        EigenverbrauchJahr.StandardBegruendungUmsatzsteuer,
        null);

    /// <summary>The own value of these settings, or null while none is entered or the valuation is another.</summary>
    public EigenverbrauchEigenerWert? EigenerWert =>
        Methode == Bewertungsmethode.EigenerWert && EigenerWertCent is { } cent && Checker.Clean(EigenerWertQuelle) is { } quelle
            ? new EigenverbrauchEigenerWert(cent, quelle, EigenerWertZuPruefen)
            : null;

    /// <summary>
    /// What the following year starts with: the same choices; an own value is proposed again but marked „bitte für dieses
    /// Jahr prüfen“ until a person confirms or changes it.
    /// </summary>
    public EigenverbrauchJahrData FuerFolgejahr() => this with { EigenerWertZuPruefen = EigenerWert is not null };
}

/// <summary>
/// One figure for one quantity. <see cref="ZaehlerstandBeginn"/> and <see cref="ZaehlerstandEnde"/>
/// belong to a meter reading only; then <see cref="Kwh"/> is their difference.
/// </summary>
public sealed record EigenverbrauchQuelleData(
    EigenverbrauchMenge? Menge,
    EigenverbrauchQuellenArt? Art,
    decimal? Kwh,
    decimal? ZaehlerstandBeginn,
    decimal? ZaehlerstandEnde,
    DateOnly? Von,
    DateOnly? Bis,
    string? Note);

/// <summary>One invoice of the supplier, entered by hand for the average price.</summary>
public sealed record EigenverbrauchRechnungszeileData(
    DateOnly? Von,
    DateOnly? Bis,
    Guid? LieferantId,
    decimal? Kwh,
    decimal? EnergiekostenNetto,
    Guid? BuchungId,
    Guid? BelegId,
    string? Note);

/// <summary>
/// The result of the valuation as the domain rule calculated it: self-consumed kWh, average price
/// per kWh, the amount net (kWh × price, rounded to cents once), the Umsatzsteuer on it and the gross amount.
/// </summary>
public sealed record EigenverbrauchErgebnis(decimal Kwh, decimal Durchschnittspreis, decimal BetragNetto, decimal Umsatzsteuer, decimal BetragBrutto);

/// <summary>One source as it was when the year was taken over.</summary>
public sealed record EigenverbrauchQuelleSnapshot(
    Guid Id,
    EigenverbrauchMenge Menge,
    EigenverbrauchQuellenArt Art,
    decimal Kwh,
    decimal? ZaehlerstandBeginn,
    decimal? ZaehlerstandEnde,
    DateOnly? Von,
    DateOnly? Bis,
    bool Gewaehlt,
    string? Note);

/// <summary>One invoice line as it was when the year was taken over.</summary>
public sealed record EigenverbrauchRechnungszeileSnapshot(
    Guid Id,
    DateOnly Von,
    DateOnly Bis,
    Guid LieferantId,
    string? LieferantName,
    decimal Kwh,
    decimal EnergiekostenNetto,
    Guid? BuchungId,
    Guid? BelegId,
    string? Note);

/// <summary>
/// The whole calculation of a year as it was taken over into the books: settings, every source
/// (the chosen ones marked), every invoice line and the result. Stays readable exactly so, whatever
/// changes later in master data or rules. <see cref="Berechnung"/> is the whole calculation with its findings
/// as the screen showed it and the annex printed it; null in a snapshot taken without it.
/// </summary>
public sealed record EigenverbrauchSnapshot(
    int Jahr,
    Guid StandortId,
    string? StandortName,
    Bewertungsmethode Methode,
    EigenverbrauchEigenerWert? EigenerWert,
    Preisbestandteile Preisbestandteile,
    string PreisbestandteileBegruendung,
    EigenverbrauchUmsatzsteuer Umsatzsteuer,
    string? Steuerschluessel,
    string UmsatzsteuerBegruendung,
    IReadOnlyList<EigenverbrauchQuelleSnapshot> Quellen,
    IReadOnlyList<EigenverbrauchRechnungszeileSnapshot> Rechnungszeilen,
    EigenverbrauchErgebnis Ergebnis,
    EigenverbrauchBerechnung? Berechnung = null);

/// <summary>Why the Eigenverbrauch of a year refuses a change. The service turns it into an answer (usually 409).</summary>
public enum EigenverbrauchViolation
{
    /// <summary>The year is taken over into the books; nothing changes until the transfer is taken back.</summary>
    Uebernommen,

    /// <summary>The year is not taken over; there is nothing to take back or to attach.</summary>
    NichtUebernommen,

    /// <summary>A quantity has no chosen source, so there is nothing to calculate with.</summary>
    QuelleFehlt,

    /// <summary>The source or invoice line does not belong to this year.</summary>
    Unbekannt,

    /// <summary>The PDF annex is stored already; it is not replaced.</summary>
    AnhangVorhanden,
}

/// <summary>A change the Eigenverbrauch of a year refuses because a rule forbids it.</summary>
public sealed class EigenverbrauchException(EigenverbrauchViolation violation, string message) : InvalidOperationException(message)
{
    public EigenverbrauchViolation Violation { get; } = violation;
}

/// <summary>Shared checks of the figures of the Eigenverbrauch.</summary>
internal static class EigenverbrauchChecks
{
    /// <summary>Far more than a house uses in a year; a typo of a thousand times is caught.</summary>
    public const decimal MaxKwh = 10_000_000m;

    public const int KwhDecimalPlaces = 3;

    /// <summary>A quantity in kWh: at least <paramref name="min"/>, below <see cref="MaxKwh"/>, at most three decimals.</summary>
    public static Checker Kwh(this Checker check, string field, decimal? value, bool required, decimal min = 0m)
    {
        if (value is not { } kwh)
        {
            return required ? check.Add(field, FieldErrorCode.Required) : check;
        }

        if (kwh < min || kwh >= MaxKwh)
        {
            return check.Add(field, FieldErrorCode.OutOfRange);
        }

        return kwh == decimal.Round(kwh, KwhDecimalPlaces) ? check : check.Add(field, FieldErrorCode.InvalidValue);
    }

    /// <summary>A period: both days in 2000 to 2100, from not after to, and touching <paramref name="jahr"/>.</summary>
    public static Checker Zeitraum(this Checker check, DateOnly? von, DateOnly? bis, int jahr, bool required)
    {
        check.Day("von", von, required).Day("bis", bis, required);
        if (von is { } start && bis is { } end)
        {
            if (start > end)
            {
                check.Add("bis", FieldErrorCode.Inconsistent);
            }
            else if (end.Year < jahr || start.Year > jahr)
            {
                check.Add("von", FieldErrorCode.OutOfRange);
            }
        }
        else if ((von ?? bis) is { } day && day.Year != jahr)
        {
            check.Add(von is null ? "bis" : "von", FieldErrorCode.OutOfRange);
        }

        return check;
    }
}
