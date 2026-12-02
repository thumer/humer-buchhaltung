using HumerBuchhaltung.Domain.Buchhaltung;

namespace HumerBuchhaltung.Domain.Assistent;

/// <summary>What a card of the Assistent proposes.</summary>
public enum AssistentKartenArt
{
    /// <summary>A new Buchung; taken over, it goes into the Eingang as a Vorschlag and is confirmed there.</summary>
    BuchungAnlegen,

    /// <summary>Another Kategorie for a Position of an existing Buchung; taken over, the Buchung is changed.</summary>
    KategorieAendern,
}

/// <summary>Where a card stands.</summary>
public enum AssistentKartenStand
{
    Offen,
    Uebernommen,
    Verworfen,

    /// <summary>It could no longer be done: the Buchung was changed, reported or is gone; <see cref="AssistentKarte.Grund"/> says why.</summary>
    NichtMehrMoeglich,
}

/// <summary>
/// A change the Assistent proposes in an answer. The Assistent never changes anything itself: only a person who takes the
/// card over lets it happen, through the same services and checks as by hand. The card keeps who did it and when.
/// </summary>
/// <remarks>
/// <see cref="Daten"/> is the proposal as JSON, written and read only by the application. For a change of a Buchung,
/// <see cref="BuchungId"/> and <see cref="BuchungVersion"/> name the Buchung as it was read; a newer version refuses the
/// card. <see cref="ErgebnisId"/> is what taking it over produced (the Vorschlag, or the Buchung); like the Vorschlag of a
/// recognition it is no reference the database enforces.
/// </remarks>
public sealed class AssistentKarte : IBuchhaltungsdaten
{
    public const int TitelMaxLength = 200;

    public const int GrundMaxLength = 300;

    private AssistentKarte()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public Guid ThreadId { get; private set; }

    public Guid NachrichtId { get; private set; }

    public AssistentKartenArt Art { get; private set; }

    public AssistentKartenStand Stand { get; private set; }

    /// <summary>What the card proposes in a few words, for the change log („Kategorie ändern: RE-1 → Wartung“).</summary>
    public string Titel { get; private set; } = string.Empty;

    public string Daten { get; private set; } = "{}";

    public Guid? BuchungId { get; private set; }

    public int? BuchungVersion { get; private set; }

    public Guid? ErgebnisId { get; private set; }

    public Guid? ErledigtVon { get; private set; }

    public DateTimeOffset? ErledigtAm { get; private set; }

    public string? Grund { get; private set; }

    public int Version { get; private set; }

    public string DisplayLabel => Titel;

    public static AssistentKarte Create(
        Guid id,
        Guid mandantId,
        Guid threadId,
        Guid nachrichtId,
        AssistentKartenArt art,
        string titel,
        string daten,
        Guid? buchungId,
        int? buchungVersion)
    {
        if (id == Guid.Empty || mandantId == Guid.Empty || threadId == Guid.Empty || nachrichtId == Guid.Empty)
        {
            throw new ArgumentException("A card needs its ID, Mandant, thread and message.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(titel);
        ArgumentException.ThrowIfNullOrWhiteSpace(daten);
        if (art == AssistentKartenArt.KategorieAendern && (buchungId is null || buchungVersion is null))
        {
            throw new ArgumentException("A change of a Kategorie names the Buchung and the version read.");
        }

        return new AssistentKarte
        {
            Id = id,
            MandantId = mandantId,
            ThreadId = threadId,
            NachrichtId = nachrichtId,
            Art = art,
            Stand = AssistentKartenStand.Offen,
            Titel = titel.Length > TitelMaxLength ? titel[..TitelMaxLength] : titel,
            Daten = daten,
            BuchungId = buchungId,
            BuchungVersion = buchungVersion,
            Version = 1,
        };
    }

    public bool IstOffen => Stand == AssistentKartenStand.Offen;

    public void Uebernehmen(Guid von, DateTimeOffset am, Guid ergebnisId) => Erledigen(AssistentKartenStand.Uebernommen, von, am, null, ergebnisId);

    public void Verwerfen(Guid von, DateTimeOffset am) => Erledigen(AssistentKartenStand.Verworfen, von, am, null, null);

    public void NichtMehrMoeglich(Guid von, DateTimeOffset am, string grund) => Erledigen(AssistentKartenStand.NichtMehrMoeglich, von, am, grund, null);

    private void Erledigen(AssistentKartenStand stand, Guid von, DateTimeOffset am, string? grund, Guid? ergebnisId)
    {
        if (!IstOffen)
        {
            throw new InvalidOperationException("Only an open card is taken over, discarded or closed.");
        }

        Stand = stand;
        ErledigtVon = von;
        ErledigtAm = am;
        Grund = grund is { Length: > GrundMaxLength } ? grund[..GrundMaxLength] : grund;
        ErgebnisId = ergebnisId;
        Version++;
    }
}
