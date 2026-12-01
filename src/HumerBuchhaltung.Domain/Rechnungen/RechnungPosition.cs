using System.Globalization;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Rechnungen;

/// <summary>
/// One line of an invoice as entered. A line for a Vermittlungsfall (<see cref="VermittlungsfallId"/>) takes its price and
/// the order details (<see cref="Auftragsnummer"/>, <see cref="Auftragssumme"/>, <see cref="ProvisionssatzProzent"/>) from the
/// case; the service fills them in, an input never sets them.
/// </summary>
public sealed record RechnungPositionData(
    string? Bezeichnung,
    decimal? Menge,
    string? Einheit,
    decimal? Einzelpreis,
    string? Steuerschluessel,
    Guid? KategorieId,
    Guid? VermittlungsfallId,
    string? Auftragsnummer = null,
    decimal? Auftragssumme = null,
    decimal? ProvisionssatzProzent = null);

/// <summary>
/// One line of an invoice: what was rendered, quantity and price without tax, the Steuerschlüssel and Kategorie it is
/// booked with, and – once issued – its amounts as the Fachkern calculated them (<see cref="Rechnungsbetraege"/>). Lines
/// exist only inside their invoice and change only through it, and only while it is a draft.
/// </summary>
public sealed class RechnungPosition : IBuchhaltungsdaten
{
    public const int EinheitMaxLength = 20;

    private RechnungPosition()
    {
    }

    public Guid MandantId { get; private set; }

    public Guid RechnungId { get; private set; }

    /// <summary>Line number within the invoice, from 1, in the order entered.</summary>
    public int Nr { get; private set; }

    public string? Bezeichnung { get; private set; }

    public decimal Menge { get; private set; }

    public string? Einheit { get; private set; }

    /// <summary>Price per unit without Umsatzsteuer; for a Kleinunternehmer simply the price.</summary>
    public decimal Einzelpreis { get; private set; }

    /// <summary>„USt20“, „USt10“ or „KU“; decided at the latest when the invoice is issued.</summary>
    public string? Steuerschluessel { get; private set; }

    /// <summary>The Kategorie of the Einnahme in the books; decided at the latest when the invoice is issued.</summary>
    public Guid? KategorieId { get; private set; }

    public Guid? VermittlungsfallId { get; private set; }

    public string? Auftragsnummer { get; private set; }

    public decimal? Auftragssumme { get; private set; }

    public decimal? ProvisionssatzProzent { get; private set; }

    /// <summary>Quantity × price to the cent; kept with every change, so that a draft shows its net sum.</summary>
    public decimal Netto { get; private set; }

    /// <summary>Set when the invoice is issued, from the rule set of its year.</summary>
    public decimal? SteuersatzProzent { get; private set; }

    public decimal? Umsatzsteuer { get; private set; }

    public decimal? Brutto { get; private set; }

    public string DisplayLabel => string.Create(CultureInfo.InvariantCulture, $"Position {Nr}");

    internal static void Validate(RechnungPositionData data, string prefix, Checker check)
    {
        ArgumentNullException.ThrowIfNull(data);
        check.Optional($"{prefix}.bezeichnung", data.Bezeichnung, Limits.Text)
            .Optional($"{prefix}.einheit", data.Einheit, EinheitMaxLength)
            .Money($"{prefix}.einzelpreis", data.Einzelpreis, required: false)
            .Optional($"{prefix}.auftragsnummer", data.Auftragsnummer, Limits.Number)
            .Money($"{prefix}.auftragssumme", data.Auftragssumme, required: false);

        if (data.Menge is { } menge && (menge == 0m || Math.Abs(menge) > Rechnungsbetraege.MaxMenge || menge != decimal.Round(menge, 3)))
        {
            check.Add($"{prefix}.menge", FieldErrorCode.OutOfRange);
        }

        if (Checker.Clean(data.Steuerschluessel) is { } code && !SteuerschluesselCode.IsWellFormed(code))
        {
            check.Add($"{prefix}.steuerschluessel", FieldErrorCode.InvalidValue);
        }

        if (data is { Einzelpreis: { } preis } && Math.Abs(Rechnungsbetraege.NettoAus(data.Menge ?? 1m, preis)) >= Checker.MaxMoney)
        {
            check.Add($"{prefix}.einzelpreis", FieldErrorCode.OutOfRange);
        }
    }

    internal static RechnungPosition Create(Guid mandantId, Guid rechnungId, int nr, RechnungPositionData data)
    {
        var position = new RechnungPosition { MandantId = mandantId, RechnungId = rechnungId, Nr = nr };
        position.Apply(data);
        return position;
    }

    /// <summary>The same line with price and amounts negated, for a Stornorechnung.</summary>
    internal static RechnungPosition Negated(Guid rechnungId, RechnungPosition original) =>
        new()
        {
            MandantId = original.MandantId,
            RechnungId = rechnungId,
            Nr = original.Nr,
            Bezeichnung = original.Bezeichnung,
            Menge = original.Menge,
            Einheit = original.Einheit,
            Einzelpreis = -original.Einzelpreis,
            Steuerschluessel = original.Steuerschluessel,
            KategorieId = original.KategorieId,
            VermittlungsfallId = original.VermittlungsfallId,
            Auftragsnummer = original.Auftragsnummer,
            Auftragssumme = original.Auftragssumme,
            ProvisionssatzProzent = original.ProvisionssatzProzent,
            Netto = -original.Netto,
            SteuersatzProzent = original.SteuersatzProzent,
            Umsatzsteuer = -original.Umsatzsteuer,
            Brutto = -original.Brutto,
        };

    internal void Apply(RechnungPositionData data)
    {
        Bezeichnung = Checker.Clean(data.Bezeichnung);
        Menge = data.Menge ?? 1m;
        Einheit = Checker.Clean(data.Einheit);
        Einzelpreis = data.Einzelpreis ?? 0m;
        Steuerschluessel = Checker.Clean(data.Steuerschluessel);
        KategorieId = data.KategorieId;
        VermittlungsfallId = data.VermittlungsfallId;
        Auftragsnummer = Checker.Clean(data.Auftragsnummer);
        Auftragssumme = data.Auftragssumme;
        ProvisionssatzProzent = data.ProvisionssatzProzent;
        Netto = Rechnungsbetraege.NettoAus(Menge, Einzelpreis);
        SteuersatzProzent = null;
        Umsatzsteuer = null;
        Brutto = null;
    }

    /// <summary>Fixes the amounts the Fachkern calculated when the invoice is issued.</summary>
    internal void Festschreiben(RechnungsPositionBetrag betrag)
    {
        if (betrag.Netto != Netto)
        {
            throw new ArgumentException("The amounts belong to another line.", nameof(betrag));
        }

        SteuersatzProzent = betrag.SteuersatzProzent;
        Umsatzsteuer = betrag.Umsatzsteuer;
        Brutto = betrag.Brutto;
    }

    public RechnungPositionData ToData() =>
        new(Bezeichnung, Menge, Einheit, Einzelpreis, Steuerschluessel, KategorieId, VermittlungsfallId, Auftragsnummer, Auftragssumme, ProvisionssatzProzent);
}
