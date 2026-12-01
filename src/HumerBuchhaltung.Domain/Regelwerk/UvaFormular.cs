namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>
/// The Kennzahlen of the U 30 of one year in the order of the form. Further Kennzahlen (for example
/// innergemeinschaftliche Erwerbe or Eigenverbrauch) are added here and in the Steuerschluessel that
/// feed them; the calculation and its callers stay unchanged.
/// </summary>
public sealed class UvaFormular
{
    private readonly Dictionary<string, UvaKennzahl> _byNummer;

    public UvaFormular(IReadOnlyList<UvaKennzahl> kennzahlen)
    {
        ArgumentNullException.ThrowIfNull(kennzahlen);
        Kennzahlen = [.. kennzahlen];

        var duplicate = Kennzahlen.GroupBy(kennzahl => kennzahl.Nummer, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
        {
            throw new ArgumentException($"Kennzahl {duplicate.Key} appears more than once in the form.", nameof(kennzahlen));
        }

        var results = Kennzahlen.Where(kennzahl => kennzahl.Role == UvaKennzahlRole.Ergebnis).ToList();
        if (results.Count != 1)
        {
            throw new ArgumentException("A form has exactly one Kennzahl with the role Ergebnis.", nameof(kennzahlen));
        }

        Ergebnis = results[0];
        _byNummer = Kennzahlen.ToDictionary(kennzahl => kennzahl.Nummer, StringComparer.Ordinal);
    }

    /// <summary>In the order of the form.</summary>
    public IReadOnlyList<UvaKennzahl> Kennzahlen { get; }

    /// <summary>The Kennzahl of the result (095).</summary>
    public UvaKennzahl Ergebnis { get; }

    public bool TryGet(string nummer, out UvaKennzahl kennzahl)
    {
        ArgumentNullException.ThrowIfNull(nummer);
        return _byNummer.TryGetValue(nummer, out kennzahl!);
    }

    public UvaKennzahl Get(string nummer) =>
        TryGet(nummer, out var kennzahl)
            ? kennzahl
            : throw new KeyNotFoundException($"The form has no Kennzahl {nummer}.");
}
