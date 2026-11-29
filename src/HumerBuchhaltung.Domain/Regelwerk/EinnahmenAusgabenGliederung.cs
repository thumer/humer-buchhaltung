using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>
/// One line of the Einnahmen-Ausgaben-Rechnung ("Erlöse", "Instandhaltung"). Each Kategorie feeds
/// one line per year; the code is stable and stored with the Kategorie.
/// </summary>
public sealed record Auswertungszeile
{
    public Auswertungszeile(string code, KategorieKind kind, string label, string explanation)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        ArgumentException.ThrowIfNullOrWhiteSpace(explanation);
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }

        Code = code;
        Kind = kind;
        Label = label;
        Explanation = explanation;
    }

    /// <summary>Stable code: Erloese, Instandhaltung, Abschreibung …</summary>
    public string Code { get; }

    /// <summary>Whether the line sums Einnahmen or Ausgaben.</summary>
    public KategorieKind Kind { get; }

    /// <summary>German heading as in the familiar workbook.</summary>
    public string Label { get; }

    /// <summary>One German sentence what belongs into this line.</summary>
    public string Explanation { get; }
}

/// <summary>The lines of the Einnahmen-Ausgaben-Rechnung of a year, Einnahmen first, in the order shown.</summary>
public sealed class EinnahmenAusgabenGliederung
{
    private readonly Dictionary<string, Auswertungszeile> _byCode;

    public EinnahmenAusgabenGliederung(IReadOnlyList<Auswertungszeile> zeilen)
    {
        ArgumentNullException.ThrowIfNull(zeilen);
        Zeilen = [.. zeilen];
        var duplicate = Zeilen.GroupBy(zeile => zeile.Code, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
        {
            throw new ArgumentException($"Auswertungszeile {duplicate.Key} appears more than once.", nameof(zeilen));
        }

        _byCode = Zeilen.ToDictionary(zeile => zeile.Code, StringComparer.Ordinal);
    }

    public IReadOnlyList<Auswertungszeile> Zeilen { get; }

    public bool TryGet(string code, out Auswertungszeile zeile)
    {
        ArgumentNullException.ThrowIfNull(code);
        return _byCode.TryGetValue(code, out zeile!);
    }

    public Auswertungszeile Get(string code) =>
        TryGet(code, out var zeile)
            ? zeile
            : throw new KeyNotFoundException($"There is no Auswertungszeile {code}.");

    /// <summary>
    /// Whether a Kategorie of <paramref name="kind"/> may feed the line <paramref name="code"/>: the line exists
    /// in this year and sums the same side (an Ausgabe never feeds a line of Einnahmen).
    /// </summary>
    public bool Accepts(KategorieKind kind, string code) =>
        TryGet(code, out var zeile) && zeile.Kind == kind;
}
