using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Application.Buchhaltung;

/// <summary>
/// The day that decides period and year of a Buchung (<see cref="Periodenzuordnung.UmsatzsteuerStichtag"/>),
/// and which of its dates that is. While it belongs to no period yet (unpaid under Istbesteuerung),
/// the Belegdatum stands in for showing and sorting, marked as provisional.
/// </summary>
/// <param name="Tag">The Stichtag, or the Belegdatum while there is none. Always the Buchung's own date, also when caught up.</param>
/// <param name="Vorlaeufig">True while the Buchung belongs to no period yet.</param>
/// <param name="Field">The input field of the date that decided: "zahlungsdatum", "leistungsdatum" or "belegdatum".</param>
/// <param name="NachgeholtAb">
/// Set for an Ausgabe whose Vorsteuer is caught up in a later period (<see cref="Buchung.VorsteuerNachgeholtAb"/>): the first
/// day of that period. The period is then that one, not the one of <see cref="Tag"/>.
/// </param>
/// <param name="OhneUva">
/// Every position has a Steuerschlüssel that feeds no Kennzahl (<see cref="BuchungPerioden.BeruehrtKeineKennzahl"/>): the
/// Buchung is part of no UVA figure, so a report neither contains nor locks it (<see cref="BuchungPerioden.GemeldetIn"/>).
/// </param>
public sealed record BuchungStichtag(DateOnly Tag, bool Vorlaeufig, string Field, DateOnly? NachgeholtAb = null, bool OhneUva = false)
{
    /// <summary>The day whose Voranmeldungszeitraum the Buchung counts in: the start of the catching-up period, else <see cref="Tag"/>.</summary>
    public DateOnly PeriodenTag => NachgeholtAb ?? Tag;

    /// <summary>The Vorsteuer is caught up in a later period than the one of its own date.</summary>
    public bool Nachgeholt => NachgeholtAb is not null;

    /// <param name="innergemeinschaftlicherErwerb">A position is an innergemeinschaftlicher Erwerb: its tax point does not depend on the payment.</param>
    public static BuchungStichtag Of(Versteuerungsart versteuerungsart, BuchungArt art, DateOnly belegdatum, DateOnly? leistungsdatum, DateOnly? zahlungsdatum, bool innergemeinschaftlicherErwerb = false)
    {
        var kind = art == BuchungArt.Einnahme ? KategorieKind.Einnahme : KategorieKind.Ausgabe;
        var tag = Periodenzuordnung.UmsatzsteuerStichtag(versteuerungsart, new Vorgangsdaten(kind, belegdatum, leistungsdatum, zahlungsdatum, innergemeinschaftlicherErwerb));
        if (tag is not { } day)
        {
            return new BuchungStichtag(belegdatum, Vorlaeufig: true, "belegdatum");
        }

        var field = day == zahlungsdatum ? "zahlungsdatum" : day == leistungsdatum && day != belegdatum ? "leistungsdatum" : "belegdatum";
        return new BuchungStichtag(day, Vorlaeufig: false, field);
    }

    public static BuchungStichtag Of(Versteuerungsart versteuerungsart, Buchung buchung, bool innergemeinschaftlicherErwerb = false)
    {
        ArgumentNullException.ThrowIfNull(buchung);
        var stichtag = Of(versteuerungsart, buchung.Art, buchung.Belegdatum, buchung.Leistungsdatum, buchung.Zahlungsdatum, innergemeinschaftlicherErwerb);
        return stichtag.Vorlaeufig ? stichtag : stichtag with { NachgeholtAb = buchung.VorsteuerNachgeholtAb };
    }
}
