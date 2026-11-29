using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Application.Buchhaltung;

/// <summary>
/// The day that decides period and year of a Buchung (<see cref="Periodenzuordnung.UmsatzsteuerStichtag"/>),
/// and which of its dates that is. While it belongs to no period yet (unpaid under Istbesteuerung),
/// the Belegdatum stands in for showing and sorting, marked as provisional.
/// </summary>
/// <param name="Tag">The Stichtag, or the Belegdatum while there is none.</param>
/// <param name="Vorlaeufig">True while the Buchung belongs to no period yet.</param>
/// <param name="Field">The input field of the date that decided: "zahlungsdatum", "leistungsdatum" or "belegdatum".</param>
public sealed record BuchungStichtag(DateOnly Tag, bool Vorlaeufig, string Field)
{
    public static BuchungStichtag Of(Versteuerungsart versteuerungsart, BuchungArt art, DateOnly belegdatum, DateOnly? leistungsdatum, DateOnly? zahlungsdatum)
    {
        var kind = art == BuchungArt.Einnahme ? KategorieKind.Einnahme : KategorieKind.Ausgabe;
        var tag = Periodenzuordnung.UmsatzsteuerStichtag(versteuerungsart, new Vorgangsdaten(kind, belegdatum, leistungsdatum, zahlungsdatum));
        if (tag is not { } day)
        {
            return new BuchungStichtag(belegdatum, Vorlaeufig: true, "belegdatum");
        }

        var field = day == zahlungsdatum ? "zahlungsdatum" : day == leistungsdatum && day != belegdatum ? "leistungsdatum" : "belegdatum";
        return new BuchungStichtag(day, Vorlaeufig: false, field);
    }

    public static BuchungStichtag Of(Versteuerungsart versteuerungsart, Buchung buchung)
    {
        ArgumentNullException.ThrowIfNull(buchung);
        return Of(versteuerungsart, buchung.Art, buchung.Belegdatum, buchung.Leistungsdatum, buchung.Zahlungsdatum);
    }
}
