namespace HumerBuchhaltung.Domain.Buchhaltung;

/// <summary>
/// Whether a Buchung still lacks its Beleg: it has none and is no Storno. A Storno needs no Beleg of its own; it refers to the one
/// of the Buchung it cancels. The one rule behind the Buchungsliste („ohne Beleg“), the start page and the Prüflauf.
/// </summary>
public static class BelegPflichtRegel
{
    public static bool FehltBeleg(int belege, bool istStorno) => belege == 0 && !istStorno;
}
