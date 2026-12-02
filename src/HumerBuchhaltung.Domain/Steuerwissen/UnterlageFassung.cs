namespace HumerBuchhaltung.Domain.Steuerwissen;

/// <summary>What kind of document a Unterlage is.</summary>
public enum UnterlageArt
{
    /// <summary>An instruction for a form, for example of the Ministry of Finance.</summary>
    Anleitung,

    /// <summary>A book about tax of a year (Steuerbuch).</summary>
    Steuerbuch,

    /// <summary>A guideline or a decree of the administration.</summary>
    Richtlinie,

    /// <summary>A notice of assessment of the Mandant (Bescheid).</summary>
    Bescheid,

    /// <summary>A note: an own decision with its reason, typed in.</summary>
    Notiz,

    Sonstiges,
}

/// <summary>How far a Unterlage is prepared for the search.</summary>
public enum UnterlageVorbereitung
{
    /// <summary>Text and sections are there, the vectors for the search are being made.</summary>
    Wartet,

    /// <summary>Searchable; with <see cref="UnterlageFassung.Eingebettet"/> by meaning, else by words.</summary>
    Bereit,

    /// <summary>The vectors could not be made; it is searched by words and the preparation can be repeated.</summary>
    Fehlgeschlagen,
}

/// <summary>Who may see or change a Unterlage, and what the Daten of a new one or of a change say.</summary>
public sealed record UnterlageDaten(
    string Titel,
    UnterlageArt Art,
    int JahrVon,
    int JahrBis,
    string Herausgeber,
    string? QuelleAdresse,
    DateOnly Stand);

/// <summary>
/// One version (Fassung) of a document the Assistent answers general tax questions from: an instruction, a tax book, a
/// notice of assessment, a note. It applies to one Veranlagungsjahr or to the years <see cref="JahrVon"/> to
/// <see cref="JahrBis"/>. Its text lies in sections (<see cref="UnterlagenAbschnitt"/>) that are searched; the original
/// file is kept in the document store under <see cref="Datei"/>.
/// </summary>
/// <remarks>
/// Replacing a Unterlage creates a new version; the old one stays readable with <see cref="ErsetztDurchId"/> set and is no
/// longer searched, nor is an inactive one. The text of a version never changes: what was cited stays as it was cited.
/// Two kinds share this: general documents of the application (<see cref="Unterlage"/>, kept by administrators) and the
/// documents and notes of a Mandant (<see cref="MandantUnterlage"/>), each in its own table, so that the filter of the
/// Mandant stays as strict as everywhere.
/// </remarks>
public abstract class UnterlageFassung
{
    public const int TitelMaxLength = 200;
    public const int HerausgeberMaxLength = 200;
    public const int AdresseMaxLength = 500;
    public const int DateinameMaxLength = 200;
    public const int ErstesJahr = 2000;
    public const int LetztesJahr = 2100;

    public Guid Id { get; protected set; }

    public string Titel { get; protected set; } = string.Empty;

    public UnterlageArt Art { get; protected set; }

    public int JahrVon { get; protected set; }

    public int JahrBis { get; protected set; }

    /// <summary>Who published it („Bundesministerium für Finanzen“, „eigene Notiz“).</summary>
    public string Herausgeber { get; protected set; } = string.Empty;

    /// <summary>Where it comes from, for the reader to check; an https address or nothing.</summary>
    public string? QuelleAdresse { get; protected set; }

    /// <summary>The date the document says it is as of.</summary>
    public DateOnly Stand { get; protected set; }

    public bool Aktiv { get; protected set; }

    /// <summary>The newer version that replaced this one; then this one is no longer searched.</summary>
    public Guid? ErsetztDurchId { get; protected set; }

    /// <summary>The name of the original file in the document store; an ID, never the file name.</summary>
    public string Datei { get; protected set; } = string.Empty;

    public string MediaType { get; protected set; } = string.Empty;

    /// <summary>The name of the file as uploaded, only shown; null for a typed note.</summary>
    public string? Dateiname { get; protected set; }

    public UnterlageVorbereitung Vorbereitung { get; protected set; }

    /// <summary>Whether the sections carry vectors for the search by meaning.</summary>
    public bool Eingebettet { get; protected set; }

    public DateTimeOffset AngelegtAm { get; protected set; }

    public DateTimeOffset? VorbereitetAm { get; protected set; }

    public int Version { get; protected set; }

    /// <summary>
    /// For a scanned PDF: where the reading of its text stands. Null for a PDF with a text layer and a typed text. While it
    /// waits, <see cref="Vorbereitung"/> waits too; the text it gives is marked as recognised, to be checked against the original.
    /// </summary>
    public UnterlageTexterkennung? Texterkennung { get; protected set; }

    /// <summary>Why the recognition gave no text; only with <see cref="UnterlageTexterkennung.Fehlgeschlagen"/>.</summary>
    public TexterkennungProblem? TexterkennungProblem { get; protected set; }

    /// <summary>Searched: active and not replaced.</summary>
    public bool Durchsuchbar => Aktiv && ErsetztDurchId is null;

    /// <summary>Whether it applies to <paramref name="jahr"/>.</summary>
    public bool GiltFuer(int jahr) => JahrVon <= jahr && jahr <= JahrBis;

    /// <summary>The fields with their problems; empty when the data can be stored. Codes, no sentences.</summary>
    public static IReadOnlyList<(string Feld, string Code)> Pruefen(UnterlageDaten daten)
    {
        ArgumentNullException.ThrowIfNull(daten);
        var fehler = new List<(string, string)>();
        if (string.IsNullOrWhiteSpace(daten.Titel))
        {
            fehler.Add(("titel", "Required"));
        }
        else if (daten.Titel.Trim().Length > TitelMaxLength)
        {
            fehler.Add(("titel", "TooLong"));
        }

        if (string.IsNullOrWhiteSpace(daten.Herausgeber))
        {
            fehler.Add(("herausgeber", "Required"));
        }
        else if (daten.Herausgeber.Trim().Length > HerausgeberMaxLength)
        {
            fehler.Add(("herausgeber", "TooLong"));
        }

        if (daten.JahrVon is < ErstesJahr or > LetztesJahr)
        {
            fehler.Add(("jahrVon", "OutOfRange"));
        }

        if (daten.JahrBis is < ErstesJahr or > LetztesJahr || daten.JahrBis < daten.JahrVon)
        {
            fehler.Add(("jahrBis", "OutOfRange"));
        }

        if (!Enum.IsDefined(daten.Art))
        {
            fehler.Add(("art", "InvalidValue"));
        }

        if (daten.QuelleAdresse is { Length: > 0 } adresse
            && (adresse.Length > AdresseMaxLength || !Uri.TryCreate(adresse.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps))
        {
            fehler.Add(("quelleAdresse", "InvalidValue"));
        }

        return fehler;
    }

    /// <summary>Takes the data (checked with <see cref="Pruefen"/> before) and the file of a new version.</summary>
    protected void Anlegen(Guid id, UnterlageDaten daten, string datei, string mediaType, string? dateiname, DateTimeOffset am)
    {
        if (id == Guid.Empty || string.IsNullOrWhiteSpace(datei) || string.IsNullOrWhiteSpace(mediaType))
        {
            throw new ArgumentException("A Unterlage needs its ID and its stored file.");
        }

        Id = id;
        Aendern(daten);
        Datei = datei;
        MediaType = mediaType;
        Dateiname = dateiname is { Length: > DateinameMaxLength } ? dateiname[..DateinameMaxLength] : dateiname;
        Aktiv = true;
        Vorbereitung = UnterlageVorbereitung.Wartet;
        AngelegtAm = am;
        Version = 1;
    }

    /// <summary>Changes title, kind, years, publisher, source and date; the text stays as it is.</summary>
    public void Aendern(UnterlageDaten daten)
    {
        if (Pruefen(daten).Count > 0)
        {
            throw new ArgumentException("The data of the Unterlage are not valid.", nameof(daten));
        }

        Titel = daten.Titel.Trim();
        Art = daten.Art;
        JahrVon = daten.JahrVon;
        JahrBis = daten.JahrBis;
        Herausgeber = daten.Herausgeber.Trim();
        QuelleAdresse = string.IsNullOrWhiteSpace(daten.QuelleAdresse) ? null : daten.QuelleAdresse.Trim();
        Stand = daten.Stand;
        Version++;
    }

    public void Aktivieren(bool aktiv)
    {
        Aktiv = aktiv;
        Version++;
    }

    /// <summary>Replaced by a newer version: no longer searched, still readable.</summary>
    public void ErsetzenDurch(Guid neu)
    {
        if (ErsetztDurchId is not null)
        {
            throw new InvalidOperationException("A Unterlage is replaced once; the newer version is replaced in its turn.");
        }

        ErsetztDurchId = neu;
        Version++;
    }

    /// <summary>The search may begin again: the vectors are made anew; a failed text recognition is tried again.</summary>
    public void NeuVorbereiten()
    {
        Vorbereitung = UnterlageVorbereitung.Wartet;
        if (Texterkennung == UnterlageTexterkennung.Fehlgeschlagen)
        {
            Texterkennung = UnterlageTexterkennung.Wartet;
            TexterkennungProblem = null;
        }
    }

    /// <summary>A scanned PDF, stored without sections: its text is read in the background before it is prepared.</summary>
    public void TextErkennen()
    {
        Texterkennung = UnterlageTexterkennung.Wartet;
        TexterkennungProblem = null;
        Vorbereitung = UnterlageVorbereitung.Wartet;
    }

    /// <summary>The text was recognised and its sections stored; the preparation for the search follows.</summary>
    public void TextErkannt()
    {
        if (Texterkennung != UnterlageTexterkennung.Wartet)
        {
            throw new InvalidOperationException("Only a Unterlage waiting for its text can have it recognised.");
        }

        Texterkennung = UnterlageTexterkennung.Erkannt;
        TexterkennungProblem = null;
    }

    /// <summary>The recognition gave no text: nothing is searched until „Neu vorbereiten“ tries again.</summary>
    public void TexterkennungFehlgeschlagen(TexterkennungProblem problem, DateTimeOffset am)
    {
        if (Texterkennung != UnterlageTexterkennung.Wartet)
        {
            throw new InvalidOperationException("Only a Unterlage waiting for its text can fail to have it recognised.");
        }

        Texterkennung = UnterlageTexterkennung.Fehlgeschlagen;
        TexterkennungProblem = problem;
        Vorbereitung = UnterlageVorbereitung.Fehlgeschlagen;
        Eingebettet = false;
        VorbereitetAm = am;
    }

    public void Vorbereitet(bool eingebettet, bool fehlgeschlagen, DateTimeOffset am)
    {
        Vorbereitung = fehlgeschlagen ? UnterlageVorbereitung.Fehlgeschlagen : UnterlageVorbereitung.Bereit;
        Eingebettet = eingebettet;
        VorbereitetAm = am;
    }
}

/// <summary>A general Unterlage of the application: belongs to no Mandant, kept by administrators, read by everyone signed in.</summary>
public sealed class Unterlage : UnterlageFassung
{
    private Unterlage()
    {
    }

    public static Unterlage Create(Guid id, UnterlageDaten daten, string datei, string mediaType, string? dateiname, DateTimeOffset am)
    {
        var unterlage = new Unterlage();
        unterlage.Anlegen(id, daten, datei, mediaType, dateiname, am);
        return unterlage;
    }
}

/// <summary>A Unterlage or note of one Mandant (a Bescheid, an own decision); seen only by the people of that Mandant.</summary>
public sealed class MandantUnterlage : UnterlageFassung, Buchhaltung.IBuchhaltungsdaten
{
    private MandantUnterlage()
    {
    }

    public Guid MandantId { get; private set; }

    public string DisplayLabel => $"Unterlage: {Titel}";

    public static MandantUnterlage Create(Guid id, Guid mandantId, UnterlageDaten daten, string datei, string mediaType, string? dateiname, DateTimeOffset am)
    {
        if (mandantId == Guid.Empty)
        {
            throw new ArgumentException("A Unterlage of a Mandant names its Mandant.", nameof(mandantId));
        }

        var unterlage = new MandantUnterlage { MandantId = mandantId };
        unterlage.Anlegen(id, daten, datei, mediaType, dateiname, am);
        return unterlage;
    }
}
