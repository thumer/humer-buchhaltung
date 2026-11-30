using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HumerBuchhaltung.Api.Stammdaten;

/// <summary>
/// The body of an update names the fields to change. A field it names is set to the value given,
/// <c>null</c> included, which empties it; a field it does not name keeps its stored value.
/// </summary>
/// <remarks>
/// Without this, an update would replace the whole record, and every field a caller does not know
/// would be reset to its default: a form that lacks a field, or the web app still open in a browser
/// from before a release that added one. That happened once (a Kategorie lost „nicht ansetzbar“ when
/// saved in the form); with this rule omission can no longer destroy data. The form sends every field
/// it shows, so for the form nothing changes.
/// </remarks>
internal static class StammdatenChanges
{
    private const string Malformed = "Dieser Wert hat nicht die erwartete Form.";

    /// <summary>Whether the named fields have values of the right kind. Returns the problem to answer with, or null.</summary>
    public static ValidationProblem? Check<TData>(JsonObject? changes, JsonSerializerOptions options)
    {
        if (changes is null)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["$"] = ["Die Anfrage enthält keine Angaben."] });
        }

        try
        {
            _ = changes.Deserialize<TData>(options);
            return null;
        }
        catch (JsonException exception)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { [exception.Path ?? "$"] = [Malformed] });
        }
    }

    /// <summary>The stored content with the named fields replaced. Call <see cref="Check{TData}"/> first.</summary>
    public static TData Apply<TData>(TData current, JsonObject changes, JsonSerializerOptions options)
    {
        var merged = JsonSerializer.SerializeToNode(current, options)?.AsObject()
            ?? throw new InvalidOperationException("Stored content serialized to nothing.");
        foreach (var (name, value) in changes)
        {
            // Names are matched as the serializer reads them, without regard to case.
            var stored = merged.Select(property => property.Key).FirstOrDefault(key => string.Equals(key, name, StringComparison.OrdinalIgnoreCase));
            if (stored is not null)
            {
                merged.Remove(stored);
            }

            merged[name] = value?.DeepClone();
        }

        return merged.Deserialize<TData>(options) ?? throw new InvalidOperationException("Merged content deserialized to nothing.");
    }
}
