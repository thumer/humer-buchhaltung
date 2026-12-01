using HumerBuchhaltung.Domain.Money;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>Which amount of a position goes into a Kennzahl.</summary>
public enum UvaQuelle
{
    /// <summary>The net amount of the position (the Bemessungsgrundlage).</summary>
    Net,

    /// <summary>The Umsatzsteuer of the position as printed on the Beleg.</summary>
    Umsatzsteuer,

    /// <summary>The Umsatzsteuer of the position without its Privatanteil (<see cref="Privatanteil.BusinessShare"/>).</summary>
    AbziehbareVorsteuer,

    /// <summary>
    /// The Erwerbsteuer of an innergemeinschaftlicher Erwerb: not on the Beleg, calculated by the Fachkern from the net amount
    /// at <see cref="Steuerschluessel.ErwerbsteuerProzent"/>, to the cent per position.
    /// </summary>
    Erwerbsteuer,

    /// <summary>The Erwerbsteuer without the Privatanteil of the position: what may be deducted as Vorsteuer (Kennzahl 065).</summary>
    AbziehbareErwerbsteuer,
}

/// <summary>
/// One place a position with a Steuerschluessel enters the UVA: its <paramref name="Quelle"/> amount
/// is added to Kennzahl <paramref name="Kennzahl"/>. Whether an Umsatzsteuer lands in the tax column
/// next to a Bemessungsgrundlage or is the amount itself follows from the role of the Kennzahl.
/// </summary>
public sealed record UvaZuordnung(string Kennzahl, UvaQuelle Quelle)
{
    public override string ToString() => $"{Kennzahl}:{Quelle}";
}

/// <summary>
/// The tax treatment a person picks for a position ("20 % USt", "Übergang der Steuerschuld").
/// The code is stable across years and stored with the position; rate, wording and the Kennzahlen
/// it feeds belong to the Jahresregelwerk of the year.
/// </summary>
public sealed record Steuerschluessel
{
    public Steuerschluessel(
        string code,
        KategorieKind kind,
        decimal ratePercent,
        string label,
        string explanation,
        IReadOnlyList<UvaZuordnung> uvaZuordnungen,
        string? nurFuerZeile = null,
        decimal erwerbsteuerProzent = 0m,
        UmsatzsteuerStatus? nurFuerUmsatzsteuer = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        ArgumentException.ThrowIfNullOrWhiteSpace(explanation);
        ArgumentNullException.ThrowIfNull(uvaZuordnungen);
        ArgumentOutOfRangeException.ThrowIfNegative(ratePercent);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(ratePercent, 100m);
        ArgumentOutOfRangeException.ThrowIfNegative(erwerbsteuerProzent);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(erwerbsteuerProzent, 100m);
        if (erwerbsteuerProzent > 0m && (ratePercent != 0m || kind != KategorieKind.Ausgabe))
        {
            throw new ArgumentException($"Steuerschluessel {code}: an innergemeinschaftlicher Erwerb is an Ausgabe whose Beleg shows no Umsatzsteuer.", nameof(erwerbsteuerProzent));
        }
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }

        Code = code;
        Kind = kind;
        RatePercent = ratePercent;
        Label = label;
        Explanation = explanation;
        UvaZuordnungen = [.. uvaZuordnungen];
        NurFuerZeile = string.IsNullOrWhiteSpace(nurFuerZeile) ? null : nurFuerZeile;
        ErwerbsteuerProzent = erwerbsteuerProzent;
        NurFuerUmsatzsteuer = nurFuerUmsatzsteuer;
    }

    /// <summary>
    /// The Umsatzsteuer status the Steuerprofil must have on the day of a Buchung with this key, or null for any. „KU“ is for a
    /// Kleinunternehmer only: under Regelbesteuerung it would silently take an ordinary sale out of the UVA. The general
    /// pickers and the choice by amounts leave such a key out unless the status fits.
    /// </summary>
    public UmsatzsteuerStatus? NurFuerUmsatzsteuer { get; }

    /// <summary>Whether a Buchung of a Mandant with <paramref name="status"/> on its day may carry this key.</summary>
    public bool PasstZu(UmsatzsteuerStatus? status) => NurFuerUmsatzsteuer is not { } nur || nur == status;

    /// <summary>Stable code stored with a position: USt20, USt10, RC, VSt20 …</summary>
    public string Code { get; }

    /// <summary>Whether the key is for an Einnahme or an Ausgabe.</summary>
    public KategorieKind Kind { get; }

    /// <summary>The rate printed on the Beleg; 0 when the Beleg shows no Umsatzsteuer.</summary>
    public decimal RatePercent { get; }

    /// <summary>Short German name shown in pickers and lists.</summary>
    public string Label { get; }

    /// <summary>One German sentence for whoever is unsure which key to take.</summary>
    public string Explanation { get; }

    /// <summary>Where a position with this key enters the UVA; empty when it does not enter it at all.</summary>
    public IReadOnlyList<UvaZuordnung> UvaZuordnungen { get; }

    /// <summary>
    /// The line of the Einnahmen-Ausgaben-Rechnung this key is reserved for, or null for any. A position with such a key
    /// must lie on a Kategorie that feeds this line in the year, and the general pickers do not offer it: the keys of the
    /// Eigenverbrauch would otherwise silently take an ordinary sale out of the UVA or put it into Kennzahl 001.
    /// </summary>
    public string? NurFuerZeile { get; }

    /// <summary>
    /// For an innergemeinschaftlicher Erwerb: the rate of the Erwerbsteuer the acquirer owes on the net amount (Art. 1 and
    /// Art. 19 Abs. 2 of the Binnenmarktregelung in the annex to the UStG); 0 for every other key. The Beleg shows no
    /// Umsatzsteuer (<see cref="RatePercent"/> is 0); the tax is calculated (<see cref="CalculateErwerbsteuer"/>).
    /// </summary>
    public decimal ErwerbsteuerProzent { get; }

    /// <summary>
    /// The key is for an innergemeinschaftlicher Erwerb: its tax arises with the invoice, at the latest on the 15th of the
    /// month after the acquisition, independent of the Versteuerungsart (<see cref="Periodenzuordnung"/>).
    /// </summary>
    public bool IsInnergemeinschaftlicherErwerb => ErwerbsteuerProzent > 0m;

    /// <summary>The Erwerbsteuer on a net amount, to the cent; 0 for a key that is no innergemeinschaftlicher Erwerb.</summary>
    public decimal CalculateErwerbsteuer(decimal net) => MoneyRounding.Umsatzsteuer(net, ErwerbsteuerProzent);

    /// <summary>Whether the Umsatzsteuer of such a position can be claimed back as Vorsteuer.</summary>
    public bool AllowsVorsteuerabzug => UvaZuordnungen.Any(zuordnung => zuordnung.Quelle is UvaQuelle.AbziehbareVorsteuer or UvaQuelle.AbziehbareErwerbsteuer);

    /// <summary>
    /// The calculated Umsatzsteuer for a net amount, rounded to cents. A proposal and plausibility
    /// check only: the amount printed on the Beleg is authoritative.
    /// </summary>
    public decimal CalculateUmsatzsteuer(decimal net) => MoneyRounding.Umsatzsteuer(net, RatePercent);
}
