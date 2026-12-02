using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Domain.Steuerwissen;

namespace HumerBuchhaltung.Application.Steuerwissen;

/// <summary>Whose a Unterlage is: the application's (kept by administrators, read by everyone) or the open Mandant's.</summary>
public enum UnterlagenBereich
{
    Allgemein,
    Mandant,
}

/// <summary>A version of a Unterlage as lists show it, with how far it is prepared for the search.</summary>
public sealed record UnterlageView(
    Guid Id,
    UnterlagenBereich Bereich,
    string Titel,
    UnterlageArt Art,
    int JahrVon,
    int JahrBis,
    string Herausgeber,
    string? QuelleAdresse,
    DateOnly Stand,
    bool Aktiv,
    Guid? ErsetztDurchId,
    bool Durchsuchbar,
    string? Dateiname,
    string MediaType,
    UnterlageVorbereitung Vorbereitung,
    bool Eingebettet,
    DateTimeOffset AngelegtAm,
    int Abschnitte,
    int Version,
    UnterlageTexterkennung? Texterkennung = null,
    TexterkennungProblem? TexterkennungProblem = null);

/// <summary>A section word for word, as a citation opens it.</summary>
public sealed record UnterlageAbschnittView(int Nr, int? Seite, string? Ueberschrift, string Text);

/// <summary>A version with all its sections, and the version that replaced it, if one did.</summary>
public sealed record UnterlageDetail(UnterlageView Unterlage, IReadOnlyList<UnterlageAbschnittView> Abschnitte, UnterlageView? ErsetztDurch);

/// <summary>The data of a new version or of a change; <see cref="JahrBis"/> left out means the one year <see cref="JahrVon"/>.</summary>
public sealed record UnterlageEingabe(
    string? Titel,
    UnterlageArt? Art,
    int? JahrVon,
    int? JahrBis,
    string? Herausgeber,
    string? QuelleAdresse,
    DateOnly? Stand);

/// <summary>A typed note or a text (Markdown) with its data.</summary>
public sealed record UnterlageTextEingabe(
    string? Titel,
    UnterlageArt? Art,
    int? JahrVon,
    int? JahrBis,
    string? Herausgeber,
    string? QuelleAdresse,
    DateOnly? Stand,
    string? Text)
{
    /// <summary>The longest text: a long instruction fits, a book in one piece does not.</summary>
    public const int MaxZeichen = 200_000;

    public UnterlageEingabe Daten => new(Titel, Art, JahrVon, JahrBis, Herausgeber, QuelleAdresse, Stand);
}

/// <summary>Changing the data of a version (never its text), or switching it off and on, based on the version read.</summary>
public sealed record UnterlageAenderung(
    string? Titel,
    UnterlageArt? Art,
    int? JahrVon,
    int? JahrBis,
    string? Herausgeber,
    string? QuelleAdresse,
    DateOnly? Stand,
    bool? Aktiv,
    int? Version);

/// <summary>An uploaded file: read once, while the call runs; the name is only shown.</summary>
public sealed record UnterlageUpload(Stream Inhalt, string? Dateiname);

/// <summary>The original file of a version.</summary>
public sealed record UnterlageOriginal(string Dateiname, string MediaType, Stream Inhalt);

/// <summary>A Unterlage deleted for good: the newest version it was deleted from, its title, and how many versions went.</summary>
public sealed record UnterlageLoeschung(Guid Id, string Titel, int Fassungen);

public enum UnterlageFailure
{
    NotFound,

    /// <summary>The input has errors; see <see cref="UnterlageResult{T}.Errors"/>.</summary>
    Invalid,

    Stale,

    /// <summary>The version was replaced already; changes and replacing go to the newer one.</summary>
    Ersetzt,

    /// <summary>A PDF without a text layer (a scan) while no text recognition is set up: nothing to search.</summary>
    KeinText,

    /// <summary>The file is no PDF (only PDF with a text layer is uploaded; texts are typed or pasted).</summary>
    Format,

    ZuGross,

    /// <summary>A PDF with more pages or words than the reader of the text layer takes (hundreds of pages).</summary>
    ZuUmfangreich,

    Leer,

    /// <summary>A scan with more pages than one text recognition reads.</summary>
    ZuVieleSeiten,

    /// <summary>A scan whose pages no longer fit into the pages of text recognition this month.</summary>
    TexterkennungLimit,
}

public sealed record UnterlageResult<T>(T? Value, UnterlageFailure? Failure, IReadOnlyList<FieldError> Errors)
    where T : class
{
    public static UnterlageResult<T> Ok(T value) => new(value, null, []);

    public static UnterlageResult<T> Failed(UnterlageFailure failure) => new(null, failure, []);

    public static UnterlageResult<T> Invalid(IReadOnlyList<FieldError> errors) => new(null, UnterlageFailure.Invalid, errors);
}

/// <summary>One found section with where it stands and how well it fits (0 to 1).</summary>
public sealed record SteuerwissenTreffer(
    UnterlagenBereich Bereich,
    Guid UnterlageId,
    string Titel,
    UnterlageArt Art,
    string Herausgeber,
    DateOnly Stand,
    int JahrVon,
    int JahrBis,
    int Nr,
    int? Seite,
    string? Ueberschrift,
    string Text,
    double Passung,
    bool NachBedeutung);

/// <summary>The sections that fit a question in a year, best first, and the years for which Unterlagen exist at all.</summary>
public sealed record SteuerwissenSuche(int Jahr, IReadOnlyList<SteuerwissenTreffer> Treffer, IReadOnlyList<int> VorhandeneJahre);

/// <summary>The use of the language model this month for what belongs to no Mandant, and its limit.</summary>
public sealed record AllgemeinerVerbrauchView(string Monat, long Tokens, long Limit, bool LimitErreicht, long Seiten = 0, long SeitenLimit = 0, bool SeitenLimitErreicht = false);

/// <summary>
/// The Unterlagen the Assistent answers general tax questions from: general ones of the application (written only by
/// administrators – the caller checks that), and those of the open Mandant. A new version is cut into sections at once (a
/// scanned PDF after its text is recognised in the background); its vectors for the search by meaning are made in the background, and the search
/// falls back to words until they are there. Replacing keeps the old version readable and takes it out of the search.
/// </summary>
public interface ISteuerwissenService
{
    /// <summary>The general Unterlagen, of a year or all, the latest years first, then by title; also inactive and replaced ones.</summary>
    Task<IReadOnlyList<UnterlageView>> AllgemeineAsync(int? jahr, CancellationToken cancellationToken);

    /// <summary>The Unterlagen of the open Mandant, of a year or all.</summary>
    Task<IReadOnlyList<UnterlageView>> EigeneAsync(int? jahr, CancellationToken cancellationToken);

    Task<UnterlageDetail?> GetAsync(UnterlagenBereich bereich, Guid id, CancellationToken cancellationToken);

    Task<UnterlageOriginal?> OriginalAsync(UnterlagenBereich bereich, Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// A PDF as a new Unterlage, or as the new version of <paramref name="ersetzt"/>: with a text layer cut at once, a scan
    /// stored without sections and read in the background by <see cref="ITexterkennung"/>.
    /// </summary>
    Task<UnterlageResult<UnterlageView>> HochladenAsync(UnterlagenBereich bereich, UnterlageEingabe daten, UnterlageUpload datei, Guid? ersetzt, CancellationToken cancellationToken);

    /// <summary>A typed note or a pasted text (Markdown) as a new Unterlage, or as the new version of <paramref name="ersetzt"/>.</summary>
    Task<UnterlageResult<UnterlageView>> TextAsync(UnterlagenBereich bereich, UnterlageTextEingabe eingabe, Guid? ersetzt, CancellationToken cancellationToken);

    Task<UnterlageResult<UnterlageView>> AendernAsync(UnterlagenBereich bereich, Guid id, UnterlageAenderung aenderung, CancellationToken cancellationToken);

    /// <summary>Makes the vectors anew (after a failure, or when it waited too long), in the background.</summary>
    Task<UnterlageResult<UnterlageView>> VorbereitenAsync(UnterlagenBereich bereich, Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes a Unterlage for good, with all its versions (the chain of „ersetzt durch“), their sections and vectors and their
    /// stored files. It starts from the newest version, based on its version read, so that a version added or a change made
    /// meanwhile is never deleted unseen. Nothing refers to a version by key: answers of the Assistent keep their citation as a
    /// copy and show it as no longer there, and a preparation still waiting skips it. The change log keeps every version as
    /// deleted, with its data and without its text.
    /// </summary>
    Task<UnterlageResult<UnterlageLoeschung>> LoeschenAsync(UnterlagenBereich bereich, Guid id, int? version, CancellationToken cancellationToken);

    /// <summary>
    /// The sections of searchable Unterlagen of the year – general ones and those of the open Mandant, nothing of another –
    /// that fit the question best: by meaning where vectors are there, else by words.
    /// </summary>
    Task<SteuerwissenSuche> SuchenAsync(string frage, int jahr, int hoechstens, CancellationToken cancellationToken);

    Task<AllgemeinerVerbrauchView> AllgemeinerVerbrauchAsync(CancellationToken cancellationToken);
}
