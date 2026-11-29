using System.Diagnostics;

namespace HumerBuchhaltung.Api;

/// <summary>
/// For the default arm when an endpoint maps a service outcome to an answer. Every outcome the
/// called method can return is mapped explicitly; anything else is a programming error and must
/// fail loudly as a 500, not turn into a plausible answer such as 401, which the web app would
/// take for "signed out".
/// </summary>
internal static class UnexpectedOutcome
{
    public static UnreachableException Of<T>(T outcome) =>
        new($"The service returned {outcome?.ToString() ?? "null"} ({typeof(T).Name}), which this endpoint does not map.");
}
