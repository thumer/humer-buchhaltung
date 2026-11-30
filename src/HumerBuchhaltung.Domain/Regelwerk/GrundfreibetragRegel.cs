using HumerBuchhaltung.Domain.Money;

namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>
/// The Grundfreibetrag of the Gewinnfreibetrag (§ 10 Abs. 1 Z 2 EStG): a share of the profit that stays free of income
/// tax without any investment. Only this part is modelled; the investment-based part (investitionsbedingter
/// Gewinnfreibetrag) is not. The family has always deducted it, so the Einnahmen-Ausgaben-Rechnung shows the result
/// before it, the Grundfreibetrag and the result after it.
/// <para>
/// For a partnership (GesbR) the highest base applies to the business as a whole and the Grundfreibetrag is divided among
/// the Beteiligte by their shares of the profit (§ 10 Abs. 1 Z 2 last sentence EStG, as far as known). The limit per person
/// over all their businesses is not checked here. Steuerberater: confirm the figures of each year.
/// </para>
/// </summary>
/// <param name="Prozent">Share of the profit that is free.</param>
/// <param name="HoechstBemessungsgrundlage">The profit up to which the share applies, for the business as a whole.</param>
public sealed record GrundfreibetragRegel(decimal Prozent, decimal HoechstBemessungsgrundlage)
{
    /// <summary>The highest Grundfreibetrag of a year: the share of the highest base.</summary>
    public decimal Hoechstbetrag => MoneyRounding.ToCents(HoechstBemessungsgrundlage * Prozent / 100m);

    /// <summary>The base: the profit, at most the highest base; zero for a loss or no result.</summary>
    public decimal Bemessungsgrundlage(decimal gewinn) => gewinn <= 0m ? 0m : Math.Min(gewinn, HoechstBemessungsgrundlage);

    /// <summary>The Grundfreibetrag of a profit, to the cent; zero for a loss.</summary>
    public decimal Betrag(decimal gewinn) => MoneyRounding.ToCents(Bemessungsgrundlage(gewinn) * Prozent / 100m);
}
