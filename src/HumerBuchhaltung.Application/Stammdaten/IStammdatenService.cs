using HumerBuchhaltung.Domain.Mandanten;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Application.Stammdaten;

/// <summary>A stored record: its ID and its content in the shape it is entered and shown in.</summary>
public sealed record Stored<TData>(Guid Id, TData Data);

public enum StammdatenFailure
{
    NotFound,

    /// <summary>The input has errors; see <see cref="StammdatenResult{TData}.Errors"/>.</summary>
    Invalid,

    /// <summary>Other records still refer to this one, so it cannot be deleted.</summary>
    InUse,

    /// <summary>A rule learned from the bank lines proposes this partner or Kategorie; it is deleted on the page „Bank“ first.</summary>
    InBankregel,
}

public sealed record StammdatenResult<TData>(Stored<TData>? Value, StammdatenFailure? Failure, IReadOnlyList<FieldError> Errors)
{
    public static StammdatenResult<TData> Ok(Guid id, TData data) => new(new Stored<TData>(id, data), null, []);

    public static StammdatenResult<TData> Failed(StammdatenFailure failure) => new(null, failure, []);

    public static StammdatenResult<TData> Invalid(IReadOnlyList<FieldError> errors) => new(null, StammdatenFailure.Invalid, errors);
}

/// <summary>
/// Reads and writes the master data of the Mandant that is open in the current request.
/// Every kind of master data goes through the same four operations.
/// </summary>
public interface IStammdatenService
{
    Task<IReadOnlyList<Stored<TData>>> ListAsync<TEntity, TData>(CancellationToken cancellationToken)
        where TEntity : class, IStammdaten<TEntity, TData>;

    Task<StammdatenResult<TData>> CreateAsync<TEntity, TData>(TData data, CancellationToken cancellationToken)
        where TEntity : class, IStammdaten<TEntity, TData>;

    /// <summary>Replaces the whole content of the record with <paramref name="data"/>.</summary>
    Task<StammdatenResult<TData>> UpdateAsync<TEntity, TData>(Guid id, TData data, CancellationToken cancellationToken)
        where TEntity : class, IStammdaten<TEntity, TData>;

    /// <summary>
    /// Changes the record to what <paramref name="change"/> makes of its stored content. Used to apply
    /// only the fields a request names, read and written in one go, so that a field the caller did not
    /// know about keeps its value.
    /// </summary>
    Task<StammdatenResult<TData>> UpdateAsync<TEntity, TData>(Guid id, Func<TData, TData> change, CancellationToken cancellationToken)
        where TEntity : class, IStammdaten<TEntity, TData>;

    Task<StammdatenResult<TData>> DeleteAsync<TEntity, TData>(Guid id, CancellationToken cancellationToken)
        where TEntity : class, IStammdaten<TEntity, TData>;

    /// <summary>What kind of unit the open Mandant is; it decides which declarations matter to it.</summary>
    Task<MandantType> GetMandantTypeAsync(CancellationToken cancellationToken);

    /// <summary>The one record with name, address and tax numbers of the Mandant; empty until first saved.</summary>
    Task<MandantStammdatenData> GetMandantStammdatenAsync(CancellationToken cancellationToken);

    Task<StammdatenResult<MandantStammdatenData>> SaveMandantStammdatenAsync(MandantStammdatenData data, CancellationToken cancellationToken);

    /// <summary>How the Mandant writes its invoices; the defaults until first saved.</summary>
    Task<RechnungseinstellungenData> GetRechnungseinstellungenAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Stores the invoice settings as <paramref name="change"/> makes them of the stored ones (so that a field the caller does
    /// not name keeps its value). The Kategorie must be one for Einnahmen, the bank account one of the Mandant.
    /// </summary>
    Task<StammdatenResult<RechnungseinstellungenData>> SaveRechnungseinstellungenAsync(Func<RechnungseinstellungenData, RechnungseinstellungenData> change, CancellationToken cancellationToken);

    /// <summary>All distribution keys, newest first.</summary>
    Task<IReadOnlyList<VerteilungData>> ListVerteilungenAsync(CancellationToken cancellationToken);

    /// <summary>Stores the distribution key for its start date, replacing one that already starts that day.</summary>
    Task<StammdatenResult<VerteilungData>> SaveVerteilungAsync(VerteilungData data, CancellationToken cancellationToken);

    /// <summary>NotFound when no key starts on that day; refused when it covers a closed year (S1-14).</summary>
    Task<StammdatenResult<VerteilungData>> DeleteVerteilungAsync(DateOnly validFrom, CancellationToken cancellationToken);
}
