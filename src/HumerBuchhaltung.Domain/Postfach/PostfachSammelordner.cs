namespace HumerBuchhaltung.Domain.Postfach;

/// <summary>
/// A folder of a connected mailbox that several Mandanten share – typically the inbox of a mailbox nobody sorts. Which
/// Mandant a Beleg in it belongs to is decided per attachment: by the language model where the document itself confirms
/// it, otherwise by a person.
/// </summary>
/// <remarks>
/// It belongs to no Mandant. What it brings in belongs to one from the moment it is stored; what waits for a person
/// (<see cref="PostfachZuordnung"/>) is shown only to someone assigned to every Mandant of the folder.
/// </remarks>
public sealed class PostfachSammelordner
{
    private readonly List<PostfachSammelordnerMandant> _mandanten = [];

    private PostfachSammelordner()
    {
    }

    public Guid Id { get; private set; }

    public Guid VerbindungId { get; private set; }

    /// <summary>The folder as the provider identifies it.</summary>
    public string OrdnerKennung { get; private set; } = string.Empty;

    /// <summary>The path to show, as read from the mailbox when it was chosen.</summary>
    public string Pfad { get; private set; } = string.Empty;

    /// <summary>Mails received from this day on are looked at.</summary>
    public DateOnly AbholenAb { get; private set; }

    public DateTimeOffset EingerichtetAm { get; private set; }

    public Guid EingerichtetVon { get; private set; }

    /// <summary>Set once an administrator released it; nothing is read from it any more.</summary>
    public DateTimeOffset? GeloestAm { get; private set; }

    public DateTimeOffset? LetzterAbrufAm { get; private set; }

    public string? LetzterFehler { get; private set; }

    public bool Aktiv => GeloestAm is null;

    /// <summary>The Mandanten a Beleg of this folder can belong to, in the order the administrator chose them.</summary>
    public IReadOnlyList<PostfachSammelordnerMandant> Mandanten => _mandanten;

    public static PostfachSammelordner Create(Guid id, Guid verbindungId, string ordnerKennung, string pfad, DateOnly abholenAb, IReadOnlyList<Guid> mandantIds, DateTimeOffset now, Guid eingerichtetVon)
    {
        if (id == Guid.Empty || verbindungId == Guid.Empty)
        {
            throw new ArgumentException("A shared folder needs its ID and its connection.", nameof(id));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(ordnerKennung);
        if (ordnerKennung.Length > PostfachOrdner.OrdnerKennungMaxLength)
        {
            throw new ArgumentException("The folder is not valid.", nameof(ordnerKennung));
        }

        var ordner = new PostfachSammelordner { Id = id, VerbindungId = verbindungId, OrdnerKennung = ordnerKennung };
        ordner.Einrichten(pfad, abholenAb, mandantIds, now, eingerichtetVon);
        return ordner;
    }

    /// <summary>Sets the folder up (again) or changes its Mandanten or the day from which it is read.</summary>
    public void Einrichten(string pfad, DateOnly abholenAb, IReadOnlyList<Guid> mandantIds, DateTimeOffset now, Guid eingerichtetVon)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pfad);
        ArgumentNullException.ThrowIfNull(mandantIds);
        if (eingerichtetVon == Guid.Empty)
        {
            throw new ArgumentException("Setting a shared folder up needs the administrator who does it.", nameof(eingerichtetVon));
        }

        var gewaehlt = mandantIds.Distinct().ToList();
        if (gewaehlt.Count == 0 || gewaehlt.Contains(Guid.Empty))
        {
            throw new ArgumentException("A shared folder needs at least one Mandant.", nameof(mandantIds));
        }

        Pfad = pfad.Trim().Length <= PostfachOrdner.PfadMaxLength ? pfad.Trim() : pfad.Trim()[..PostfachOrdner.PfadMaxLength];
        AbholenAb = abholenAb;
        EingerichtetAm = now;
        EingerichtetVon = eingerichtetVon;
        GeloestAm = null;
        LetzterFehler = null;

        _mandanten.RemoveAll(mandant => !gewaehlt.Contains(mandant.MandantId));
        foreach (var mandantId in gewaehlt.Where(mandantId => _mandanten.TrueForAll(mandant => mandant.MandantId != mandantId)))
        {
            _mandanten.Add(new PostfachSammelordnerMandant(Id, mandantId));
        }

        for (var index = 0; index < gewaehlt.Count; index++)
        {
            _mandanten.Single(mandant => mandant.MandantId == gewaehlt[index]).Reihen(index + 1);
        }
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

/// <summary>One Mandant a Beleg of a shared folder can belong to.</summary>
public sealed class PostfachSammelordnerMandant
{
    private PostfachSammelordnerMandant()
    {
    }

    internal PostfachSammelordnerMandant(Guid sammelordnerId, Guid mandantId)
    {
        SammelordnerId = sammelordnerId;
        MandantId = mandantId;
    }

    public Guid SammelordnerId { get; private set; }

    public Guid MandantId { get; private set; }

    /// <summary>The position in the administrator's order, from 1. The first Mandant carries the use of the language model for the folder.</summary>
    public int Reihenfolge { get; private set; }

    internal void Reihen(int reihenfolge) => Reihenfolge = reihenfolge;
}
