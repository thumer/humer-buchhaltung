using HumerBuchhaltung.Domain.Mandanten;

namespace HumerBuchhaltung.Domain.Postfach;

/// <summary>
/// One attachment of a fetched mail and what became of it: stored as a Beleg, a Beleg already, or not taken over and why.
/// What was not taken over stays listed until a person ticks the mail off.
/// </summary>
/// <remarks>
/// <see cref="BelegId"/> names the Beleg without a reference the database enforces: the Beleg can be deleted for good or
/// moved to another Mandant, the row stays as the record of what was fetched.
/// </remarks>
public sealed class PostfachAnhang : IMandantOwned
{
    public const int AnhangKennungMaxLength = 1000;
    public const int DateinameMaxLength = 255;

    /// <summary>How often the recognition is tried for a fetched Beleg before a person has to start it.</summary>
    public const int ErkennungMaxVersuche = 3;

    private PostfachAnhang()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public Guid NachrichtId { get; private set; }

    /// <summary>The position within the mail, from 1.</summary>
    public int Nr { get; private set; }

    /// <summary>The attachment as the provider identifies it within its mail; needed to fetch it again.</summary>
    public string AnhangKennung { get; private set; } = string.Empty;

    /// <summary>As named in the mail; only shown, never used to decide anything.</summary>
    public string? Dateiname { get; private set; }

    /// <summary>In bytes, as the mailbox states it.</summary>
    public long Groesse { get; private set; }

    public PostfachAnhangErgebnis Ergebnis { get; private set; }

    /// <summary>What the pre-check took it for; null when it was not asked.</summary>
    public PostfachBelegArt? Art { get; private set; }

    /// <summary>The Beleg it became, or the Beleg that holds the same file already.</summary>
    public Guid? BelegId { get; private set; }

    public PostfachErkennung Erkennung { get; private set; }

    public int ErkennungVersuche { get; private set; }

    /// <summary>How it came to this Mandant: by its folder, by the language model, or by a person.</summary>
    public PostfachZuordnungsart Zuordnung { get; private set; }

    /// <summary>
    /// Another Mandant the language model takes the document for, confirmed by its text. Only a hint: the folder decided,
    /// nothing is moved by itself. Null once a person moved the Beleg or said it is right here.
    /// </summary>
    public Guid? HinweisMandantId { get; private set; }

    public static PostfachAnhang Create(Guid id, Guid mandantId, Guid nachrichtId, int nr, string anhangKennung, string? dateiname, long groesse, PostfachAnhangErgebnis ergebnis, PostfachBelegArt? art = null, Guid? belegId = null, PostfachZuordnungsart zuordnung = PostfachZuordnungsart.Ordner)
    {
        if (id == Guid.Empty || mandantId == Guid.Empty || nachrichtId == Guid.Empty)
        {
            throw new ArgumentException("An attachment needs its ID, its Mandant and its mail.", nameof(id));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(anhangKennung);
        if (anhangKennung.Length > AnhangKennungMaxLength || nr < 1 || !Enum.IsDefined(ergebnis))
        {
            throw new ArgumentException("The attachment is not valid.", nameof(anhangKennung));
        }

        var hatBeleg = ergebnis is PostfachAnhangErgebnis.Uebernommen or PostfachAnhangErgebnis.SchonVorhanden;
        if (hatBeleg != (belegId is not null && belegId != Guid.Empty))
        {
            throw new ArgumentException("An attachment names a Beleg exactly when it became one or is one already.", nameof(belegId));
        }

        return new PostfachAnhang
        {
            Id = id,
            MandantId = mandantId,
            NachrichtId = nachrichtId,
            Nr = nr,
            AnhangKennung = anhangKennung,
            Dateiname = Clean(dateiname),
            Groesse = Math.Max(0, groesse),
            Ergebnis = ergebnis,
            Art = art,
            BelegId = hatBeleg ? belegId : null,
            Erkennung = ergebnis == PostfachAnhangErgebnis.Uebernommen ? PostfachErkennung.Ausstehend : PostfachErkennung.Keine,
            Zuordnung = zuordnung,
        };
    }

    /// <summary>A person takes over what the pre-check held back: it is a Beleg now, or was one already.</summary>
    public void Uebernehmen(Guid belegId, bool schonVorhanden)
    {
        if (belegId == Guid.Empty)
        {
            throw new ArgumentException("Taking over needs the Beleg.", nameof(belegId));
        }

        BelegId = belegId;
        Ergebnis = schonVorhanden ? PostfachAnhangErgebnis.SchonVorhanden : PostfachAnhangErgebnis.Uebernommen;
        Erkennung = schonVorhanden ? PostfachErkennung.Keine : PostfachErkennung.Ausstehend;
        ErkennungVersuche = 0;
    }

    /// <summary>The recognition has read the Beleg (or found there is nothing to propose).</summary>
    public void ErkennungErledigt()
    {
        if (Erkennung == PostfachErkennung.Ausstehend)
        {
            Erkennung = PostfachErkennung.Erledigt;
        }
    }

    /// <summary>The recognition gave no result this time; after <see cref="ErkennungMaxVersuche"/> tries it is left to a person.</summary>
    public void ErkennungFehlgeschlagen()
    {
        if (Erkennung != PostfachErkennung.Ausstehend)
        {
            return;
        }

        ErkennungVersuche++;
        if (ErkennungVersuche >= ErkennungMaxVersuche)
        {
            Erkennung = PostfachErkennung.Aufgegeben;
        }
    }

    /// <summary>Nothing is left to read: the Beleg is gone, booked or read already.</summary>
    public void ErkennungEntfaellt()
    {
        if (Erkennung == PostfachErkennung.Ausstehend)
        {
            Erkennung = PostfachErkennung.Keine;
        }
    }

    /// <summary>The language model takes the document for one of another Mandant, and its text confirms that.</summary>
    public void Hinweisen(Guid andererMandantId)
    {
        if (andererMandantId == Guid.Empty || andererMandantId == MandantId)
        {
            throw new ArgumentException("A hint names another Mandant.", nameof(andererMandantId));
        }

        HinweisMandantId = andererMandantId;
    }

    /// <summary>A person said the Beleg is right here.</summary>
    public void HinweisErledigen() => HinweisMandantId = null;

    /// <summary>
    /// A person confirmed the Mandant the language model chose: from now on it counts as chosen by a person, and the Beleg
    /// no longer asks for a look at its firm.
    /// </summary>
    public void ZuordnungBestaetigen()
    {
        if (Zuordnung == PostfachZuordnungsart.Modell)
        {
            Zuordnung = PostfachZuordnungsart.Person;
        }
    }

    /// <summary>A person moved the Beleg to another Mandant; here only the record of the fetch stays.</summary>
    public void Verschieben()
    {
        Ergebnis = PostfachAnhangErgebnis.Verschoben;
        HinweisMandantId = null;
        BelegId = null;
        Erkennung = PostfachErkennung.Keine;
    }

    /// <summary>One line without control characters or path, cut to its length; null when nothing is left.</summary>
    private static string? Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var line = string.Concat(value.Select(character => char.IsControl(character) ? ' ' : character)).Trim();
        var name = line[(line.LastIndexOfAny(['/', '\\']) + 1)..].Trim();
        return name.Length == 0 ? null : name.Length <= DateinameMaxLength ? name : name[..DateinameMaxLength];
    }
}
