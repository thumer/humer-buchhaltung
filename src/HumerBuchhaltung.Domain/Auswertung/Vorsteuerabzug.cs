using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Auswertung;

/// <summary>
/// How the Ausgaben of a year count in the Einnahmen-Ausgaben-Rechnung, so that its screen and its exports can say it:
/// net when the Vorsteuer is deducted, gross when it is not (a Kleinunternehmer), or by the day of payment when the
/// Steuerprofil changes between the two during the year.
/// </summary>
public enum Vorsteuerabzug
{
    /// <summary>Every Steuerprofil in force in the year deducts Vorsteuer, or there is none: Ausgaben count net.</summary>
    Ja,

    /// <summary>No Steuerprofil in force in the year deducts Vorsteuer (Kleinunternehmer, no Unternehmer): Ausgaben count gross.</summary>
    Nein,

    /// <summary>The Steuerprofil changes during the year between the two: each Ausgabe counts by the profile on its day of payment.</summary>
    Teilweise,
}

/// <summary>
/// The one rule whether the Vorsteuer of a Buchung is deducted, used by the Einnahmen-Ausgaben-Rechnung
/// (<see cref="EinnahmenAusgabenPosition.From(Buchhaltung.Buchung, IReadOnlyList{Steuerprofil})"/>), the UVA and the hints of
/// the Buchung form, and behind <see cref="Vorsteuerabzug"/> for a year. The day that decides is the day of payment (before
/// payment the Leistungsdatum, else the Belegdatum): the day the Einnahmen-Ausgaben-Rechnung counts the Ausgabe, and under
/// Istbesteuerung the day the UVA would count its Vorsteuer – so a Vorsteuer is either deducted or part of the expense,
/// never both and never neither.
/// </summary>
public static class VorsteuerabzugRegel
{
    /// <summary>Whether a Mandant with this status deducts Vorsteuer; without a Steuerprofil it counts as deductible.</summary>
    public static bool Abziehbar(UmsatzsteuerStatus? status) => status is not (UmsatzsteuerStatus.Kleinunternehmer or UmsatzsteuerStatus.KeinUnternehmer);

    /// <summary>The day whose Steuerprofil decides: the day of payment, before payment the Leistungsdatum, else the Belegdatum.</summary>
    public static DateOnly Tag(DateOnly belegdatum, DateOnly? leistungsdatum, DateOnly? zahlungsdatum) => zahlungsdatum ?? leistungsdatum ?? belegdatum;

    /// <summary>
    /// Whether a Buchung with these dates deducts no Vorsteuer: the Steuerprofil on its <see cref="Tag"/> is that of a
    /// Kleinunternehmer or of no Unternehmer. An Ausgabe then counts with its Umsatzsteuer, and its Vorsteuer goes into no UVA.
    /// </summary>
    public static bool OhneAbzug(IReadOnlyList<Steuerprofil> profile, DateOnly belegdatum, DateOnly? leistungsdatum, DateOnly? zahlungsdatum)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return !Abziehbar(Steuerprofil.ValidOn(profile, Tag(belegdatum, leistungsdatum, zahlungsdatum))?.Umsatzsteuer);
    }

    /// <summary>
    /// The Steuerprofile in force in <paramref name="jahr"/> – the one valid on 1 January and each one starting later in the
    /// year – and whether they deduct Vorsteuer.
    /// </summary>
    public static Vorsteuerabzug ImJahr(IReadOnlyList<Steuerprofil> profile, int jahr)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var beginn = new DateOnly(jahr, 1, 1);
        var ende = new DateOnly(jahr, 12, 31);
        var imJahr = profile.Where(profil => profil.ValidFrom > beginn && profil.ValidFrom <= ende).ToList();
        if (Steuerprofil.ValidOn(profile, beginn) is { } amJahresbeginn)
        {
            imJahr.Add(amJahresbeginn);
        }

        var abziehbar = imJahr.Select(profil => Abziehbar(profil.Umsatzsteuer)).Distinct().ToList();
        return abziehbar switch
        {
            [false] => Vorsteuerabzug.Nein,
            [true, false] or [false, true] => Vorsteuerabzug.Teilweise,
            _ => Vorsteuerabzug.Ja,
        };
    }
}
