namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>
/// The member states of the European Union by their ISO country code, as the Stammdaten of a Geschäftspartner store the
/// country. A purchase from another member state is usually an innergemeinschaftlicher Erwerb. Greece is „GR“ here (its
/// UID prefix is „EL“); Northern Ireland („XI“) is not listed, it is no member state.
/// </summary>
public static class EuMitgliedstaaten
{
    private static readonly HashSet<string> Codes = new(StringComparer.OrdinalIgnoreCase)
    {
        "AT", "BE", "BG", "CY", "CZ", "DE", "DK", "EE", "ES", "FI", "FR", "GR", "HR", "HU", "IE", "IT", "LT", "LU", "LV", "MT", "NL", "PL", "PT", "RO", "SE", "SI", "SK",
    };

    /// <summary>Whether <paramref name="land"/> is a member state other than Austria.</summary>
    public static bool IstAndererMitgliedstaat(string? land) =>
        land is { Length: 2 } code && Codes.Contains(code) && !string.Equals(code, "AT", StringComparison.OrdinalIgnoreCase);
}
