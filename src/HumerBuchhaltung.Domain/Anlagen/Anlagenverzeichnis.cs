namespace HumerBuchhaltung.Domain.Anlagen;

/// <summary>Where a Wirtschaftsgut stands in a year of the asset register.</summary>
public enum AnlageVerlauf
{
    /// <summary>Put into operation only in a later year; not on the sheet.</summary>
    NochNichtInBetrieb,

    /// <summary>Depreciated this year, and later years follow.</summary>
    Laufend,

    /// <summary>The last year with depreciation; the book value is zero at its end.</summary>
    EndetImJahr,

    /// <summary>Fully depreciated in an earlier year; stays on the sheet with zero.</summary>
    Abgeschrieben,

    /// <summary>Leaves the business this year (Abgang); its remaining book value goes out.</summary>
    ScheidetAus,

    /// <summary>Left the business in an earlier year; not on the sheet.</summary>
    Ausgeschieden,
}

/// <summary>
/// One line of the asset register (Anlagenverzeichnis) of a year, as on the printed sheet:
/// <c>BuchwertBeginn + Zugang − Abschreibung − Abgang = BuchwertEnde</c>.
/// </summary>
/// <param name="Anschaffungskosten">The cost, for lines on the sheet; zero for lines that are not.</param>
/// <param name="Zugang">The cost, in the year it was put into operation.</param>
/// <param name="Abgang">The remaining book value that leaves with an Abgang in this year.</param>
/// <param name="Rekonstruiert">A year up to the cut-off of a takeover: calculated for display, not kept here.</param>
public sealed record AnlagenverzeichnisZeile(
    int Jahr,
    AnlageVerlauf Verlauf,
    decimal Anschaffungskosten,
    decimal BuchwertBeginn,
    decimal Zugang,
    decimal Abschreibung,
    decimal Abgang,
    decimal BuchwertEnde,
    bool Rekonstruiert)
{
    /// <summary>Whether the line belongs on the sheet of its year (also when fully depreciated).</summary>
    public bool ImVerzeichnis => Verlauf is not (AnlageVerlauf.NochNichtInBetrieb or AnlageVerlauf.Ausgeschieden);
}

/// <summary>The foot of the asset register of a year: sums of the rounded lines.</summary>
public sealed record AnlagenverzeichnisSummen(
    int Jahr,
    int Anzahl,
    decimal Anschaffungskosten,
    decimal BuchwertBeginn,
    decimal Zugang,
    decimal Abschreibung,
    decimal Abgang,
    decimal BuchwertEnde)
{
    /// <summary>
    /// Adds the lines of one year. Lines that are not on the sheet add nothing; lines of another
    /// year are refused.
    /// </summary>
    public static AnlagenverzeichnisSummen Von(int jahr, IEnumerable<AnlagenverzeichnisZeile> zeilen)
    {
        ArgumentNullException.ThrowIfNull(zeilen);
        var imVerzeichnis = new List<AnlagenverzeichnisZeile>();
        foreach (var zeile in zeilen)
        {
            if (zeile.Jahr != jahr)
            {
                throw new ArgumentException($"A line of {zeile.Jahr} does not belong to the register of {jahr}.", nameof(zeilen));
            }

            if (zeile.ImVerzeichnis)
            {
                imVerzeichnis.Add(zeile);
            }
        }

        return new AnlagenverzeichnisSummen(
            jahr,
            imVerzeichnis.Count,
            imVerzeichnis.Sum(zeile => zeile.Anschaffungskosten),
            imVerzeichnis.Sum(zeile => zeile.BuchwertBeginn),
            imVerzeichnis.Sum(zeile => zeile.Zugang),
            imVerzeichnis.Sum(zeile => zeile.Abschreibung),
            imVerzeichnis.Sum(zeile => zeile.Abgang),
            imVerzeichnis.Sum(zeile => zeile.BuchwertEnde));
    }
}
