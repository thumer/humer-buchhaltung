namespace HumerBuchhaltung.Domain.Postfach;

/// <summary>
/// A mailbox the application may read, connected by an administrator with the consent of its owner. Belongs to no Mandant:
/// one mailbox can hold a folder for each of several Mandanten (<see cref="PostfachOrdner"/>).
/// </summary>
/// <remarks>
/// The token that gives the access is never here; it lies in the secret store under a name derived from <see cref="Id"/>.
/// A connection is never deleted: disconnecting keeps the row (and what was fetched through it) and removes the token;
/// connecting the same account again continues the same row.
/// </remarks>
public sealed class PostfachVerbindung
{
    public const int KontoMaxLength = 320;
    public const int KontoKennungMaxLength = 200;
    public const int FehlerMaxLength = 100;

    private PostfachVerbindung()
    {
    }

    public Guid Id { get; private set; }

    public PostfachAnbieter Anbieter { get; private set; }

    /// <summary>The account as the provider identifies it, stable when the address changes.</summary>
    public string KontoKennung { get; private set; } = string.Empty;

    /// <summary>The address of the mailbox, shown to tell connections apart.</summary>
    public string Konto { get; private set; } = string.Empty;

    public PostfachStand Stand { get; private set; }

    public DateTimeOffset VerbundenAm { get; private set; }

    /// <summary>The administrator who connected it (last).</summary>
    public Guid VerbundenVon { get; private set; }

    public DateTimeOffset? GetrenntAm { get; private set; }

    /// <summary>When the mailbox last answered a request of the application.</summary>
    public DateTimeOffset? LetzterErfolgAm { get; private set; }

    /// <summary>The short code of the last error (of the provider or the application), never a message; null after a success.</summary>
    public string? LetzterFehler { get; private set; }

    public DateTimeOffset? LetzterFehlerAm { get; private set; }

    public bool IstVerbunden => Stand == PostfachStand.Verbunden;

    public static PostfachVerbindung Create(Guid id, PostfachAnbieter anbieter, string kontoKennung, string konto, DateTimeOffset now, Guid verbundenVon)
    {
        if (id == Guid.Empty || verbundenVon == Guid.Empty)
        {
            throw new ArgumentException("A connection needs its ID and the administrator who made it.", nameof(id));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(kontoKennung);
        if (!Enum.IsDefined(anbieter) || kontoKennung.Trim().Length > KontoKennungMaxLength)
        {
            throw new ArgumentException("The provider or the account is not valid.", nameof(anbieter));
        }

        var verbindung = new PostfachVerbindung { Id = id, Anbieter = anbieter, KontoKennung = kontoKennung.Trim() };
        verbindung.Verbinden(konto, now, verbundenVon);
        return verbindung;
    }

    /// <summary>Connects (again): the token was just stored. Also brings a disturbed or disconnected one back.</summary>
    public void Verbinden(string konto, DateTimeOffset now, Guid verbundenVon)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(konto);
        if (verbundenVon == Guid.Empty)
        {
            throw new ArgumentException("Connecting needs the administrator who does it.", nameof(verbundenVon));
        }

        Konto = Cut(konto.Trim(), KontoMaxLength);
        Stand = PostfachStand.Verbunden;
        VerbundenAm = now;
        VerbundenVon = verbundenVon;
        GetrenntAm = null;
        LetzterFehler = null;
        LetzterFehlerAm = null;
    }

    /// <summary>The mailbox answered.</summary>
    public void Erfolg(DateTimeOffset now)
    {
        LetzterErfolgAm = now;
        LetzterFehler = null;
        LetzterFehlerAm = null;
    }

    /// <summary>A request failed for now (busy, not reachable); the next run tries again.</summary>
    public void Fehler(string code, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        LetzterFehler = Cut(code.Trim(), FehlerMaxLength);
        LetzterFehlerAm = now;
    }

    /// <summary>The consent no longer holds; nothing is tried until someone connects again.</summary>
    public void Stoeren(string code, DateTimeOffset now)
    {
        if (Stand == PostfachStand.Getrennt)
        {
            return;
        }

        Fehler(code, now);
        Stand = PostfachStand.Gestoert;
    }

    /// <summary>An administrator disconnects; the caller removes the token from the secret store.</summary>
    public void Trennen(DateTimeOffset now)
    {
        if (Stand == PostfachStand.Getrennt)
        {
            return;
        }

        Stand = PostfachStand.Getrennt;
        GetrenntAm = now;
    }

    private static string Cut(string value, int maxLength) => value.Length <= maxLength ? value : value[..maxLength];
}
