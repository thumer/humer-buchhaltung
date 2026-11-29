namespace HumerBuchhaltung.Domain.Stammdaten;

public enum KategorieKind
{
    Einnahme,
    Ausgabe,
}

/// <summary>Where a Kategorie ends up in a tax form of one year, for example E 6a, Kennzahl 9040, in 2026.</summary>
public sealed record KennzahlZuordnung(int Jahr, string Formular, string Kennzahl)
{
    public override string ToString() => $"{Jahr}: {Formular} {Kennzahl}";
}

public sealed record KategorieData(
    string? Name,
    KategorieKind? Kind,
    bool IsActive,
    int SortOrder,
    IReadOnlyList<KennzahlZuordnung>? Kennzahlen,
    string? Note,
    bool NichtAnsetzbar = false,
    string? Hinweis = null);

/// <summary>
/// What an Einnahme or Ausgabe is about ("Netzkosten", "Einspeisung"). Buchungen are sorted
/// by Kategorie, and each Kategorie says into which Kennzahl of which form it goes per year.
/// </summary>
public sealed class Kategorie : IStammdaten<Kategorie, KategorieData>
{
    private Kategorie()
    {
    }

    public Guid Id { get; private set; }

    public Guid MandantId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public KategorieKind Kind { get; private set; }

    public bool IsActive { get; private set; }

    public int SortOrder { get; private set; }

    public IReadOnlyList<KennzahlZuordnung> Kennzahlen { get; private set; } = [];

    public string? Note { get; private set; }

    /// <summary>
    /// Such costs are not entered in these books at all, for example own work of the partners.
    /// The Kategorie exists so that whoever looks for it learns why (<see cref="Hinweis"/>); a
    /// Buchung with it is refused by the service.
    /// </summary>
    public bool NichtAnsetzbar { get; private set; }

    /// <summary>Shown when the Kategorie is chosen, for example why it is not entered.</summary>
    public string? Hinweis { get; private set; }

    public string DisplayLabel => Name;

    /// <summary>Einnahmen before Ausgaben, then by the chosen order, then by name.</summary>
    public string SortKey => $"{(int)Kind}{SortOrder:D6}{Name}";

    public static IReadOnlyList<FieldError> Validate(KategorieData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var check = new Checker()
            .Required("name", data.Name, Limits.Name)
            .Defined("kind", data.Kind)
            .Range("sortOrder", data.SortOrder, 0, 100_000)
            .Optional("note", data.Note, Limits.Note)
            .Optional("hinweis", data.Hinweis, Limits.Note);

        var kennzahlen = data.Kennzahlen ?? [];
        foreach (var kennzahl in kennzahlen)
        {
            check.Year("kennzahlen", kennzahl.Jahr)
                .Required("kennzahlen", kennzahl.Formular, 20)
                .Required("kennzahlen", kennzahl.Kennzahl, 10);
        }

        // One form of one year gets a Kategorie into one Kennzahl only.
        if (kennzahlen.GroupBy(kennzahl => (kennzahl.Jahr, Formular: Checker.Clean(kennzahl.Formular))).Any(group => group.Count() > 1))
        {
            check.Add("kennzahlen", FieldErrorCode.Duplicate);
        }

        return check.Errors;
    }

    public static IReadOnlyList<Reference> References(KategorieData data) => [];

    public static Kategorie Create(Guid id, Guid mandantId, KategorieData data)
    {
        var category = new Kategorie { Id = id, MandantId = mandantId };
        category.Apply(data);
        return category;
    }

    public void Apply(KategorieData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        Name = Checker.Clean(data.Name) ?? string.Empty;
        Kind = data.Kind!.Value;
        IsActive = data.IsActive;
        SortOrder = data.SortOrder;
        Kennzahlen =
        [
            .. (data.Kennzahlen ?? [])
                .Select(kennzahl => new KennzahlZuordnung(kennzahl.Jahr, kennzahl.Formular.Trim(), kennzahl.Kennzahl.Trim()))
                .OrderBy(kennzahl => kennzahl.Jahr)
                .ThenBy(kennzahl => kennzahl.Formular, StringComparer.Ordinal),
        ];
        Note = Checker.Clean(data.Note);
        NichtAnsetzbar = data.NichtAnsetzbar;
        Hinweis = Checker.Clean(data.Hinweis);
    }

    public KategorieData ToData() => new(Name, Kind, IsActive, SortOrder, Kennzahlen, Note, NichtAnsetzbar, Hinweis);
}
