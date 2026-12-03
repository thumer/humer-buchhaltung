using System.Collections.Frozen;

namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>
/// The rule sets per Veranlagungsjahr. Built once and never changed; a year without a rule set
/// is an error (<see cref="RegelwerkNotFoundException"/>), never a fallback to a neighbouring year.
/// A new year gets its own class next to <see cref="Regelwerk2027"/> and its own tests; nothing else in the application
/// lists years, everything asks <see cref="Jahre"/> and <see cref="Exists"/>.
/// </summary>
public static class Regelwerke
{
    private static readonly FrozenDictionary<int, Jahresregelwerk> ByJahr =
        new[] { Regelwerk2024.Create(), Regelwerk2025.Create(), Regelwerk2026.Create(), Regelwerk2027.Create() }.ToFrozenDictionary(regelwerk => regelwerk.Jahr);

    /// <summary>The years that have a rule set, ascending.</summary>
    public static IReadOnlyList<int> Jahre { get; } = [.. ByJahr.Keys.Order()];

    public static bool Exists(int jahr) => ByJahr.ContainsKey(jahr);

    /// <summary>The first year after the last one with a rule set: the year the next rule set has to be built for.</summary>
    public static int ErstesJahrOhne => Jahre[^1] + 1;

    /// <summary>The rule set of the Veranlagungsjahr; throws <see cref="RegelwerkNotFoundException"/> for a year without one.</summary>
    public static Jahresregelwerk ForJahr(int jahr) =>
        ByJahr.TryGetValue(jahr, out var regelwerk)
            ? regelwerk
            : throw new RegelwerkNotFoundException(jahr, Jahre);
}
