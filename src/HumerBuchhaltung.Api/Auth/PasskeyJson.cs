using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HumerBuchhaltung.Api.Auth;

/// <summary>
/// Passkey ceremonies pass JSON between the browser and the framework's passkey handling; the
/// application hands it through unchanged.
/// </summary>
internal static class PasskeyJson
{
    /// <summary>Options for the browser, already JSON, sent as they are.</summary>
    public static ContentHttpResult Answer(string json) => TypedResults.Content(json, "application/json");

    /// <summary>
    /// What the browser sent, as text. A request without the property binds to an empty element,
    /// whose text cannot be read: that is passed on as "nothing sent", which the service refuses.
    /// </summary>
    public static string? Credential(JsonElement credential) =>
        credential.ValueKind == JsonValueKind.Undefined ? null : credential.GetRawText();
}
