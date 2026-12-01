using System.Globalization;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Fahrten;

/// <summary>
/// A trip as entered. With a <see cref="StreckeId"/> the service fills from, to, kilometres and
/// "there and back" from the route where the input leaves them out; what is stored is always
/// the trip as driven.
/// </summary>
public sealed record FahrtData(
    DateOnly? Datum,
    Guid? StreckeId,
    string? Von,
    string? Nach,
    decimal? KmEinfach,
    bool HinUndZurueck,
    string? Zweck,
    Guid? FahrerId,
    int Mitfahrer,
    string? MitfahrerNamen,
    string? Note);

/// <summary>
/// A business trip with the private car, one line of the Fahrtenliste: when, where, how far,
/// why, who drove and how many passengers rode along for the business. The Kilometergeld of the
/// trip is not stored; the rule set of its year calculates it (<see cref="Fahrtenliste"/>).
/// </summary>
/// <remarks>
/// <para>
/// From, to and kilometres are the trip's own, copied from the route when it was entered: a
/// route changed later does not change a trip already driven.
/// </para>
/// <para>
/// Once the year is taken over into the books (<see cref="FahrtenJahresuebernahme"/>), its trips
/// are no longer changed, added or deleted. The trip cannot know that by itself; the service
/// refuses, and the change log refuses for code that goes around the service.
/// </para>
/// <para>
/// <see cref="Version"/> grows with every change and guards against lost updates.
/// </para>
/// </remarks>
public sealed class Fahrt : IBuchhaltungsdaten
{
    /// <summary>Passengers whose ride is for the business; more do not fit into a car.</summary>
    public const int MaxMitfahrer = 8;

    private Fahrt()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public DateOnly Datum { get; private set; }

    /// <summary>The saved route the trip was entered with, if any; only for finding trips by route.</summary>
    public Guid? StreckeId { get; private set; }

    public string? Von { get; private set; }

    public string? Nach { get; private set; }

    /// <summary>One way, in kilometres with at most one decimal.</summary>
    public decimal KmEinfach { get; private set; }

    public bool HinUndZurueck { get; private set; }

    /// <summary>Why the trip was for the business: „Kontrolle der Anlage nach Sturm“. Required by the tax office.</summary>
    public string Zweck { get; private set; } = string.Empty;

    /// <summary>The Person of the Mandant who drove.</summary>
    public Guid FahrerId { get; private set; }

    /// <summary>Passengers whose ride was for the business; each adds the passenger surcharge per kilometre.</summary>
    public int Mitfahrer { get; private set; }

    /// <summary>Who rode along, as free text; optional.</summary>
    public string? MitfahrerNamen { get; private set; }

    public string? Note { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Grows with every change; a save based on an older version is refused.</summary>
    public int Version { get; private set; }

    /// <summary>Kilometres driven: one way, or twice that there and back.</summary>
    public decimal KmGefahren => HinUndZurueck ? KmEinfach * 2 : KmEinfach;

    public int Jahr => Datum.Year;

    public string DisplayLabel => string.Create(CultureInfo.InvariantCulture, $"Fahrt am {Datum:dd.MM.yyyy}, {Zweck}");

    public static IReadOnlyList<FieldError> Validate(FahrtData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var check = new Checker()
            .Day("datum", data.Datum, required: true)
            .Km("kmEinfach", data.KmEinfach, required: true)
            .Required("zweck", data.Zweck, Limits.Text)
            .Given("fahrerId", data.FahrerId)
            .Optional("mitfahrerNamen", data.MitfahrerNamen, Limits.Text)
            .Optional("note", data.Note, Limits.Note);

        // Without a saved route the trip says itself where it went.
        if (data.StreckeId is null)
        {
            check.Required("von", data.Von, Limits.Text).Required("nach", data.Nach, Limits.Text);
        }
        else
        {
            check.Optional("von", data.Von, Limits.Text).Optional("nach", data.Nach, Limits.Text);
        }

        if (data.Mitfahrer is < 0 or > MaxMitfahrer)
        {
            check.Add("mitfahrer", FieldErrorCode.OutOfRange);
        }
        else if (data.Mitfahrer == 0 && Checker.Clean(data.MitfahrerNamen) is not null)
        {
            check.Add("mitfahrerNamen", FieldErrorCode.Inconsistent);
        }

        return check.Errors;
    }

    /// <summary>Other records the input points to; each must exist in the same Mandant.</summary>
    public static IReadOnlyList<Reference> References(FahrtData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var references = new List<Reference>();
        if (data.StreckeId is { } streckeId)
        {
            references.Add(new Reference("streckeId", typeof(Strecke), streckeId));
        }

        if (data.FahrerId is { } fahrerId)
        {
            references.Add(new Reference("fahrerId", typeof(Person), fahrerId));
        }

        return references;
    }

    /// <summary>What the trip takes from <paramref name="strecke"/> where the input leaves it out.</summary>
    public static FahrtData MitStrecke(FahrtData data, Strecke strecke, bool hinUndZurueckGiven)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(strecke);
        return data with
        {
            StreckeId = strecke.Id,
            Von = Checker.Clean(data.Von) ?? strecke.Von,
            Nach = Checker.Clean(data.Nach) ?? strecke.Nach,
            KmEinfach = data.KmEinfach ?? strecke.KmEinfach,
            HinUndZurueck = hinUndZurueckGiven ? data.HinUndZurueck : strecke.HinUndZurueck,
        };
    }

    /// <param name="data">An input that passed <see cref="Validate"/>.</param>
    public static Fahrt Create(Guid id, Guid mandantId, FahrtData data, DateTimeOffset createdAt)
    {
        if (id == Guid.Empty || mandantId == Guid.Empty)
        {
            throw new ArgumentException("A trip needs its ID and its Mandant.", nameof(id));
        }

        ThrowIfInvalid(Validate(data));
        var fahrt = new Fahrt { Id = id, MandantId = mandantId, CreatedAt = createdAt };
        fahrt.Apply(data);
        return fahrt;
    }

    /// <param name="data">An input that passed <see cref="Validate"/>.</param>
    public void Change(FahrtData data)
    {
        ThrowIfInvalid(Validate(data));
        Apply(data);
        Version++;
    }

    public FahrtData ToData() => new(Datum, StreckeId, Von, Nach, KmEinfach, HinUndZurueck, Zweck, FahrerId, Mitfahrer, MitfahrerNamen, Note);

    private static void ThrowIfInvalid(IReadOnlyList<FieldError> errors)
    {
        if (errors.Count > 0)
        {
            throw new ArgumentException(
                $"The trip is not valid ({string.Join(", ", errors.Select(error => $"{error.Field}: {error.Code}"))}); check the input with Validate first.");
        }
    }

    private void Apply(FahrtData data)
    {
        Datum = data.Datum!.Value;
        StreckeId = data.StreckeId;
        Von = Checker.Clean(data.Von);
        Nach = Checker.Clean(data.Nach);
        KmEinfach = data.KmEinfach!.Value;
        HinUndZurueck = data.HinUndZurueck;
        Zweck = Checker.Clean(data.Zweck)!;
        FahrerId = data.FahrerId!.Value;
        Mitfahrer = data.Mitfahrer;
        MitfahrerNamen = Checker.Clean(data.MitfahrerNamen);
        Note = Checker.Clean(data.Note);
    }
}
