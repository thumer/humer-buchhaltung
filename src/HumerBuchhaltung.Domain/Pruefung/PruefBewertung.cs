namespace HumerBuchhaltung.Domain.Pruefung;

/// <summary>
/// Where a hint stands against the decisions: open, decided, decided on an older stand (changed since; open again), or – for a
/// conjecture of the language model – about Buchungen changed since its review (shown apart, never open).
/// </summary>
public enum PruefhinweisZustand
{
    Offen,
    Entschieden,
    GeaendertSeitEntscheidung,
    GeaendertSeitDurchsicht,
}

/// <summary>A hint with the decision taken on it, if any.</summary>
public sealed record BewerteterPruefhinweis(Pruefhinweis Hinweis, PruefhinweisZustand Zustand, Pruefentscheidung? Entscheidung)
{
    /// <summary>Waits for a person: never decided, or changed since the decision.</summary>
    public bool IstOffen => Zustand is PruefhinweisZustand.Offen or PruefhinweisZustand.GeaendertSeitEntscheidung;
}

/// <summary>
/// The open hints of the fixed rules by severity, how many hints are decided, and how many open conjectures of the review by
/// the language model there are (<see cref="Vermutungen"/>). Conjectures are counted apart and never make a scope unclean: a
/// guess of a model does not hold up the Jahresabschluss, and the fixed rules stay the measure of „sauber“.
/// </summary>
public sealed record PruefZahlen(int Fehler, int BitteAnsehen, int Hinweise, int Entschieden, int Vermutungen = 0)
{
    /// <summary>Open hints of the fixed rules.</summary>
    public int Offen => Fehler + BitteAnsehen + Hinweise;

    /// <summary>Nothing open of the fixed rules that is an error or should be looked at; plain hints and conjectures may stay.</summary>
    public bool Sauber => Fehler == 0 && BitteAnsehen == 0;
}

/// <summary>Puts the hints of a run beside the stored decisions.</summary>
public static class PruefBewertung
{
    /// <remarks>
    /// A decision that still holds wins. Otherwise a conjecture about Buchungen changed since its review is
    /// <see cref="PruefhinweisZustand.GeaendertSeitDurchsicht"/>, also when it was decided on the old stand: the correction
    /// answered it, and the next review looks at the Buchung again.
    /// </remarks>
    public static IReadOnlyList<BewerteterPruefhinweis> Bewerten(IEnumerable<Pruefhinweis> hinweise, IEnumerable<Pruefentscheidung> entscheidungen)
    {
        ArgumentNullException.ThrowIfNull(hinweise);
        ArgumentNullException.ThrowIfNull(entscheidungen);
        var nachSchluessel = entscheidungen.GroupBy(entscheidung => entscheidung.Schluessel, StringComparer.Ordinal).ToDictionary(gruppe => gruppe.Key, gruppe => gruppe.First(), StringComparer.Ordinal);
        return [.. hinweise.Select(hinweis => Bewerten(hinweis, nachSchluessel.GetValueOrDefault(hinweis.Schluessel)))];
    }

    private static BewerteterPruefhinweis Bewerten(Pruefhinweis hinweis, Pruefentscheidung? entscheidung)
    {
        if (entscheidung is not null && entscheidung.Gilt(hinweis))
        {
            return new BewerteterPruefhinweis(hinweis, PruefhinweisZustand.Entschieden, entscheidung);
        }

        if (hinweis.Ueberholt)
        {
            return new BewerteterPruefhinweis(hinweis, PruefhinweisZustand.GeaendertSeitDurchsicht, entscheidung);
        }

        return entscheidung is null
            ? new BewerteterPruefhinweis(hinweis, PruefhinweisZustand.Offen, null)
            : new BewerteterPruefhinweis(hinweis, PruefhinweisZustand.GeaendertSeitEntscheidung, entscheidung);
    }

    public static PruefZahlen Zaehlen(IEnumerable<BewerteterPruefhinweis> bewertet)
    {
        ArgumentNullException.ThrowIfNull(bewertet);
        var liste = bewertet.ToList();
        var offen = liste.Where(entry => entry.IstOffen && entry.Hinweis.Quelle == PruefQuelle.Regel).ToList();
        return new PruefZahlen(
            offen.Count(entry => entry.Hinweis.Schwere == PruefSchwere.Fehler),
            offen.Count(entry => entry.Hinweis.Schwere == PruefSchwere.BitteAnsehen),
            offen.Count(entry => entry.Hinweis.Schwere == PruefSchwere.Hinweis),
            liste.Count(entry => entry.Zustand == PruefhinweisZustand.Entschieden),
            liste.Count(entry => entry.IstOffen && entry.Hinweis.Quelle != PruefQuelle.Regel));
    }
}
