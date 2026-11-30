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
/// How the self-consumed electricity is valued. Only method (a) exists today. Methods (b) by
/// tariff zone and (c) by quarter-hour are later options: each will be a new member, with its
/// parameters in <see cref="EigenverbrauchJahr.MethodeParameter"/>; the column is text and needs no change.
/// </summary>
public enum Bewertungsmethode
{
    /// <summary>
    /// (a) The average energy price from the supplier's invoices of the year: sum of the energy
    /// cost net ÷ sum of kWh bought, across a change of supplier or tariff during the year.
    /// </summary>
    Durchschnittspreis,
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
/// The settings of a year and site, as entered: the method with its parameters, the price parts
/// that count and why, the Umsatzsteuer treatment and why, and a note.
/// </summary>
public sealed record EigenverbrauchJahrData(
    Bewertungsmethode? Methode,
    string? MethodeParameter,
    Preisbestandteile? Preisbestandteile,
    string? PreisbestandteileBegruendung,
    EigenverbrauchUmsatzsteuer? Umsatzsteuer,
    string? Steuerschluessel,
    string? UmsatzsteuerBegruendung,
    string? Note)
{
    /// <summary>
    /// The start value of a new year when there is no last year to carry over: method (a), the
    /// energy price only, no Umsatzsteuer as stated so far, with the reasons in words.
    /// </summary>
    public static EigenverbrauchJahrData Standard { get; } = new(
        Bewertungsmethode.Durchschnittspreis,
        null,
        Eigenverbrauch.Preisbestandteile.Energiepreis,
        EigenverbrauchJahr.StandardBegruendungPreisbestandteile,
        EigenverbrauchUmsatzsteuer.KeineUmsatzsteuer,
        null,
        EigenverbrauchJahr.StandardBegruendungUmsatzsteuer,
        null);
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
    string? MethodeParameter,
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
