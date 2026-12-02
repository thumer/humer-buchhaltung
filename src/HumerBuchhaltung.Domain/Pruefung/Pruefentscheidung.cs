using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Mandanten;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Pruefung;

/// <summary>
/// A person's decision on a Prüfhinweis: „bewusst so, weil …“. Stored under the key of the hint
/// (<see cref="Pruefhinweis.Schluessel"/>), so that the next run does not report it again, together with the stand of the
/// records it was taken on (<see cref="Pruefhinweis.Stand"/>): once they change, it no longer holds, and the hint is reported
/// again as changed since the decision. Deciding the same hint again replaces the reason; taking it back removes the decision
/// (the change log keeps it).
/// </summary>
public sealed class Pruefentscheidung : IBuchhaltungsdaten
{
    public const int RegelMaxLength = 60;
    public const int StandLength = 16;
    public const int BegruendungMaxLength = 1000;

    private Pruefentscheidung()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public string Schluessel { get; private set; } = string.Empty;

    /// <summary>The code of the rule, for reading the change log and the list of decisions.</summary>
    public string Regel { get; private set; } = string.Empty;

    /// <summary>Why it is right as it is, in the person's words.</summary>
    public string Begruendung { get; private set; } = string.Empty;

    /// <summary>The stand of the hint the decision was taken on.</summary>
    public string Stand { get; private set; } = string.Empty;

    public Guid EntschiedenVon { get; private set; }

    public DateTimeOffset EntschiedenAm { get; private set; }

    /// <summary>Grows with every change; a change based on an older version is refused.</summary>
    public int Version { get; private set; }

    public string DisplayLabel => $"Prüfhinweis {Regel}";

    public static IReadOnlyList<FieldError> Validate(string? begruendung) =>
        new Checker().Required("begruendung", begruendung, BegruendungMaxLength).Errors;

    public static Pruefentscheidung Create(Guid id, Guid mandantId, Pruefhinweis hinweis, string begruendung, Confirmation confirmation)
    {
        ArgumentNullException.ThrowIfNull(hinweis);
        if (id == Guid.Empty || mandantId == Guid.Empty)
        {
            throw new ArgumentException("A decision needs its ID and its Mandant.", nameof(id));
        }

        var entscheidung = new Pruefentscheidung { Id = id, MandantId = mandantId, Schluessel = hinweis.Schluessel };
        entscheidung.Apply(hinweis, begruendung, confirmation);
        return entscheidung;
    }

    /// <summary>Decides the same hint again, on its current stand, with a new reason.</summary>
    public void Erneuern(Pruefhinweis hinweis, string begruendung, Confirmation confirmation)
    {
        ArgumentNullException.ThrowIfNull(hinweis);
        if (hinweis.Schluessel != Schluessel)
        {
            throw new ArgumentException("A decision belongs to one hint.", nameof(hinweis));
        }

        Apply(hinweis, begruendung, confirmation);
        Version++;
    }

    /// <summary>Whether the decision still holds for the hint as found now: same key, nothing changed since.</summary>
    public bool Gilt(Pruefhinweis hinweis)
    {
        ArgumentNullException.ThrowIfNull(hinweis);
        return hinweis.Schluessel == Schluessel && hinweis.Stand == Stand;
    }

    private void Apply(Pruefhinweis hinweis, string begruendung, Confirmation confirmation)
    {
        if (Validate(begruendung).Count > 0 || hinweis.Regel.Length > RegelMaxLength)
        {
            throw new ArgumentException("The decision is not valid; check the reason with Validate first.", nameof(begruendung));
        }

        if (confirmation.UserId == Guid.Empty)
        {
            throw new ArgumentException("A decision names the person who took it.", nameof(confirmation));
        }

        Regel = hinweis.Regel;
        Begruendung = Checker.Clean(begruendung)!;
        Stand = hinweis.Stand;
        EntschiedenVon = confirmation.UserId;
        EntschiedenAm = confirmation.At;
    }
}

/// <summary>
/// The last Prüflauf of a scope (a year, or a Voranmeldungszeitraum): when, by whom and what it found. One per scope and
/// Mandant, overwritten by the next run; the hints themselves are calculated anew each time and never stored.
/// </summary>
public sealed class Prueflauf : IMandantOwned
{
    public const int UmfangMaxLength = 10;

    private Prueflauf()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    /// <summary>„2026“ or „2026-Q3“ (<see cref="PruefUmfang.Kennung"/>).</summary>
    public string Umfang { get; private set; } = string.Empty;

    public DateTimeOffset GelaufenAm { get; private set; }

    /// <summary>The person who ran it; null for the system.</summary>
    public Guid? GelaufenVon { get; private set; }

    public int Fehler { get; private set; }

    public int BitteAnsehen { get; private set; }

    public int Hinweise { get; private set; }

    public int Entschieden { get; private set; }

    /// <summary>Open conjectures of the review by the language model, counted apart.</summary>
    public int Vermutungen { get; private set; }

    public PruefZahlen Zahlen => new(Fehler, BitteAnsehen, Hinweise, Entschieden, Vermutungen);

    public static Prueflauf Create(Guid id, Guid mandantId, string umfang)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(umfang);
        if (id == Guid.Empty || mandantId == Guid.Empty || umfang.Length > UmfangMaxLength)
        {
            throw new ArgumentException("A run needs its ID, its Mandant and its scope.", nameof(id));
        }

        return new Prueflauf { Id = id, MandantId = mandantId, Umfang = umfang };
    }

    public void Erfassen(DateTimeOffset am, Guid? von, PruefZahlen zahlen)
    {
        ArgumentNullException.ThrowIfNull(zahlen);
        GelaufenAm = am;
        GelaufenVon = von;
        (Fehler, BitteAnsehen, Hinweise, Entschieden, Vermutungen) = (zahlen.Fehler, zahlen.BitteAnsehen, zahlen.Hinweise, zahlen.Entschieden, zahlen.Vermutungen);
    }
}
