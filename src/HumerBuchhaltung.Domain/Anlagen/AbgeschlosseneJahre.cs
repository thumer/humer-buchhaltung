namespace HumerBuchhaltung.Domain.Anlagen;

/// <summary>
/// What is filed stays as it is (AGENTS.md, "Gemeldetes bleibt stehen"): once the declaration of a
/// year is filed, its asset register is part of it. A change of a Wirtschaftsgut (new, changed,
/// deleted, an Abgang recorded or taken back) is allowed only while it leaves the lines of every
/// closed year exactly as they are; a correction of a filed year is a matter of its own.
/// </summary>
public static class AbgeschlosseneJahre
{
    /// <summary>
    /// The closed years whose line of the register would differ after the change, ascending; empty
    /// when the change may be made. <paramref name="vorher"/> is null for a new Wirtschaftsgut,
    /// <paramref name="nachher"/> null for one that is deleted. Each closed year is calculated with
    /// the rules of that year.
    /// </summary>
    /// <remarks>
    /// Only what the sheet shows counts: whether the line is on it and its amounts. Whether a year
    /// up to a takeover is reconstructed only says where the figures come from.
    /// </remarks>
    public static IReadOnlyList<int> GeaenderteJahre(
        AbschreibungInput? vorher,
        AbschreibungInput? nachher,
        IReadOnlyDictionary<int, Abschreibungsregeln> abgeschlossen)
    {
        ArgumentNullException.ThrowIfNull(abgeschlossen);
        var geaendert = new List<int>();
        foreach (var (jahr, regeln) in abgeschlossen.OrderBy(entry => entry.Key))
        {
            if (Zeile(vorher, regeln, jahr) != Zeile(nachher, regeln, jahr))
            {
                geaendert.Add(jahr);
            }
        }

        return geaendert;
    }

    private static AnlagenverzeichnisZeile? Zeile(AbschreibungInput? input, Abschreibungsregeln regeln, int jahr)
    {
        if (input is null)
        {
            return null;
        }

        var zeile = Abschreibungsplan.Berechnen(input, regeln).ZeileIm(jahr);
        return zeile.ImVerzeichnis ? zeile with { Rekonstruiert = false } : null;
    }
}
