using System.Globalization;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Buchhaltung;

/// <summary>One line of a Buchung as entered. Amounts are euros with at most two decimals.</summary>
public sealed record BuchungPositionData(
    string? Bezeichnung,
    Guid? KategorieId,
    string? Steuerschluessel,
    decimal? Netto,
    decimal? Umsatzsteuer,
    decimal? Brutto,
    decimal? PrivatanteilProzent);

/// <summary>
/// One line of a Buchung: what it was for (Kategorie), how it is taxed (Steuerschlüssel) and the
/// amounts as on the Beleg. The Umsatzsteuer printed on the Beleg counts; Netto plus Umsatzsteuer
/// is Brutto to the cent. Positions exist only inside their Buchung and are changed through it;
/// their key is the Buchung and the line number.
/// </summary>
public sealed class BuchungPosition : IBuchhaltungsdaten
{
    private BuchungPosition()
    {
    }

    public Guid MandantId { get; private set; }

    public Guid BuchungId { get; private set; }

    /// <summary>Line number within the Buchung, from 1, in the order entered.</summary>
    public int Nr { get; private set; }

    public string? Bezeichnung { get; private set; }

    public Guid KategorieId { get; private set; }

    /// <summary>The stable code of the tax key, for example "USt20" (<see cref="SteuerschluesselCode"/>).</summary>
    public string Steuerschluessel { get; private set; } = string.Empty;

    public decimal Netto { get; private set; }

    /// <summary>As printed on the Beleg; the calculated amount is only a proposal and a check.</summary>
    public decimal Umsatzsteuer { get; private set; }

    public decimal Brutto { get; private set; }

    /// <summary>Share of private use in percent; reduces the Vorsteuer and the expense.</summary>
    public decimal? PrivatanteilProzent { get; private set; }

    public string DisplayLabel => string.Create(CultureInfo.InvariantCulture, $"Position {Nr}");

    public static void Validate(BuchungPositionData data, string prefix, Checker check)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(check);
        check.Optional($"{prefix}.bezeichnung", data.Bezeichnung, Limits.Text)
            .Given($"{prefix}.kategorieId", data.KategorieId)
            .Money($"{prefix}.netto", data.Netto, required: true)
            .Money($"{prefix}.umsatzsteuer", data.Umsatzsteuer, required: true)
            .Money($"{prefix}.brutto", data.Brutto, required: true)
            .Percent($"{prefix}.privatanteilProzent", data.PrivatanteilProzent);

        var code = Checker.Clean(data.Steuerschluessel);
        if (code is null)
        {
            check.Add($"{prefix}.steuerschluessel", FieldErrorCode.Required);
        }
        else if (!SteuerschluesselCode.IsWellFormed(code))
        {
            check.Add($"{prefix}.steuerschluessel", FieldErrorCode.InvalidValue);
        }

        if (data is { Netto: { } netto, Umsatzsteuer: { } ust, Brutto: { } brutto } && netto + ust != brutto)
        {
            check.Add($"{prefix}.brutto", FieldErrorCode.AmountsDoNotAddUp);
        }
    }

    internal static BuchungPosition Create(Guid mandantId, Guid buchungId, int nr, BuchungPositionData data)
    {
        var position = new BuchungPosition { MandantId = mandantId, BuchungId = buchungId, Nr = nr };
        position.Apply(data);
        return position;
    }

    /// <summary>The same line with all amounts negated, for a Storno.</summary>
    internal static BuchungPosition Negated(Guid buchungId, BuchungPosition original) =>
        new()
        {
            MandantId = original.MandantId,
            BuchungId = buchungId,
            Nr = original.Nr,
            Bezeichnung = original.Bezeichnung,
            KategorieId = original.KategorieId,
            Steuerschluessel = original.Steuerschluessel,
            Netto = -original.Netto,
            Umsatzsteuer = -original.Umsatzsteuer,
            Brutto = -original.Brutto,
            PrivatanteilProzent = original.PrivatanteilProzent,
        };

    internal void Apply(BuchungPositionData data)
    {
        Bezeichnung = Checker.Clean(data.Bezeichnung);
        KategorieId = data.KategorieId!.Value;
        Steuerschluessel = Checker.Clean(data.Steuerschluessel)!;
        Netto = data.Netto!.Value;
        Umsatzsteuer = data.Umsatzsteuer!.Value;
        Brutto = data.Brutto!.Value;
        PrivatanteilProzent = data.PrivatanteilProzent;
    }

    public BuchungPositionData ToData() => new(Bezeichnung, KategorieId, Steuerschluessel, Netto, Umsatzsteuer, Brutto, PrivatanteilProzent);
}
