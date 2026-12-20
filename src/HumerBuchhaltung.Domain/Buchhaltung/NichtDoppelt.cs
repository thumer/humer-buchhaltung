namespace HumerBuchhaltung.Domain.Buchhaltung;

/// <summary>
/// A person's decision that two Buchungen the rule calls likely the same business case (<see cref="Geschaeftsfall"/>) are
/// two: „ist nicht doppelt“. The pair then no longer appears among the possible duplicates. Taking the decision back deletes
/// it (the change log keeps it); nothing else of it ever changes. The pair is stored in a fixed order, so that it is found
/// whichever of the two is named first. No foreign keys: a decision outlives a Buchung that is deleted later and then simply
/// matches nothing.
/// </summary>
public sealed class NichtDoppelt : IBuchhaltungsdaten
{
    private NichtDoppelt()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    /// <summary>The first Buchung of the pair (the smaller ID).</summary>
    public Guid BuchungId { get; private set; }

    /// <summary>The second Buchung of the pair (the larger ID).</summary>
    public Guid AndereBuchungId { get; private set; }

    public Guid EntschiedenVon { get; private set; }

    public DateTimeOffset EntschiedenAm { get; private set; }

    public string DisplayLabel => "Ist nicht doppelt";

    /// <summary>The pair in the order it is stored.</summary>
    public static (Guid Erste, Guid Zweite) Paar(Guid eine, Guid andere) => eine.CompareTo(andere) <= 0 ? (eine, andere) : (andere, eine);

    public static NichtDoppelt Create(Guid id, Guid mandantId, Guid buchungId, Guid andereBuchungId, Confirmation confirmation)
    {
        if (id == Guid.Empty || mandantId == Guid.Empty || buchungId == Guid.Empty || andereBuchungId == Guid.Empty)
        {
            throw new ArgumentException("A decision needs its ID, its Mandant and both Buchungen.", nameof(id));
        }

        if (buchungId == andereBuchungId)
        {
            throw new ArgumentException("A Buchung is no duplicate of itself; a decision names two.", nameof(andereBuchungId));
        }

        if (confirmation.UserId == Guid.Empty)
        {
            throw new ArgumentException("A decision names the person who took it.", nameof(confirmation));
        }

        var (erste, zweite) = Paar(buchungId, andereBuchungId);
        return new NichtDoppelt
        {
            Id = id,
            MandantId = mandantId,
            BuchungId = erste,
            AndereBuchungId = zweite,
            EntschiedenVon = confirmation.UserId,
            EntschiedenAm = confirmation.At,
        };
    }

    /// <summary>Whether the decision is about the pair of <paramref name="eine"/> and <paramref name="andere"/>.</summary>
    public bool Betrifft(Guid eine, Guid andere) => Paar(eine, andere) == (BuchungId, AndereBuchungId);
}
