using System.Globalization;

namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>Direction of the result of a UVA.</summary>
public enum UvaErgebnisArt
{
    /// <summary>Umsatzsteuer exceeds Vorsteuer (or both are equal): the amount is owed to the Finanzamt.</summary>
    Zahllast,

    /// <summary>Vorsteuer exceeds Umsatzsteuer: the amount is credited to the Abgabenkonto (Überschuss).</summary>
    Guthaben,
}

/// <summary>
/// Kennzahl 095 said without a sign: „Zahllast 150,00 €“ or „Guthaben 280,00 €“. A result of zero is a
/// Zahllast of 0,00 €, so that the wording is never ambiguous.
/// </summary>
public sealed record UvaErgebnis(UvaErgebnisArt Art, decimal Amount)
{
    private static readonly NumberFormatInfo AustrianFormat = new()
    {
        NumberDecimalSeparator = ",",
        NumberGroupSeparator = ".",
        NegativeSign = "-",
    };

    /// <summary>Always zero or positive; <see cref="Art"/> says the direction.</summary>
    public decimal Amount { get; } = Amount >= 0m
        ? Amount
        : throw new ArgumentOutOfRangeException(nameof(Amount), "The amount of a UVA result is never negative; the Art says the direction.");

    /// <summary>From the signed figure of Kennzahl 095: positive is a Zahllast, negative a Guthaben.</summary>
    public static UvaErgebnis FromKennzahl095(decimal signedAmount) =>
        signedAmount >= 0m
            ? new UvaErgebnis(UvaErgebnisArt.Zahllast, signedAmount)
            : new UvaErgebnis(UvaErgebnisArt.Guthaben, -signedAmount);

    /// <summary>The figure as typed into Kennzahl 095: negative for a Guthaben.</summary>
    public decimal SignedAmount => Art == UvaErgebnisArt.Guthaben ? -Amount : Amount;

    /// <summary>„Guthaben 1.234,56 €“, as bank statements and FinanzOnline write amounts.</summary>
    public string Display => $"{Art} {Amount.ToString("#,##0.00", AustrianFormat)} €";

    public override string ToString() => Display;
}
