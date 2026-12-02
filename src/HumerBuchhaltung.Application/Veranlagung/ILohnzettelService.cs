using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Domain.Veranlagung;

namespace HumerBuchhaltung.Application.Veranlagung;

/// <summary>
/// A Lohnzettel as its list shows it: every Kennzahl as entered (optional ones left out are 0), and the Beleg that is its
/// PDF with the file name it was uploaded under.
/// </summary>
public sealed record LohnzettelView(
    Guid Id,
    int Jahr,
    string BezugsauszahlendeStelle,
    LohnzettelArt Art,
    DateOnly Von,
    DateOnly Bis,
    decimal Bruttobezuege,
    decimal SteuerfreieBezuege,
    decimal SonstigeBezuege,
    decimal SvBeitraegeSonstigeBezuege,
    decimal SvBeitraegeLaufendeBezuege,
    decimal UebrigeAbzuege,
    decimal SteuerpflichtigeBezuege,
    decimal AnrechenbareLohnsteuer,
    decimal Pendlerpauschale,
    decimal Pendlereuro,
    int HomeofficeTage,
    decimal HomeofficePauschaleArbeitgeber,
    Guid? BelegId,
    string? BelegDateiname,
    string? Notiz,
    int Version);

/// <summary>
/// The Lohnzettel of one year of the open Mandant, in the order of their periods (<see cref="LohnzettelView.Von"/>), and
/// <see cref="Jahre"/>: every year that has a Lohnzettel, newest first, so that a page can offer them.
/// </summary>
public sealed record LohnzettelJahr(int Jahr, IReadOnlyList<LohnzettelView> Lohnzettel, IReadOnlyList<int> Jahre);

/// <summary>
/// What the Belege name for a Beleg that is the PDF of a Lohnzettel (<see cref="Belege.BelegInfo.Lohnzettel"/>): it counts as
/// zugeordnet without a Buchung.
/// </summary>
public sealed record LohnzettelVerweis(Guid Id, int Jahr, string BezugsauszahlendeStelle);

/// <summary>
/// A Lohnzettel as a person enters or changes it. Optional amounts left out count as 0 €, <see cref="HomeofficeTage"/> left
/// out as none. <see cref="BelegId"/> is a Beleg of the same Mandant that waits in the Belegprüfung (or the one the Lohnzettel
/// has already); without it, a Beleg the Lohnzettel had goes back to the Belegprüfung. <see cref="Version"/> is the version
/// read and is required for a change.
/// </summary>
public sealed record LohnzettelEingabe(
    int? Jahr,
    string? BezugsauszahlendeStelle,
    LohnzettelArt? Art,
    DateOnly? Von,
    DateOnly? Bis,
    decimal? Bruttobezuege,
    decimal? SteuerfreieBezuege,
    decimal? SonstigeBezuege,
    decimal? SvBeitraegeSonstigeBezuege,
    decimal? SvBeitraegeLaufendeBezuege,
    decimal? UebrigeAbzuege,
    decimal? SteuerpflichtigeBezuege,
    decimal? AnrechenbareLohnsteuer,
    decimal? Pendlerpauschale,
    decimal? Pendlereuro,
    int? HomeofficeTage,
    decimal? HomeofficePauschaleArbeitgeber,
    Guid? BelegId,
    string? Notiz,
    int? Version = null)
{
    public LohnzettelData ToData() =>
        new(
            Jahr,
            BezugsauszahlendeStelle,
            Art,
            Von,
            Bis,
            Bruttobezuege,
            SteuerfreieBezuege,
            SonstigeBezuege,
            SvBeitraegeSonstigeBezuege,
            SvBeitraegeLaufendeBezuege,
            UebrigeAbzuege,
            SteuerpflichtigeBezuege,
            AnrechenbareLohnsteuer,
            Pendlerpauschale,
            Pendlereuro,
            HomeofficeTage,
            HomeofficePauschaleArbeitgeber,
            BelegId,
            Notiz);
}

public enum LohnzettelFailure
{
    NotFound,

    /// <summary>The input has errors; see <see cref="LohnzettelResult{T}.Errors"/>.</summary>
    Invalid,

    /// <summary>Someone else changed the Lohnzettel since it was read.</summary>
    Stale,
}

public sealed record LohnzettelResult<T>(T? Value, LohnzettelFailure? Failure, IReadOnlyList<FieldError> Errors)
    where T : class
{
    public static LohnzettelResult<T> Ok(T value) => new(value, null, []);

    public static LohnzettelResult<T> Failed(LohnzettelFailure failure) => new(null, failure, []);

    public static LohnzettelResult<T> Invalid(IReadOnlyList<FieldError> errors) => new(null, LohnzettelFailure.Invalid, errors);
}

/// <summary>
/// The Lohnzettel (L 16) of the Mandant that is open in the current request: listed by year, entered, changed and deleted
/// as a person copies them from what the paying offices sent. Every Mandant can have them; the menu offers them where an
/// Arbeitnehmerveranlagung is made. A Beleg is laid to a Lohnzettel only from the Belegprüfung, and only one.
/// </summary>
public interface ILohnzettelService
{
    /// <summary>The Lohnzettel of the year ordered by their period; null for a year outside 2000 to 2100.</summary>
    Task<LohnzettelJahr?> GetJahrAsync(int jahr, CancellationToken cancellationToken);

    /// <summary>Null when there is no such Lohnzettel in the open Mandant.</summary>
    Task<LohnzettelView?> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<LohnzettelResult<LohnzettelView>> CreateAsync(LohnzettelEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>Refused when the version is not the stored one.</summary>
    Task<LohnzettelResult<LohnzettelView>> UpdateAsync(Guid id, LohnzettelEingabe eingabe, CancellationToken cancellationToken);

    /// <summary>
    /// Refused when <paramref name="version"/> is given and not the stored one. Its Beleg stays and waits in the Belegprüfung
    /// again. Answers with the Lohnzettel as it was, so that it can be entered again.
    /// </summary>
    Task<LohnzettelResult<LohnzettelView>> DeleteAsync(Guid id, int? version, CancellationToken cancellationToken);
}
