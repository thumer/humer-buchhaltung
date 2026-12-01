using System.Globalization;
using System.Text.Json;

namespace HumerBuchhaltung.Infrastructure.Assistent.Werkzeuge;

/// <summary>
/// Reads the arguments the model wrote, leniently in form and strictly in content: a number may come as text, but a
/// value that does not parse counts as missing, and texts are trimmed and kept short. Never throws on bad input.
/// </summary>
internal static class Argumente
{
    private const int MaxText = 200;

    public static string? Text(JsonElement argumente, string name, int maxLength = MaxText)
    {
        if (!TryGet(argumente, name, out var value))
        {
            return null;
        }

        var text = value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null,
        };
        text = text?.Trim();
        return string.IsNullOrEmpty(text) ? null : text.Length > maxLength ? text[..maxLength] : text;
    }

    public static int? Ganzzahl(JsonElement argumente, string name)
    {
        if (!TryGet(argumente, name, out var value))
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var zahl))
        {
            return zahl;
        }

        return value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out zahl) ? zahl : null;
    }

    public static decimal? Betrag(JsonElement argumente, string name)
    {
        if (!TryGet(argumente, name, out var value))
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var zahl))
        {
            return zahl;
        }

        return value.ValueKind == JsonValueKind.String && decimal.TryParse(value.GetString()?.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out zahl) ? zahl : null;
    }

    public static DateOnly? Datum(JsonElement argumente, string name) =>
        Text(argumente, name) is { } text && DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var datum) ? datum : null;

    public static bool? JaNein(JsonElement argumente, string name) =>
        TryGet(argumente, name, out var value)
            ? value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.String when bool.TryParse(value.GetString(), out var flag) => flag,
                _ => null,
            }
            : null;

    public static Guid? Kennung(JsonElement argumente, string name) =>
        Text(argumente, name, 64) is { } text && Guid.TryParse(text, out var id) && id != Guid.Empty ? id : null;

    /// <summary>A member of <typeparamref name="T"/> by its name, ignoring case; never a number.</summary>
    public static T? Wahl<T>(JsonElement argumente, string name)
        where T : struct, Enum =>
        Text(argumente, name, 40) is { } text && !char.IsAsciiDigit(text[0]) && Enum.TryParse<T>(text, ignoreCase: true, out var wert) && Enum.IsDefined(wert) ? wert : null;

    public static IEnumerable<JsonElement> Liste(JsonElement argumente, string name, int max) =>
        TryGet(argumente, name, out var value) && value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Object).Take(max) : [];

    /// <summary>The year asked for, else this year; null outside 2000 to 2100.</summary>
    public static int? Jahr(JsonElement argumente, DateOnly heute) =>
        (Ganzzahl(argumente, "jahr") ?? heute.Year) is var jahr and >= 2000 and <= 2100 ? jahr : null;

    /// <summary>Case- and accent-tolerant „contains“ for searching in names and texts.</summary>
    public static bool Enthaelt(string? text, string? suche) =>
        suche is null || (text is not null && CultureInfo.InvariantCulture.CompareInfo.IndexOf(text, suche, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0);

    private static bool TryGet(JsonElement argumente, string name, out JsonElement value)
    {
        value = default;
        return argumente.ValueKind == JsonValueKind.Object && argumente.TryGetProperty(name, out value) && value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined);
    }
}
