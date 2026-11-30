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
        string? nurFuerZeile = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        ArgumentException.ThrowIfNullOrWhiteSpace(explanation);
        ArgumentNullException.ThrowIfNull(uvaZuordnungen);
        ArgumentOutOfRangeException.ThrowIfNegative(ratePercent);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(ratePercent, 100m);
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
    }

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

    /// <summary>Whether the Umsatzsteuer of such a position can be claimed back as Vorsteuer.</summary>
    public bool AllowsVorsteuerabzug => UvaZuordnungen.Any(zuordnung => zuordnung.Quelle == UvaQuelle.AbziehbareVorsteuer);

    /// <summary>
    /// The calculated Umsatzsteuer for a net amount, rounded to cents. A proposal and plausibility
    /// check only: the amount printed on the Beleg is authoritative.
    /// </summary>
    public decimal CalculateUmsatzsteuer(decimal net) => MoneyRounding.Umsatzsteuer(net, RatePercent);
}
