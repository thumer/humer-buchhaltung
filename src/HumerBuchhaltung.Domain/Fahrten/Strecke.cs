using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Fahrten;

public sealed record StreckeData(string? Name, string? Von, string? Nach, decimal? KmEinfach, bool HinUndZurueck, string? Note);

/// <summary>
/// A route that is driven again and again, for example from the house to the plant on the
/// meadow: picked when a trip is entered, it fills in from, to, kilometres and "there and back".
/// </summary>
/// <remarks>
/// A trip copies what it takes from the route when it is entered. Changing a route later
/// therefore changes no trip already driven, and a route that trips refer to cannot be deleted.
/// </remarks>
public sealed class Strecke : IStammdaten<Strecke, StreckeData>
{
    private Strecke()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    /// <summary>What the route is called in the picker: „Wohnhaus – Musterwiese“. Unique within the Mandant.</summary>
    public string Name { get; private set; } = string.Empty;

    public string? Von { get; private set; }

    public string? Nach { get; private set; }

    /// <summary>One way, in kilometres with at most one decimal.</summary>
    public decimal KmEinfach { get; private set; }

    /// <summary>Whether a trip on this route usually goes there and back; the trip can say otherwise.</summary>
    public bool HinUndZurueck { get; private set; }

    public string? Note { get; private set; }

    public string DisplayLabel => Name;

    public static string? UniqueField => "name";

    public static IReadOnlyList<FieldError> Validate(StreckeData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return new Checker()
            .Required("name", data.Name, Limits.Name)
            .Optional("von", data.Von, Limits.Text)
            .Optional("nach", data.Nach, Limits.Text)
            .Km("kmEinfach", data.KmEinfach, required: true)
            .Optional("note", data.Note, Limits.Note)
            .Errors;
    }

    public static IReadOnlyList<Reference> References(StreckeData data) => [];

    public static Strecke Create(Guid id, Guid mandantId, StreckeData data)
    {
        var strecke = new Strecke { Id = id, MandantId = mandantId };
        strecke.Apply(data);
        return strecke;
    }

    public void Apply(StreckeData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        Name = Checker.Clean(data.Name) ?? string.Empty;
        Von = Checker.Clean(data.Von);
        Nach = Checker.Clean(data.Nach);
        KmEinfach = data.KmEinfach!.Value;
        HinUndZurueck = data.HinUndZurueck;
        Note = Checker.Clean(data.Note);
    }

    public StreckeData ToData() => new(Name, Von, Nach, KmEinfach, HinUndZurueck, Note);
}
