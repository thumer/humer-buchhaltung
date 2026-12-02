using HumerBuchhaltung.Domain.Buchhaltung;

namespace HumerBuchhaltung.Domain.Assistent;

/// <summary>
/// A named conversation with the Assistent in one Mandant. Every person of the Mandant sees every thread and can continue
/// it; who wrote what stands at each message. A thread is renamed and archived, never deleted.
/// </summary>
/// <remarks>
/// <para>
/// One answer at a time per thread: while the Assistent answers, <see cref="LaeuftSeit"/> is set and a second question to
/// the same thread is refused with a calm sentence. The mark is kept in the database, so it holds for every instance of
/// the application; one older than the longest run (a process that ended in the middle) counts as free.
/// <see cref="LaufSchritt"/> is what the Assistent is doing right now in plain words, for the page of everyone who looks.
/// </para>
/// <para>
/// The change log records the title and the archiving. The run marks and the time of the last activity change with every
/// question and are no change by a person.
/// </para>
/// </remarks>
public sealed class AssistentThread : IBuchhaltungsdaten
{
    public const int TitelMaxLength = 120;

    public const int SchrittMaxLength = 120;

    private AssistentThread()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public string Titel { get; private set; } = string.Empty;

    public Guid AngelegtVon { get; private set; }

    public DateTimeOffset AngelegtAm { get; private set; }

    /// <summary>The last question or answer; the list of threads is ordered by it.</summary>
    public DateTimeOffset ZuletztAktivAm { get; private set; }

    public DateTimeOffset? ArchiviertAm { get; private set; }

    /// <summary>Since when the Assistent answers in this thread; null while nobody waits for an answer.</summary>
    public DateTimeOffset? LaeuftSeit { get; private set; }

    /// <summary>Who asked the question that is being answered.</summary>
    public Guid? LaeuftFuer { get; private set; }

    /// <summary>What the Assistent does right now, in plain words („sieht Buchungen an“).</summary>
    public string? LaufSchritt { get; private set; }

    /// <summary>
    /// The Prüfhinweis the thread was opened to clarify („Im Assistenten klären“): its key, and the year and period of the
    /// Prüfung it was found in (null: the year). Set once, when the thread is opened; the decision stays on the page of the
    /// Prüfung.
    /// </summary>
    public string? PruefhinweisSchluessel { get; private set; }

    public int? PruefhinweisJahr { get; private set; }

    public string? PruefhinweisZeitraum { get; private set; }

    public int Version { get; private set; }

    public string DisplayLabel => $"Assistent: {Titel}";

    public static AssistentThread Create(Guid id, Guid mandantId, string titel, Guid angelegtVon, DateTimeOffset am)
    {
        if (id == Guid.Empty || mandantId == Guid.Empty || angelegtVon == Guid.Empty)
        {
            throw new ArgumentException("A thread needs its ID, Mandant and the person who opened it.");
        }

        var thread = new AssistentThread { Id = id, MandantId = mandantId, AngelegtVon = angelegtVon, AngelegtAm = am, ZuletztAktivAm = am, Version = 1 };
        thread.Rename(titel);
        return thread;
    }

    /// <summary>Names the Prüfhinweis the thread is about. The caller has checked the year and the period.</summary>
    public void ZuPruefhinweis(int jahr, string? zeitraum, string schluessel)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schluessel);
        if (schluessel.Length > Pruefung.Pruefhinweis.SchluesselMaxLength || zeitraum?.Length > Pruefung.Prueflauf.UmfangMaxLength || PruefhinweisSchluessel is not null)
        {
            throw new ArgumentException("A thread refers to one Prüfhinweis, named by its key once.", nameof(schluessel));
        }

        PruefhinweisSchluessel = schluessel;
        PruefhinweisJahr = jahr;
        PruefhinweisZeitraum = zeitraum;
    }

    /// <summary>A title is trimmed and kept to <see cref="TitelMaxLength"/>; an empty one is refused.</summary>
    public void Rename(string titel)
    {
        var text = (titel ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            throw new ArgumentException("A thread needs a title.", nameof(titel));
        }

        Titel = text.Length > TitelMaxLength ? text[..TitelMaxLength] : text;
        Version++;
    }

    public void Archivieren(DateTimeOffset am)
    {
        ArchiviertAm ??= am;
        Version++;
    }

    public void Zurueckholen()
    {
        ArchiviertAm = null;
        Version++;
    }

    /// <summary>Whether an answer is running now; a mark older than <paramref name="laengsterLauf"/> is left over and counts as free.</summary>
    public bool Laeuft(DateTimeOffset jetzt, TimeSpan laengsterLauf) => LaeuftSeit is { } seit && jetzt - seit < laengsterLauf;

    /// <summary>Marks the start of an answer. The caller has checked <see cref="Laeuft"/>; the version guards against two at once.</summary>
    public void Starten(Guid fuer, DateTimeOffset jetzt, string schritt)
    {
        LaeuftSeit = jetzt;
        LaeuftFuer = fuer;
        Schritt(schritt);
        ZuletztAktivAm = jetzt;
        Version++;
    }

    public void Schritt(string schritt) =>
        LaufSchritt = schritt.Length > SchrittMaxLength ? schritt[..SchrittMaxLength] : schritt;

    public void Beenden(DateTimeOffset jetzt)
    {
        LaeuftSeit = null;
        LaeuftFuer = null;
        LaufSchritt = null;
        ZuletztAktivAm = jetzt;
    }
}
