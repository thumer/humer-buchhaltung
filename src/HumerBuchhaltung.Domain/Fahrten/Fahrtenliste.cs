using HumerBuchhaltung.Domain.Regelwerk;

namespace HumerBuchhaltung.Domain.Fahrten;

/// <summary>What the calculation needs of a trip: its day, the kilometres driven and the passengers.</summary>
public sealed record FahrtPosten(Guid Id, DateOnly Datum, decimal KmGefahren, int Mitfahrer)
{
    public static FahrtPosten Of(Fahrt fahrt)
    {
        ArgumentNullException.ThrowIfNull(fahrt);
        return new FahrtPosten(fahrt.Id, fahrt.Datum, fahrt.KmGefahren, fahrt.Mitfahrer);
    }
}

/// <summary>
/// The Kilometergeld of one trip. <see cref="KmAngesetzt"/> is less than <see cref="KmGefahren"/>
/// only where the yearly limit of the rule set is reached. <see cref="MitfahrerZuschlag"/> is the
/// part of <see cref="Betrag"/> that the passengers add.
/// </summary>
public sealed record FahrtErgebnis(Guid Id, decimal KmGefahren, decimal KmAngesetzt, decimal Betrag, decimal MitfahrerZuschlag);

/// <summary>The year in figures: every amount is the sum of the rounded trips.</summary>
public sealed record FahrtenSumme(int Anzahl, decimal KmGefahren, decimal KmAngesetzt, decimal Betrag, decimal MitfahrerZuschlag)
{
    public static readonly FahrtenSumme Leer = new(0, 0m, 0m, 0m, 0m);

    /// <summary>Kilometres beyond the yearly limit, for which no Kilometergeld is claimed.</summary>
    public decimal KmUeberGrenze => KmGefahren - KmAngesetzt;
}

/// <summary>The Fahrtenliste of one year as calculated: each trip, the sum and the rates used.</summary>
public sealed record FahrtenAuswertung(int Jahr, Kilometergeld Saetze, IReadOnlyList<FahrtErgebnis> Fahrten, FahrtenSumme Summe);

/// <summary>
/// Calculates the Kilometergeld of a year's trips with the rates of that year's rule set.
/// </summary>
/// <remarks>
/// <para>
/// Each trip is calculated by <see cref="Kilometergeld.CalculateFahrt"/> and so rounded to cents
/// once; the year is the sum of the rounded trips. The passenger surcharge of a trip is its
/// amount less the amount without passengers, both rounded: so the parts add up to the cent.
/// </para>
/// <para>
/// Kilometergeld is claimed for at most <see cref="Kilometergeld.MaxKmPerJahr"/> kilometres a
/// year. The trips count in the order they were driven (day, then the order given); the trip
/// that crosses the limit counts with the kilometres up to it, later trips with none. Nothing
/// is dropped silently: <see cref="FahrtErgebnis.KmAngesetzt"/> and
/// <see cref="FahrtenSumme.KmUeberGrenze"/> show it.
/// </para>
/// </remarks>
public static class Fahrtenliste
{
    /// <summary>The line of the Einnahmen-Ausgaben-Rechnung the Kilometergeld of a year goes into.</summary>
    public const string Auswertungszeile = "ReiseUndFahrtspesen";

    /// <summary>
    /// Whether <paramref name="kategorie"/> can take the Kilometergeld of <paramref name="jahr"/>: an
    /// Ausgabe in use, entered in the books, that feeds the line <see cref="Auswertungszeile"/> in that year.
    /// </summary>
    public static bool IstReisekategorie(Stammdaten.Kategorie kategorie, int jahr)
    {
        ArgumentNullException.ThrowIfNull(kategorie);
        return kategorie is { Kind: Stammdaten.KategorieKind.Ausgabe, IsActive: true, NichtAnsetzbar: false }
            && kategorie.AuswertungszeileFor(jahr) == Auswertungszeile;
    }

    public static FahrtenAuswertung Auswerten(int jahr, Kilometergeld saetze, IEnumerable<FahrtPosten> fahrten)
    {
        ArgumentNullException.ThrowIfNull(saetze);
        ArgumentNullException.ThrowIfNull(fahrten);
        var liste = fahrten.ToList();
        if (liste.Find(fahrt => fahrt.Datum.Year != jahr) is { } fremd)
        {
            throw new ArgumentException($"The trip {fremd.Id} of {fremd.Datum:yyyy-MM-dd} does not belong to {jahr}.", nameof(fahrten));
        }

        var rest = (decimal)saetze.MaxKmPerJahr;
        var ergebnisse = new List<FahrtErgebnis>(liste.Count);

        // OrderBy is stable: trips of the same day keep the order they were given in.
        foreach (var fahrt in liste.OrderBy(fahrt => fahrt.Datum))
        {
            ArgumentOutOfRangeException.ThrowIfNegative(fahrt.KmGefahren);
            var angesetzt = Math.Min(fahrt.KmGefahren, rest);
            rest -= angesetzt;
            var betrag = saetze.CalculateFahrt(angesetzt, fahrt.Mitfahrer);
            var ohneMitfahrer = saetze.CalculateFahrt(angesetzt, 0);
            ergebnisse.Add(new FahrtErgebnis(fahrt.Id, fahrt.KmGefahren, angesetzt, betrag, betrag - ohneMitfahrer));
        }

        var summe = new FahrtenSumme(
            ergebnisse.Count,
            ergebnisse.Sum(ergebnis => ergebnis.KmGefahren),
            ergebnisse.Sum(ergebnis => ergebnis.KmAngesetzt),
            ergebnisse.Sum(ergebnis => ergebnis.Betrag),
            ergebnisse.Sum(ergebnis => ergebnis.MitfahrerZuschlag));
        return new FahrtenAuswertung(jahr, saetze, ergebnisse, summe);
    }
}
