namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>What the figure of a Kennzahl means, and so how it enters the result (Kennzahl 095).</summary>
public enum UvaKennzahlRole
{
    /// <summary>A Bemessungsgrundlage without tax next to it (000, 021); does not change the result.</summary>
    Bemessungsgrundlage,

    /// <summary>A Bemessungsgrundlage with the Umsatzsteuer on it in a column next to it (022, 029); the tax adds to the result.</summary>
    BemessungsgrundlageMitSteuer,

    /// <summary>The figure is an Umsatzsteuer owed (for example from an Übergang der Steuerschuld on a purchase); adds to the result.</summary>
    Umsatzsteuer,

    /// <summary>The figure is a Vorsteuer (060); subtracts from the result.</summary>
    Vorsteuer,

    /// <summary>Umsatzsteuer minus Vorsteuer (095). Exactly one per form; calculated, never assigned.</summary>
    Ergebnis,

    /// <summary>
    /// The correction of the Umsatzsteuer (090, „Sonstige Berichtigungen“): calculated, never assigned by a key. It takes the
    /// tax of a Bemessungsgrundlage whose total in the period is negative (<see cref="NegativeBetraege"/>); a minus lowers the result.
    /// </summary>
    UmsatzsteuerBerichtigung,

    /// <summary>
    /// The correction of the Vorsteuer (067, „Berichtigung gemäß § 16“): calculated, never assigned by a key. It takes a
    /// Vorsteuer Kennzahl whose total in the period is negative, with the sign turned (<see cref="NegativeBetraege"/>); a plus
    /// raises the result, as the Vorsteuer it stands for is lower.
    /// </summary>
    VorsteuerBerichtigung,
}

/// <summary>One Kennzahl of the Umsatzsteuervoranmeldung (form U 30) of a year, as FinanzOnline shows it.</summary>
public sealed record UvaKennzahl
{
    public UvaKennzahl(string nummer, UvaKennzahlRole role, string label, string explanation)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nummer);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        ArgumentException.ThrowIfNullOrWhiteSpace(explanation);
        if (!Enum.IsDefined(role))
        {
            throw new ArgumentOutOfRangeException(nameof(role));
        }

        Nummer = nummer;
        Role = role;
        Label = label;
        Explanation = explanation;
    }

    /// <summary>"000", "022", "095": the number printed on the form.</summary>
    public string Nummer { get; }

    public UvaKennzahlRole Role { get; }

    /// <summary>German wording as shown to users.</summary>
    public string Label { get; }

    /// <summary>One German sentence what goes into this Kennzahl.</summary>
    public string Explanation { get; }

    /// <summary>
    /// The Kennzahl whose total this one is a part of: 021, 022 and 029 are parts of 000, 072 of 070. When a part is negative
    /// and reported as zero, the whole takes the changes of the Entgelt only as far as the part absorbs them
    /// (<see cref="NegativeBetraege"/>).
    /// </summary>
    public string? TeilVon { get; init; }

    /// <summary>Whether a correction (090, 067) that carries a negative figure or a sign of its own.</summary>
    public bool IstBerichtigung => Role is UvaKennzahlRole.UmsatzsteuerBerichtigung or UvaKennzahlRole.VorsteuerBerichtigung;

    /// <summary>Whether FinanzOnline shows the Umsatzsteuer on the amount in a column next to it.</summary>
    public bool HasSteuerColumn => Role == UvaKennzahlRole.BemessungsgrundlageMitSteuer;

    /// <summary>Whether a Steuerschluessel may put this amount into this Kennzahl.</summary>
    public bool Accepts(UvaQuelle quelle) => (Role, quelle) switch
    {
        (UvaKennzahlRole.Bemessungsgrundlage, UvaQuelle.Net) => true,
        (UvaKennzahlRole.BemessungsgrundlageMitSteuer, UvaQuelle.Net or UvaQuelle.Umsatzsteuer or UvaQuelle.Erwerbsteuer) => true,
        (UvaKennzahlRole.Umsatzsteuer, UvaQuelle.Umsatzsteuer or UvaQuelle.Erwerbsteuer) => true,
        (UvaKennzahlRole.Vorsteuer, UvaQuelle.AbziehbareVorsteuer or UvaQuelle.AbziehbareErwerbsteuer) => true,
        _ => false,
    };
}
