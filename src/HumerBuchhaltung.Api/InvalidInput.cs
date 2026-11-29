using Microsoft.AspNetCore.Http.HttpResults;

namespace HumerBuchhaltung.Api;

/// <summary>
/// The answer to input that was not taken: a validation problem with German sentences per field,
/// which the web app shows next to the fields.
/// </summary>
internal static class InvalidInput
{
    private const string NotTaken = "Die Eingabe wurde nicht übernommen.";

    /// <summary>One sentence for the one field that has to change.</summary>
    public static ValidationProblem Field(string field, string message) => WithTitle(NotTaken, field, message);

    /// <summary>Sentences for several fields.</summary>
    public static ValidationProblem Fields(IDictionary<string, string[]> errors) =>
        TypedResults.ValidationProblem(errors, title: NotTaken);

    /// <summary>For a title that says what did not happen, for example "Das Passwort wurde nicht geändert."</summary>
    public static ValidationProblem WithTitle(string title, string field, params string[] messages) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = messages }, title: title);
}
