namespace HumerBuchhaltung.Domain.Stammdaten;

public sealed record StandortData(string? Name, string? Street, string? PostalCode, string? City, string? Note);

/// <summary>A place where the Mandant operates something, for example the plot with the PV trackers.</summary>
public sealed class Standort : IStammdaten<Standort, StandortData>
{
    private Standort()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public string? Street { get; private set; }

    public string? PostalCode { get; private set; }

    public string? City { get; private set; }

    public string? Note { get; private set; }

    public string DisplayLabel => Name;

    public static IReadOnlyList<FieldError> Validate(StandortData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return new Checker()
            .Required("name", data.Name, Limits.Name)
            .Optional("street", data.Street, Limits.Text)
            .PostalCode("postalCode", data.PostalCode)
            .Optional("city", data.City, Limits.Name)
            .Optional("note", data.Note, Limits.Note)
            .Errors;
    }

    public static IReadOnlyList<Reference> References(StandortData data) => [];

    public static Standort Create(Guid id, Guid mandantId, StandortData data)
    {
        var site = new Standort { Id = id, MandantId = mandantId };
        site.Apply(data);
        return site;
    }

    public void Apply(StandortData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        Name = Checker.Clean(data.Name) ?? string.Empty;
        Street = Checker.Clean(data.Street);
        PostalCode = Checker.Clean(data.PostalCode);
        City = Checker.Clean(data.City);
        Note = Checker.Clean(data.Note);
    }

    public StandortData ToData() => new(Name, Street, PostalCode, City, Note);
}

public enum AnlageKind
{
    Photovoltaik,
    Speicher,
    Sonstige,
}

public enum Einspeisung
{
    /// <summary>Feeds nothing into the grid, for example a battery.</summary>
    Keine,

    /// <summary>Everything produced is fed in and sold.</summary>
    Volleinspeisung,

    /// <summary>Own consumption first; only the surplus is fed in.</summary>
    Ueberschuss,
}

public sealed record TechnischeAnlageData(
    Guid? StandortId,
    string? Name,
    AnlageKind? Kind,
    decimal? PowerKwp,
    decimal? CapacityKwh,
    Einspeisung? Einspeisung,
    DateOnly? InOperationSince,
    string? Note);

/// <summary>
/// A technical installation at a Standort: a PV plant or a battery. It describes what stands
/// there. What it cost and how it is depreciated is a separate matter (Wirtschaftsgut).
/// </summary>
public sealed class TechnischeAnlage : IStammdaten<TechnischeAnlage, TechnischeAnlageData>
{
    private TechnischeAnlage()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public Guid StandortId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public AnlageKind Kind { get; private set; }

    public decimal? PowerKwp { get; private set; }

    public decimal? CapacityKwh { get; private set; }

    public Einspeisung Einspeisung { get; private set; }

    public DateOnly? InOperationSince { get; private set; }

    public string? Note { get; private set; }

    public string DisplayLabel => Name;

    public static IReadOnlyList<FieldError> Validate(TechnischeAnlageData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return new Checker()
            .Given("standortId", data.StandortId)
            .Required("name", data.Name, Limits.Name)
            .Defined("kind", data.Kind)
            .Range("powerKwp", data.PowerKwp, 0, 100_000)
            .Range("capacityKwh", data.CapacityKwh, 0, 100_000)
            .Defined("einspeisung", data.Einspeisung)
            .Optional("note", data.Note, Limits.Note)
            .Errors;
    }

    public static IReadOnlyList<Reference> References(TechnischeAnlageData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return data.StandortId is { } id ? [new Reference("standortId", typeof(Standort), id)] : [];
    }

    public static TechnischeAnlage Create(Guid id, Guid mandantId, TechnischeAnlageData data)
    {
        var plant = new TechnischeAnlage { Id = id, MandantId = mandantId };
        plant.Apply(data);
        return plant;
    }

    public void Apply(TechnischeAnlageData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        StandortId = data.StandortId!.Value;
        Name = Checker.Clean(data.Name) ?? string.Empty;
        Kind = data.Kind!.Value;
        PowerKwp = data.PowerKwp;
        CapacityKwh = data.CapacityKwh;
        Einspeisung = data.Einspeisung!.Value;
        InOperationSince = data.InOperationSince;
        Note = Checker.Clean(data.Note);
    }

    public TechnischeAnlageData ToData() =>
        new(StandortId, Name, Kind, PowerKwp, CapacityKwh, Einspeisung, InOperationSince, Note);
}

public enum ZaehlpunktDirection
{
    Einspeisung,
    Bezug,
}

public sealed record ZaehlpunktData(
    Guid? StandortId,
    string? Label,
    string? Number,
    ZaehlpunktDirection? Direction,
    Guid? TechnischeAnlageId,
    string? Netzbetreiber,
    string? Note);

/// <summary>
/// A metering point at a Standort, as the grid operator counts it. The 33-character number
/// may be added later; until then the label tells the meters apart.
/// </summary>
public sealed class Zaehlpunkt : IStammdaten<Zaehlpunkt, ZaehlpunktData>
{
    private Zaehlpunkt()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public Guid StandortId { get; private set; }

    public string Label { get; private set; } = string.Empty;

    public string? Number { get; private set; }

    public ZaehlpunktDirection Direction { get; private set; }

    /// <summary>The installation measured by this meter, where it is exactly one.</summary>
    public Guid? TechnischeAnlageId { get; private set; }

    public string? Netzbetreiber { get; private set; }

    public string? Note { get; private set; }

    public string DisplayLabel => Label;

    public static IReadOnlyList<FieldError> Validate(ZaehlpunktData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return new Checker()
            .Given("standortId", data.StandortId)
            .Required("label", data.Label, Limits.Name)
            .Zaehlpunkt("number", data.Number)
            .Defined("direction", data.Direction)
            .Optional("netzbetreiber", data.Netzbetreiber, Limits.Name)
            .Optional("note", data.Note, Limits.Note)
            .Errors;
    }

    public static IReadOnlyList<Reference> References(ZaehlpunktData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var references = new List<Reference>();
        if (data.StandortId is { } standortId)
        {
            references.Add(new Reference("standortId", typeof(Standort), standortId));
        }

        if (data.TechnischeAnlageId is { } anlageId)
        {
            references.Add(new Reference("technischeAnlageId", typeof(TechnischeAnlage), anlageId));
        }

        return references;
    }

    public static Zaehlpunkt Create(Guid id, Guid mandantId, ZaehlpunktData data)
    {
        var meter = new Zaehlpunkt { Id = id, MandantId = mandantId };
        meter.Apply(data);
        return meter;
    }

    public void Apply(ZaehlpunktData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        StandortId = data.StandortId!.Value;
        Label = Checker.Clean(data.Label) ?? string.Empty;
        Number = Checker.Compact(data.Number);
        Direction = data.Direction!.Value;
        TechnischeAnlageId = data.TechnischeAnlageId;
        Netzbetreiber = Checker.Clean(data.Netzbetreiber);
        Note = Checker.Clean(data.Note);
    }

    public ZaehlpunktData ToData() => new(StandortId, Label, Number, Direction, TechnischeAnlageId, Netzbetreiber, Note);
}
