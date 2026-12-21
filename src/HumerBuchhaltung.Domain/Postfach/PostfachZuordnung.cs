namespace HumerBuchhaltung.Domain.Postfach;

/// <summary>
/// An attachment of a shared folder that looks like a Beleg but whose Mandant the application could not tell: it waits
/// until a person chooses the Mandant or finds it is no Beleg.
/// </summary>
/// <remarks>
/// It belongs to no Mandant yet, and its file is not stored: it is fetched from the mailbox when a person looks at it or
/// assigns it. Sender, subject and file name are kept only while it waits; the decision removes them from this row (in
/// the chosen Mandant they stand with the Beleg).
/// </remarks>
public sealed class PostfachZuordnung
{
    private PostfachZuordnung()
    {
    }

    public Guid Id { get; private set; }

    public Guid SammelordnerId { get; private set; }

    public string NachrichtKennung { get; private set; } = string.Empty;

    public string AnhangKennung { get; private set; } = string.Empty;

    public DateTimeOffset EmpfangenAm { get; private set; }

    public string? Absender { get; private set; }

    public string? Betreff { get; private set; }

    public string? Dateiname { get; private set; }

    /// <summary>In bytes, as the mailbox states it.</summary>
    public long Groesse { get; private set; }

    /// <summary>What the language model took it for; null when it could not be asked about the text (a photo, a scan).</summary>
    public PostfachBelegArt? Art { get; private set; }

    /// <summary>The Mandant the language model named without the document confirming it; a suggestion for the person.</summary>
    public Guid? VorschlagMandantId { get; private set; }

    public DateTimeOffset ErfasstAm { get; private set; }

    public PostfachZuordnungStand Stand { get; private set; }

    /// <summary>The Mandant a person chose.</summary>
    public Guid? MandantId { get; private set; }

    public DateTimeOffset? EntschiedenAm { get; private set; }

    public Guid? EntschiedenVon { get; private set; }

    public bool Offen => Stand == PostfachZuordnungStand.Offen;

    public static PostfachZuordnung Create(
        Guid id,
        Guid sammelordnerId,
        string nachrichtKennung,
        string anhangKennung,
        DateTimeOffset empfangenAm,
        string? absender,
        string? betreff,
        string? dateiname,
        long groesse,
        PostfachBelegArt? art,
        Guid? vorschlagMandantId,
        DateTimeOffset now)
    {
        if (id == Guid.Empty || sammelordnerId == Guid.Empty)
        {
            throw new ArgumentException("An attachment to assign needs its ID and its folder.", nameof(id));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(nachrichtKennung);
        ArgumentException.ThrowIfNullOrWhiteSpace(anhangKennung);
        if (nachrichtKennung.Length > PostfachNachricht.NachrichtKennungMaxLength || anhangKennung.Length > PostfachAnhang.AnhangKennungMaxLength)
        {
            throw new ArgumentException("The attachment is not valid.", nameof(anhangKennung));
        }

        return new PostfachZuordnung
        {
            Id = id,
            SammelordnerId = sammelordnerId,
            NachrichtKennung = nachrichtKennung,
            AnhangKennung = anhangKennung,
            EmpfangenAm = empfangenAm,
            Absender = Clean(absender, PostfachNachricht.AbsenderMaxLength),
            Betreff = Clean(betreff, PostfachNachricht.BetreffMaxLength),
            Dateiname = Clean(dateiname, PostfachAnhang.DateinameMaxLength),
            Groesse = Math.Max(0, groesse),
            Art = art,
            VorschlagMandantId = vorschlagMandantId == Guid.Empty ? null : vorschlagMandantId,
            ErfasstAm = now,
            Stand = PostfachZuordnungStand.Offen,
        };
    }

    /// <summary>A person chose the Mandant; the Beleg is stored there.</summary>
    public void Zuordnen(Guid mandantId, DateTimeOffset now, Guid von)
    {
        if (mandantId == Guid.Empty)
        {
            throw new ArgumentException("Assigning needs the Mandant.", nameof(mandantId));
        }

        Entscheiden(PostfachZuordnungStand.Zugeordnet, now, von);
        MandantId = mandantId;
    }

    /// <summary>A person found it is no Beleg.</summary>
    public void Verwerfen(DateTimeOffset now, Guid von) => Entscheiden(PostfachZuordnungStand.Verworfen, now, von);

    private void Entscheiden(PostfachZuordnungStand stand, DateTimeOffset now, Guid von)
    {
        if (von == Guid.Empty)
        {
            throw new ArgumentException("A decision needs the person who takes it.", nameof(von));
        }

        if (!Offen)
        {
            throw new InvalidOperationException("The attachment is decided already.");
        }

        Stand = stand;
        EntschiedenAm = now;
        EntschiedenVon = von;

        // What waited here belonged to no Mandant; after the decision nothing of the mail stays outside one.
        Absender = null;
        Betreff = null;
        Dateiname = null;
    }

    /// <summary>One line without control characters, cut to its length; null when nothing is left.</summary>
    private static string? Clean(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var line = string.Concat(value.Select(character => char.IsControl(character) ? ' ' : character)).Trim();
        return line.Length == 0 ? null : line.Length <= maxLength ? line : line[..maxLength];
    }
}
