using HumerBuchhaltung.Domain.Buchhaltung;

namespace HumerBuchhaltung.Domain.Pruefung;

/// <summary>What the language model may suspect about Buchungen in a review: a fixed list, never a free kind.</summary>
public enum PruefVermutungArt
{
    UngewoehnlicherBetrag,
    UnpassendeKategorie,
    TextPasstNichtZumPartner,
    VermutlichPrivat,
    VermutlichAnlage,
    FehlendeGegenbuchung,
    Sonstiges,
}

/// <summary>
/// One conjecture of a review as the server took it over: its kind, how urgent (a plain hint or „bitte ansehen“, never an
/// error), the short reason in the model's words (shortened), the Buchungen it is about (only ones that were sent), and their
/// <see cref="Stand"/> at the review (<see cref="PruefDurchsichtRegeln.Stand"/>): once one of them changes, the conjecture is
/// about books that are no more and counts no longer. Null in results stored before the stand was kept: those count as they are.
/// </summary>
public sealed record PruefVermutung(PruefVermutungArt Art, PruefSchwere Schwere, string Begruendung, IReadOnlyList<Guid> Buchungen, string? Stand = null);

/// <summary>
/// The last review of a scope (a year or a Voranmeldungszeitraum) by the language model: when and by whom it was asked for, the
/// stand of the Buchungen it saw, how many of them were sent, and the conjectures it left (<see cref="Ergebnis"/>, JSON written
/// and read by the application). One per scope and Mandant, replaced by the next review. Nothing in it changes a Buchung; the
/// conjectures become Prüfhinweise of the source <see cref="PruefQuelle.Assistent"/> while the Buchungen still exist.
/// </summary>
public sealed class PruefDurchsicht : IBuchhaltungsdaten
{
    public const int DatenStandLength = 16;

    private PruefDurchsicht()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    /// <summary>„2026“ or „2026-Q3“ (<see cref="PruefUmfang.Kennung"/>).</summary>
    public string Umfang { get; private set; } = string.Empty;

    public DateTimeOffset DurchgesehenAm { get; private set; }

    public Guid DurchgesehenVon { get; private set; }

    /// <summary>The fingerprint of every Buchung of the scope at the time (<see cref="PruefDurchsichtRegeln.DatenStand"/>).</summary>
    public string DatenStand { get; private set; } = string.Empty;

    /// <summary>How many Buchungen were sent; fewer than <see cref="Gesamt"/> when the scope was too large for one review.</summary>
    public int Durchgesehen { get; private set; }

    public int Gesamt { get; private set; }

    /// <summary>How many conjectures it left.</summary>
    public int Anzahl { get; private set; }

    /// <summary>The conjectures as JSON; the application writes and reads it, the change log leaves it out.</summary>
    public string Ergebnis { get; private set; } = "[]";

    public int Version { get; private set; }

    public string DisplayLabel => $"KI-Durchsicht {Umfang}";

    public static PruefDurchsicht Create(Guid id, Guid mandantId, string umfang)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(umfang);
        if (id == Guid.Empty || mandantId == Guid.Empty || umfang.Length > Prueflauf.UmfangMaxLength)
        {
            throw new ArgumentException("A review needs its ID, its Mandant and its scope.", nameof(id));
        }

        return new PruefDurchsicht { Id = id, MandantId = mandantId, Umfang = umfang };
    }

    /// <summary>Takes over the result of a review that answered; an earlier result of the scope is replaced.</summary>
    public void Erfassen(Confirmation wer, string datenStand, int durchgesehen, int gesamt, int anzahl, string ergebnis)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ergebnis);
        if (wer.UserId == Guid.Empty)
        {
            throw new ArgumentException("A review names the person who asked for it.", nameof(wer));
        }

        if (datenStand?.Length != DatenStandLength || durchgesehen < 0 || gesamt < durchgesehen || anzahl < 0)
        {
            throw new ArgumentException("The figures of a review do not fit together.", nameof(datenStand));
        }

        DurchgesehenAm = wer.At;
        DurchgesehenVon = wer.UserId;
        DatenStand = datenStand;
        Durchgesehen = durchgesehen;
        Gesamt = gesamt;
        Anzahl = anzahl;
        Ergebnis = ergebnis;
        Version++;
    }
}
