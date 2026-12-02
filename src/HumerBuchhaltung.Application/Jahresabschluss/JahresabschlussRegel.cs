using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Jahresabschluss;

namespace HumerBuchhaltung.Application.Jahresabschluss;

/// <summary>
/// Which years a Buchung counts in, read the way the Buchungsliste, the UVA and the Einnahmen-Ausgaben-Rechnung read it, so
/// that the closing of a year and every refusal after it agree with the evaluations. The rules themselves are those of
/// <see cref="AbgeschlossenesJahr"/>.
/// </summary>
public static class JahresabschlussRegel
{
    /// <summary>
    /// The year of the Voranmeldungszeitraum the Buchung counts in (its own or the one its Vorsteuer is caught up in); null
    /// while it belongs to no period yet (unpaid under Istbesteuerung), feeds no Kennzahl, or the Mandant has no UVA that day.
    /// </summary>
    public static int? UvaJahr(BuchungStichtag stichtag, BuchungPerioden perioden)
    {
        ArgumentNullException.ThrowIfNull(stichtag);
        ArgumentNullException.ThrowIfNull(perioden);
        return stichtag.Vorlaeufig || stichtag.OhneUva || perioden.ZeitraumOf(stichtag.PeriodenTag) is null ? null : stichtag.PeriodenTag.Year;
    }

    /// <summary>The years the Buchung counts in with these dates: Einnahmen-Ausgaben-Rechnung and UVA.</summary>
    public static IReadOnlyList<int> Jahre(BuchungStichtag stichtag, BuchungPerioden perioden, int? eaJahr, DateOnly? zahlungsdatum) =>
        AbgeschlossenesJahr.Jahre(AbgeschlossenesJahr.EaJahrVon(eaJahr, zahlungsdatum), UvaJahr(stichtag, perioden));

    /// <summary>The years a stored Buchung counts in (a Vorschlag: where confirming it now would put it).</summary>
    public static IReadOnlyList<int> Jahre(Buchung buchung, BuchungPerioden perioden)
    {
        ArgumentNullException.ThrowIfNull(buchung);
        ArgumentNullException.ThrowIfNull(perioden);
        return Jahre(perioden.StichtagWieBestaetigt(buchung), perioden, buchung.EaJahr, buchung.Zahlungsdatum);
    }

    /// <summary>The year whose closing festschreibt the Buchung (<see cref="AbgeschlossenesJahr.FestgeschriebenMit"/>).</summary>
    public static int? FestgeschriebenMit(Buchung buchung, BuchungPerioden perioden)
    {
        ArgumentNullException.ThrowIfNull(buchung);
        ArgumentNullException.ThrowIfNull(perioden);
        return AbgeschlossenesJahr.FestgeschriebenMit(AbgeschlossenesJahr.EaJahrVon(buchung.EaJahr, buchung.Zahlungsdatum), UvaJahr(perioden.Stichtag(buchung), perioden));
    }

    /// <summary>The first year of <paramref name="jahre"/> that is closed, or null.</summary>
    public static int? ErstesAbgeschlossenes(IEnumerable<int> jahre, IReadOnlySet<int> abgeschlossen)
    {
        ArgumentNullException.ThrowIfNull(jahre);
        ArgumentNullException.ThrowIfNull(abgeschlossen);
        return abgeschlossen.Count == 0 ? null : jahre.Where(abgeschlossen.Contains).Order().Cast<int?>().FirstOrDefault();
    }
}
