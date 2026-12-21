using HumerBuchhaltung.Domain.Mandanten;

namespace HumerBuchhaltung.Domain.Postfach;

/// <summary>
/// The folder of a connected mailbox whose mails belong to one Mandant, assigned by an administrator. A folder belongs to
/// one Mandant at a time: what arrives in it becomes a Beleg of that Mandant and of no other.
/// </summary>
/// <remarks>
/// Releasing a folder keeps the row, because the mails fetched from it refer to it; assigning the same folder to the same
/// Mandant again continues that row, so nothing is fetched twice.
/// </remarks>
public sealed class PostfachOrdner : IMandantOwned
{
    public const int OrdnerKennungMaxLength = 400;
    public const int PfadMaxLength = 400;

    private PostfachOrdner()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public Guid VerbindungId { get; private set; }

    /// <summary>The folder as the provider identifies it (stable when it is renamed or moved).</summary>
    public string OrdnerKennung { get; private set; } = string.Empty;

    /// <summary>„Posteingang/Belege“, as it read when it was assigned or last listed; only shown.</summary>
    public string Pfad { get; private set; } = string.Empty;

    /// <summary>Mails received from this day on are fetched; older ones stay where they are.</summary>
    public DateOnly AbholenAb { get; private set; }

    public DateTimeOffset ZugeordnetAm { get; private set; }

    public Guid ZugeordnetVon { get; private set; }

    /// <summary>Set while the folder is released: nothing is fetched from it.</summary>
    public DateTimeOffset? GeloestAm { get; private set; }

    /// <summary>When the folder was last read to its end without an error.</summary>
    public DateTimeOffset? LetzterAbrufAm { get; private set; }

    /// <summary>The short code of the last error for this folder (for example that it no longer exists); null after a success.</summary>
    public string? LetzterFehler { get; private set; }

    public bool Aktiv => GeloestAm is null;

    public string DisplayLabel => Pfad;

    public static PostfachOrdner Create(Guid id, Guid mandantId, Guid verbindungId, string ordnerKennung, string pfad, DateOnly abholenAb, DateTimeOffset now, Guid zugeordnetVon)
    {
        if (id == Guid.Empty || mandantId == Guid.Empty || verbindungId == Guid.Empty)
        {
            throw new ArgumentException("A folder needs its ID, its Mandant and its connection.", nameof(id));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(ordnerKennung);
        if (ordnerKennung.Length > OrdnerKennungMaxLength)
        {
            throw new ArgumentException("The folder is not valid.", nameof(ordnerKennung));
        }

        var ordner = new PostfachOrdner { Id = id, MandantId = mandantId, VerbindungId = verbindungId, OrdnerKennung = ordnerKennung };
        ordner.Zuordnen(pfad, abholenAb, now, zugeordnetVon);
        return ordner;
    }

    /// <summary>Assigns the folder (again) or changes from which day on it is read.</summary>
    public void Zuordnen(string pfad, DateOnly abholenAb, DateTimeOffset now, Guid zugeordnetVon)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pfad);
        if (zugeordnetVon == Guid.Empty)
        {
            throw new ArgumentException("Assigning needs the administrator who does it.", nameof(zugeordnetVon));
        }

        Pfad = pfad.Trim().Length <= PfadMaxLength ? pfad.Trim() : pfad.Trim()[..PfadMaxLength];
        AbholenAb = abholenAb;
        ZugeordnetAm = now;
        ZugeordnetVon = zugeordnetVon;
        GeloestAm = null;
        LetzterFehler = null;
    }

    public void Loesen(DateTimeOffset now) => GeloestAm ??= now;

    public void Abgerufen(DateTimeOffset now)
    {
        LetzterAbrufAm = now;
        LetzterFehler = null;
    }

    public void Fehler(string code)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        LetzterFehler = code.Trim().Length <= PostfachVerbindung.FehlerMaxLength ? code.Trim() : code.Trim()[..PostfachVerbindung.FehlerMaxLength];
    }
}
