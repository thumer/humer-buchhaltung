namespace HumerBuchhaltung.Application.Buchhaltung;

/// <summary>
/// Whether a Buchung still lacks its Beleg: it has none and is no Storno. A Storno needs no Beleg of its
/// own; it refers to the one of the Buchung it cancels. The Buchungsliste filters „ohne Beleg“ by the
/// same rule (in the web: <c>fehltBeleg</c>), so that the count on the start page and the filtered list
/// agree.
/// </summary>
public static class BelegPflicht
{
    public static bool FehltBeleg(BuchungView buchung)
    {
        ArgumentNullException.ThrowIfNull(buchung);
        return Domain.Buchhaltung.BelegPflichtRegel.FehltBeleg(buchung.BelegIds.Count, buchung.StornoVonId is not null);
    }
}
