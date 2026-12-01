using HumerBuchhaltung.Domain.Sozialversicherung;

namespace HumerBuchhaltung.Application.Sozialversicherung;

/// <summary>One figure against its limit: the amount so far, the limit, where „nähert sich“ starts, what is left, the level.</summary>
public sealed record GsvgGrenzeView(decimal Betrag, decimal Grenze, decimal Warngrenze, decimal BisZurGrenze, GsvgStufe Stufe);

/// <summary>
/// The exemption from the GSVG pension and health insurance (§ 4 Abs. 1 Z 7 GSVG) in a year, beside the Kleinunternehmer
/// counter. <see cref="Ausgenommen"/>: a period of the exemption (<c>…/gsvg-ausnahmen</c>) touches the year; only then the
/// figures are set. <see cref="Einkuenfte"/> is the result of the Einnahmen-Ausgaben-Rechnung after the Grundfreibetrag (the
/// figure its page shows as „Ergebnis nach Grundfreibetrag“), <see cref="Umsatz"/> the turnover the Kleinunternehmer counter
/// counts (gross, by the day of the service). <see cref="Stufe"/> is the worse of the two. <see cref="Hinweis"/> says in one
/// calm sentence where it stands and what to do; <see cref="Umfang"/> that only this Mandant is counted;
/// <see cref="Vorlaeufig"/> the provisional points of the rule set for it.
/// </summary>
public sealed record GsvgAusnahmeView(
    int Jahr,
    bool Ausgenommen,
    DateOnly? AusgenommenAb,
    DateOnly? AusgenommenBis,
    GsvgGrenzeView? Einkuenfte,
    GsvgGrenzeView? Umsatz,
    GsvgStufe? Stufe,
    string? Hinweis,
    string Umfang,
    IReadOnlyList<string> Vorlaeufig);

/// <summary>Watches the limits of the GSVG exemption for the Mandant of the current request. Reads only.</summary>
public interface IGsvgAusnahmeService
{
    /// <summary>Null for a year whose rule set (or its GSVG limits) is missing.</summary>
    Task<GsvgAusnahmeView?> GetAsync(int jahr, CancellationToken cancellationToken);
}
