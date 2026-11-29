namespace HumerBuchhaltung.Domain.Stammdaten;

/// <summary>The share of one person in a distribution key.</summary>
public sealed record Anteil(Guid? PersonId, decimal? SharePercent);

/// <summary>
/// How the result of a Mandant is divided among the Beteiligte from a given day on.
/// The shares of one key always add up to 100 %.
/// </summary>
public sealed record VerteilungData(DateOnly? ValidFrom, IReadOnlyList<Anteil>? Anteile);

/// <summary>
/// The share of one person in the result of a Mandant, valid from a given day. All
/// Beteiligungen with the same start date form one distribution key; a change is a new key
/// with its own start date, earlier years keep theirs.
/// </summary>
public sealed class Beteiligung : IStammdaten
{
    public const decimal Complete = 100m;

    private Beteiligung()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public Guid PersonId { get; private set; }

    public DateOnly ValidFrom { get; private set; }

    /// <summary>Percent with up to four decimals, so that thirds can be written as 33.3333.</summary>
    public decimal SharePercent { get; private set; }

    public string DisplayLabel => $"Beteiligung ab {ValidFrom:dd.MM.yyyy}";

    public static IReadOnlyList<FieldError> Validate(VerteilungData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var check = new Checker().Given("validFrom", data.ValidFrom);
        var anteile = data.Anteile ?? [];
        if (anteile.Count == 0)
        {
            return check.Add("anteile", FieldErrorCode.Required).Errors;
        }

        foreach (var anteil in anteile)
        {
            check.Given("anteile", anteil.PersonId).Given("anteile", anteil.SharePercent);
            if (anteil.SharePercent is <= 0 or > Complete)
            {
                check.Add("anteile", FieldErrorCode.OutOfRange);
            }
        }

        if (anteile.Where(anteil => anteil.PersonId is not null).GroupBy(anteil => anteil.PersonId).Any(group => group.Count() > 1))
        {
            check.Add("anteile", FieldErrorCode.Duplicate);
        }

        if (check.Errors.Count == 0 && anteile.Sum(anteil => anteil.SharePercent!.Value) != Complete)
        {
            check.Add("anteile", FieldErrorCode.SharesNotComplete);
        }

        return check.Errors;
    }

    public static IReadOnlyList<Reference> References(VerteilungData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return [.. (data.Anteile ?? []).Where(anteil => anteil.PersonId is not null).Select(anteil => new Reference("anteile", typeof(Person), anteil.PersonId!.Value))];
    }

    /// <summary>
    /// Puts the stored Beteiligungen together into their distribution keys: the newest key first,
    /// within a key the largest share first.
    /// </summary>
    public static IReadOnlyList<VerteilungData> GroupIntoVerteilungen(IEnumerable<Beteiligung> beteiligungen)
    {
        ArgumentNullException.ThrowIfNull(beteiligungen);
        return
        [
            .. beteiligungen.GroupBy(beteiligung => beteiligung.ValidFrom)
                .OrderByDescending(group => group.Key)
                .Select(group => new VerteilungData(
                    group.Key,
                    [.. group.OrderByDescending(beteiligung => beteiligung.SharePercent).Select(beteiligung => new Anteil(beteiligung.PersonId, beteiligung.SharePercent))])),
        ];
    }

    public static Beteiligung Create(Guid id, Guid mandantId, Guid personId, DateOnly validFrom, decimal sharePercent) =>
        new() { Id = id, MandantId = mandantId, PersonId = personId, ValidFrom = validFrom, SharePercent = sharePercent };
}
