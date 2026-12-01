using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>What choosing a key by the amounts noticed besides the key itself.</summary>
public enum SteuerschluesselBefund
{
    /// <summary>The amounts fit a key whose rate differs from the rate stated next to them.</summary>
    SatzWeichtAb,

    /// <summary>The key fits, but its calculated Umsatzsteuer differs by a cent from the stated one; the stated one counts.</summary>
    CentDifferenz,

    /// <summary>No key of the year fits the amounts within a cent.</summary>
    PasstZuKeinemSatz,
}

/// <summary>
/// The key chosen for a position, the Umsatzsteuer it calculates (a check only: the stated amount
/// counts) and what was noticed. <see cref="Schluessel"/> is null when no key can be chosen safely.
/// </summary>
public sealed record SteuerschluesselTreffer(
    Steuerschluessel? Schluessel,
    decimal? GerechneteUmsatzsteuer,
    IReadOnlyList<SteuerschluesselBefund> Befunde);

/// <summary>
/// Chooses the Steuerschlüssel of a position with Umsatzsteuer from its amounts: the key whose rate
/// gives the stated Umsatzsteuer from the net amount within a cent. A rate stated next to the
/// amounts only breaks a tie and is otherwise checked. Used by the takeover of the workbooks and by
/// the Belegerkennung, so that both read the same amounts the same way.
/// </summary>
public static class SteuerschluesselWahl
{
    /// <summary>The largest difference between calculated and stated Umsatzsteuer that still fits a rate.</summary>
    public const decimal Toleranz = 0.01m;

    /// <summary>
    /// The key for a position of <paramref name="kind"/> with Umsatzsteuer other than zero. Positions
    /// without Umsatzsteuer are not decided here: which zero key fits (none, Übergang der
    /// Steuerschuld, no Vorsteuer) depends on what else is known about the document.
    /// </summary>
    public static SteuerschluesselTreffer NachBetraegen(Jahresregelwerk regelwerk, KategorieKind kind, decimal netto, decimal umsatzsteuer, decimal? satz)
    {
        ArgumentNullException.ThrowIfNull(regelwerk);
        if (umsatzsteuer == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(umsatzsteuer), "Positions without Umsatzsteuer are not chosen by their amounts.");
        }

        // Keys reserved for one line (the Eigenverbrauch) and the innergemeinschaftlicher Erwerb, whose tax is
        // not printed on the document, are never chosen by amounts: a 20 % sale fits EVUSt20 as exactly as USt20.
        var keys = Waehlbar(regelwerk, kind);
        var fitting = keys
            .Where(key => key.RatePercent > 0 && Math.Abs(key.CalculateUmsatzsteuer(netto) - umsatzsteuer) <= Toleranz)
            .OrderBy(key => key.RatePercent == satz ? 0 : 1)
            .ThenBy(key => Math.Abs(key.CalculateUmsatzsteuer(netto) - umsatzsteuer))
            .ToList();
        if (fitting.Count == 0)
        {
            var stated = keys.FirstOrDefault(key => key.RatePercent > 0 && key.RatePercent == satz);
            return new SteuerschluesselTreffer(stated, stated?.CalculateUmsatzsteuer(netto), [SteuerschluesselBefund.PasstZuKeinemSatz]);
        }

        var chosen = fitting[0];
        var calculated = chosen.CalculateUmsatzsteuer(netto);
        var befunde = new List<SteuerschluesselBefund>();
        if (satz is { } statedRate && statedRate != chosen.RatePercent)
        {
            befunde.Add(SteuerschluesselBefund.SatzWeichtAb);
        }

        if (calculated != umsatzsteuer)
        {
            befunde.Add(SteuerschluesselBefund.CentDifferenz);
        }

        return new SteuerschluesselTreffer(chosen, calculated, befunde);
    }

    /// <summary>
    /// The keys of <paramref name="kind"/> a choice by amounts may land on: no key reserved for one line, no Erwerb, and a key
    /// reserved for one Umsatzsteuer status (<see cref="Steuerschluessel.NurFuerUmsatzsteuer"/>, „KU“) only when
    /// <paramref name="status"/> is that one – unknown, never.
    /// </summary>
    public static IReadOnlyList<Steuerschluessel> Waehlbar(Jahresregelwerk regelwerk, KategorieKind kind, UmsatzsteuerStatus? status = null)
    {
        ArgumentNullException.ThrowIfNull(regelwerk);
        return [.. regelwerk.SteuerschluesselFor(kind).Where(key => key.NurFuerZeile is null && !key.IsInnergemeinschaftlicherErwerb && (key.NurFuerUmsatzsteuer is null || key.NurFuerUmsatzsteuer == status))];
    }
}
