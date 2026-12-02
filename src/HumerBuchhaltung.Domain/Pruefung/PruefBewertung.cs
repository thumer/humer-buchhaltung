namespace HumerBuchhaltung.Domain.Pruefung;

/// <summary>Where a hint stands against the decisions: open, decided, or decided on an older stand (changed since; open again).</summary>
public enum PruefhinweisZustand
{
    Offen,
    Entschieden,
    GeaendertSeitEntscheidung,
}

/// <summary>A hint with the decision taken on it, if any.</summary>
public sealed record BewerteterPruefhinweis(Pruefhinweis Hinweis, PruefhinweisZustand Zustand, Pruefentscheidung? Entscheidung)
{
    /// <summary>Waits for a person: never decided, or changed since the decision.</summary>
    public bool IstOffen => Zustand != PruefhinweisZustand.Entschieden;
}

/// <summary>The open hints of a run by severity, and how many are decided.</summary>
public sealed record PruefZahlen(int Fehler, int BitteAnsehen, int Hinweise, int Entschieden)
{
    public int Offen => Fehler + BitteAnsehen + Hinweise;

    /// <summary>Nothing open that is an error or should be looked at; plain hints may stay.</summary>
    public bool Sauber => Fehler == 0 && BitteAnsehen == 0;
}

/// <summary>Puts the hints of a run beside the stored decisions.</summary>
public static class PruefBewertung
{
    public static IReadOnlyList<BewerteterPruefhinweis> Bewerten(IEnumerable<Pruefhinweis> hinweise, IEnumerable<Pruefentscheidung> entscheidungen)
    {
        ArgumentNullException.ThrowIfNull(hinweise);
        ArgumentNullException.ThrowIfNull(entscheidungen);
        var nachSchluessel = entscheidungen.GroupBy(entscheidung => entscheidung.Schluessel, StringComparer.Ordinal).ToDictionary(gruppe => gruppe.Key, gruppe => gruppe.First(), StringComparer.Ordinal);
        return
        [
            .. hinweise.Select(hinweis => nachSchluessel.TryGetValue(hinweis.Schluessel, out var entscheidung)
                ? new BewerteterPruefhinweis(hinweis, entscheidung.Gilt(hinweis) ? PruefhinweisZustand.Entschieden : PruefhinweisZustand.GeaendertSeitEntscheidung, entscheidung)
                : new BewerteterPruefhinweis(hinweis, PruefhinweisZustand.Offen, null)),
        ];
    }

    public static PruefZahlen Zaehlen(IEnumerable<BewerteterPruefhinweis> bewertet)
    {
        ArgumentNullException.ThrowIfNull(bewertet);
        var liste = bewertet.ToList();
        var offen = liste.Where(entry => entry.IstOffen).ToList();
        return new PruefZahlen(
            offen.Count(entry => entry.Hinweis.Schwere == PruefSchwere.Fehler),
            offen.Count(entry => entry.Hinweis.Schwere == PruefSchwere.BitteAnsehen),
            offen.Count(entry => entry.Hinweis.Schwere == PruefSchwere.Hinweis),
            liste.Count(entry => !entry.IstOffen));
    }
}
