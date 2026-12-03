namespace HumerBuchhaltung.Domain.Regelwerk;

/// <summary>Reading the stable code of a <see cref="VeranlagungZeile"/> as it is stored and sent (the name of the member).</summary>
public static class VeranlagungZeilen
{
    /// <summary>The lines a piece of work equipment can be in (<see cref="Veranlagung.VeranlagungArbeitsmittel"/>).</summary>
    public static IReadOnlyList<VeranlagungZeile> Arbeitsmittel { get; } =
        [VeranlagungZeile.DigitaleArbeitsmittel, VeranlagungZeile.Arbeitsmittel, VeranlagungZeile.ErgonomischesMobiliar];

    /// <summary>
    /// The line named exactly by <paramref name="code"/> (blanks around it ignored); false for anything else, numbers and
    /// other spellings included, so that a code means the same everywhere.
    /// </summary>
    public static bool TryParse(string? code, out VeranlagungZeile zeile)
    {
        var text = code?.Trim();
        zeile = default;
        if (string.IsNullOrEmpty(text) || !Enum.GetNames<VeranlagungZeile>().Contains(text, StringComparer.Ordinal))
        {
            return false;
        }

        zeile = Enum.Parse<VeranlagungZeile>(text);
        return true;
    }
}
