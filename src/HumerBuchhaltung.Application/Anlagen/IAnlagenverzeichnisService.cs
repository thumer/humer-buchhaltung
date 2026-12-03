using HumerBuchhaltung.Domain.Anlagen;
using HumerBuchhaltung.Domain.Anlagenverzeichnis;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Domain.Veranlagung;

namespace HumerBuchhaltung.Application.Anlagen;

/// <summary>A taken-over Wirtschaftsgut as the old sheet shows it: the book value on a 31.12.</summary>
public sealed record UebernahmeInput(DateOnly? Stichtag, decimal? Buchwert);

/// <summary>What is entered for a Wirtschaftsgut. With <see cref="Uebernahme"/> it is taken over from earlier books.</summary>
public sealed record WirtschaftsgutInput(
    string? Bezeichnung,
    Guid? TechnischeAnlageId,
    Guid? LieferantId,
    DateOnly? Anschaffungsdatum,
    DateOnly? Inbetriebnahme,
    decimal? Anschaffungskosten,
    int? NutzungsdauerJahre,
    Guid? BuchungId,
    UebernahmeInput? Uebernahme,
    string? Note,
    decimal? PrivatanteilProzent = null,
    string? VeranlagungZeile = null);

/// <summary>A Wirtschaftsgut leaves the business: sold, scrapped or taken into private use, with the proceeds.</summary>
public sealed record AbgangInput(DateOnly? Datum, AbgangArt? Art, decimal? Erloes, Guid? BuchungId);

/// <summary>A change that refers to the version it was based on; a newer stored version refuses it.</summary>
public sealed record VersionedInput<TInput>(int? Version, TInput? Data);

/// <summary>A Wirtschaftsgut as stored, in the shape it is entered in: after every change, so that it can be undone.</summary>
public sealed record WirtschaftsgutStand(Guid Id, int Version, WirtschaftsgutInput Data, AbgangInput? Abgang);

/// <summary>A record another one refers to, by what a person calls it.</summary>
public sealed record Verweis(Guid Id, string Bezeichnung);

/// <summary>The Buchung of a purchase or a sale.</summary>
public sealed record BuchungVerweis(Guid Id, string Belegnummer, DateOnly Belegdatum);

/// <summary>One line of the asset register of a year, with what the screen shows beside the figures.</summary>
/// <param name="Zeile">The line as the domain calculates it: status in the year and the amounts of the sheet.</param>
/// <param name="LetztesJahr">The last year of the plan: fully depreciated with its end, or the year it leaves.</param>
/// <param name="Abweichung">Whether the book value it was taken over with differs from the calculated one.</param>
/// <param name="VeranlagungBehandlung">
/// For work equipment of an Arbeitnehmerveranlagung (a Wirtschaftsgut with a line): how it counts there
/// (<see cref="ArbeitsmittelBehandlungen.Fuer"/> with the rules of the year it was put into use); null otherwise and for a
/// year without rules.
/// </param>
public sealed record AnlagenverzeichnisEintrag(
    Guid Id,
    string Bezeichnung,
    string? Lieferant,
    DateOnly Inbetriebnahme,
    int NutzungsdauerJahre,
    AnlagenverzeichnisZeile Zeile,
    int LetztesJahr,
    bool EndetDurchAbgang,
    DateOnly? AbgangDatum,
    bool Abweichung,
    ArbeitsmittelBehandlung? VeranlagungBehandlung = null);

/// <summary>A Wirtschaftsgut whose depreciation ends this year or next.</summary>
public sealed record EndetBaldEintrag(Guid Id, string Bezeichnung, int LetztesJahr);

/// <summary>
/// The asset register of one year: one line per Wirtschaftsgut on the sheet, the sums of the foot and
/// what ends soon. <see cref="Abgeschlossen"/> says the declaration of the year is filed, so nothing
/// that changes its lines can be saved.
/// </summary>
public sealed record AnlagenverzeichnisJahr(
    int Jahr,
    bool Abgeschlossen,
    IReadOnlyList<AnlagenverzeichnisEintrag> Zeilen,
    AnlagenverzeichnisSummen Summen,
    IReadOnlyList<EndetBaldEintrag> EndetBald);

/// <summary>The depreciation plan of one Wirtschaftsgut over all years, calculated with the rules of <see cref="Jahr"/>.</summary>
/// <param name="Zeile">Where it stands in <see cref="Jahr"/>, the line of that year's register.</param>
/// <param name="VeranlagungBehandlung">
/// For work equipment of an Arbeitnehmerveranlagung: how it counts there. The plan stays the plan of the Anlagen; with
/// <see cref="ArbeitsmittelBehandlung.Sofortabzug"/> or <see cref="ArbeitsmittelBehandlung.Mobiliar"/> the Veranlagung does not
/// follow it. Null for any other Wirtschaftsgut and without rules for the year it was put into use.
/// </param>
public sealed record WirtschaftsgutPlan(
    int Jahr,
    decimal Jahresbetrag,
    bool HalbeAbschreibungImErstenJahr,
    int ErstesJahr,
    int LetztesJahr,
    bool EndetDurchAbgang,
    IReadOnlyList<AbschreibungsJahr> Jahre,
    decimal SummeAbschreibung,
    Buchwertabweichung? Abweichung,
    AbgangErgebnis? Abgang,
    AnlagenverzeichnisZeile Zeile,
    ArbeitsmittelBehandlung? VeranlagungBehandlung = null);

/// <summary>One Wirtschaftsgut with its data, what it refers to and its plan.</summary>
public sealed record WirtschaftsgutDetail(
    WirtschaftsgutStand Stand,
    Verweis? TechnischeAnlage,
    Verweis? Lieferant,
    BuchungVerweis? Buchung,
    BuchungVerweis? AbgangBuchung,
    WirtschaftsgutPlan Plan);

public enum AnlagenverzeichnisFailure
{
    NotFound,

    /// <summary>The input has errors; see <see cref="AnlagenverzeichnisResult{T}.Errors"/>.</summary>
    Invalid,

    /// <summary>The Wirtschaftsgut was changed meanwhile; the change was based on an older version.</summary>
    StaleVersion,

    /// <summary>The change would alter the register of a year whose declaration is filed; see <see cref="AnlagenverzeichnisResult{T}.Jahre"/>.</summary>
    YearClosed,

    /// <summary>There is no rule set for the year; see <see cref="AnlagenverzeichnisResult{T}.Jahre"/>.</summary>
    NoRegelwerk,

    /// <summary>The Wirtschaftsgut has left the business already.</summary>
    AlreadyDisposed,

    /// <summary>The Wirtschaftsgut has not left the business; there is no Abgang to take back.</summary>
    NotDisposed,

    /// <summary>Other records still refer to it, so it cannot be deleted.</summary>
    InUse,
}

public sealed record AnlagenverzeichnisResult<T>(T? Value, AnlagenverzeichnisFailure? Failure, IReadOnlyList<FieldError> Errors, IReadOnlyList<int> Jahre)
    where T : class
{
    public static AnlagenverzeichnisResult<T> Ok(T value) => new(value, null, [], []);

    public static AnlagenverzeichnisResult<T> Failed(AnlagenverzeichnisFailure failure, params IReadOnlyList<int> jahre) => new(null, failure, [], jahre);

    public static AnlagenverzeichnisResult<T> Invalid(IReadOnlyList<FieldError> errors) => new(null, AnlagenverzeichnisFailure.Invalid, errors, []);
}

/// <summary>
/// The asset register of the Mandant that is open in the current request: the register of a year,
/// one Wirtschaftsgut with its plan, and the changes. Every amount is calculated by the domain
/// (<see cref="Abschreibungsplan"/>) with the rules of the year from the rule set; nothing is stored
/// but the facts of each Wirtschaftsgut.
/// </summary>
/// <remarks>
/// A change is refused while it would alter the register of a closed year (<see cref="AbgeschlosseneJahre"/>):
/// a year counts as closed once a Buchung paid in it, or dated in it without a day of payment, is
/// festgeschrieben, which happens with the filed annual declaration.
/// </remarks>
public interface IAnlagenverzeichnisService
{
    Task<AnlagenverzeichnisResult<AnlagenverzeichnisJahr>> GetVerzeichnisAsync(int jahr, CancellationToken cancellationToken);

    Task<AnlagenverzeichnisResult<WirtschaftsgutDetail>> GetAsync(Guid id, int jahr, CancellationToken cancellationToken);

    /// <summary>A new Wirtschaftsgut, bought in these books or taken over with its book value.</summary>
    Task<AnlagenverzeichnisResult<WirtschaftsgutStand>> CreateAsync(WirtschaftsgutInput input, CancellationToken cancellationToken);

    Task<AnlagenverzeichnisResult<WirtschaftsgutStand>> UpdateAsync(Guid id, VersionedInput<WirtschaftsgutInput> input, CancellationToken cancellationToken);

    /// <summary>Returns what was deleted, so that it can be entered again.</summary>
    Task<AnlagenverzeichnisResult<WirtschaftsgutStand>> DeleteAsync(Guid id, int? version, CancellationToken cancellationToken);

    Task<AnlagenverzeichnisResult<WirtschaftsgutStand>> RecordAbgangAsync(Guid id, VersionedInput<AbgangInput> input, CancellationToken cancellationToken);

    Task<AnlagenverzeichnisResult<WirtschaftsgutStand>> RevokeAbgangAsync(Guid id, int? version, CancellationToken cancellationToken);
}
