using System.Globalization;
using System.Text;

namespace HumerBuchhaltung.Uebernahme;

/// <summary>
/// The form of a name used to match it with a Geschäftspartner: lower case, umlauts and ß written
/// out, punctuation and repeated spaces removed. "Muster  GmbH," and "muster gmbh" are the same.
/// </summary>
internal static class PartnerName
{
    public static string Normalize(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var builder = new StringBuilder(name.Length);
        var space = false;
        foreach (var character in name.Trim().ToLower(CultureInfo.InvariantCulture))
        {
            var replacement = character switch
            {
                'ä' => "ae",
                'ö' => "oe",
                'ü' => "ue",
                'ß' => "ss",
                _ when char.IsLetterOrDigit(character) => character.ToString(),
                '&' or '+' => character.ToString(),
                _ => null,
            };

            if (replacement is null)
            {
                space = builder.Length > 0;
                continue;
            }

            if (space)
            {
                builder.Append(' ');
                space = false;
            }

            builder.Append(replacement);
        }

        return builder.ToString();
    }
}
