using System.Globalization;
using HumerBuchhaltung.Domain.Anlagen;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Veranlagung;

namespace HumerBuchhaltung.Domain.Tests.Veranlagung;

/// <summary>Builds fictitious cases of an Arbeitnehmerveranlagung; every amount and label is invented.</summary>
internal static class Fall
{
    public const string Arbeitgeber = "Arbeitgeber Muster";

    public static VeranlagungReferenz Referenz(string bezeichnung) => new(Guid.NewGuid(), bezeichnung);

    /// <summary>An amount from a DataRow, exact (a double would carry binary fractions into the decimal).</summary>
    public static decimal Euro(string value) => decimal.Parse(value, CultureInfo.InvariantCulture);

    /// <summary>A whole year of wages from one employer.</summary>
    public static VeranlagungLohnzettel Dienstverhaeltnis(
        int jahr,
        int telearbeitstage = 0,
        decimal steuerfrei = 0m,
        string stelle = Arbeitgeber,
        BezugsArt art = BezugsArt.Arbeitgeber,
        int vonMonat = 1,
        int bisMonat = 12) =>
        new(
            stelle,
            art,
            new DateOnly(jahr, vonMonat, 1),
            new DateOnly(jahr, bisMonat, DateTime.DaysInMonth(jahr, bisMonat)),
            SteuerpflichtigeBezuege: 38_450.00m,
            AnrechenbareLohnsteuer: 6_120.35m,
            telearbeitstage,
            steuerfrei);

    public static VeranlagungPosition Position(
        VeranlagungZeile zeile,
        decimal betrag,
        int jahr,
        decimal? privatanteil = null,
        bool mitBeleg = true,
        int monat = 3) =>
        new(zeile, new DateOnly(jahr, monat, 15), betrag, Referenz($"{zeile} {betrag}"), privatanteil, mitBeleg);

    public static VeranlagungArbeitsmittel Arbeitsmittel(
        VeranlagungZeile zeile,
        decimal anschaffungskosten,
        DateOnly inbetriebnahme,
        int nutzungsdauer = 3,
        decimal privatanteil = 0m,
        Anfangsbestand? anfangsbestand = null,
        DateOnly? abgang = null) =>
        new(zeile, Referenz("Gerät"), inbetriebnahme, anschaffungskosten, nutzungsdauer, privatanteil, anfangsbestand, abgang);

    public static VeranlagungGrundlagen Grundlagen(
        int jahr,
        IReadOnlyList<VeranlagungLohnzettel>? lohnzettel = null,
        IReadOnlyList<VeranlagungPosition>? positionen = null,
        IReadOnlyList<VeranlagungArbeitsmittel>? arbeitsmittel = null,
        decimal mobiliarVortrag = 0m,
        bool telearbeitVereinbart = false) =>
        new(jahr, lohnzettel ?? [Dienstverhaeltnis(jahr)], positionen ?? [], arbeitsmittel ?? [], mobiliarVortrag, telearbeitVereinbart);

    public static VeranlagungBerechnung Berechnen(VeranlagungGrundlagen grundlagen) => VeranlagungRechner.Berechnen(grundlagen);

    public static bool Hat(this VeranlagungBerechnung berechnung, VeranlagungHinweisCode code) =>
        berechnung.Hinweise.Any(hinweis => hinweis.Code == code);

    public static VeranlagungHinweis Hinweis(this VeranlagungBerechnung berechnung, VeranlagungHinweisCode code) =>
        berechnung.Hinweise.Single(hinweis => hinweis.Code == code);

    public static VeranlagungSchrittArt[] Arten(this VeranlagungZeileErgebnis zeile) => [.. zeile.Herleitung.Select(schritt => schritt.Art)];
}
