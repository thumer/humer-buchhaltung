using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Application.Stammdaten;

public enum ImportOutcome
{
    /// <summary>Created with all its master data (in a trial run: would be created).</summary>
    Created,

    /// <summary>A Mandant with this name exists already and was left untouched.</summary>
    Skipped,

    /// <summary>Has errors; because of them nothing of the whole file was stored.</summary>
    Invalid,
}

/// <summary>Where in the file something is wrong, for example "personen[1].lastName".</summary>
public sealed record ImportError(string Path, FieldErrorCode Code, int? Limit = null);

public sealed record ImportedMandant(
    string Name,
    ImportOutcome Outcome,
    int Records,
    IReadOnlyList<string> AssignedUsers,
    IReadOnlyList<string> UnknownUsers,
    IReadOnlyList<ImportError> Errors);

/// <summary>What an import did, or in a trial run would do. With any error nothing at all is stored.</summary>
public sealed record ImportReport(bool TrialRun, bool Stored, IReadOnlyList<ImportedMandant> Mandanten);

/// <summary>
/// Brings whole Mandanten with their master data into the system at once, from a file an
/// administrator uploads. It only ever creates new Mandanten: an existing one is never read
/// or changed, so the import gives an administrator no way into existing data.
/// </summary>
public interface IStammdatenImportService
{
    /// <param name="trialRun">Check and report only; store nothing.</param>
    Task<ImportReport> ImportAsync(SeedFile file, bool trialRun, CancellationToken cancellationToken);
}
