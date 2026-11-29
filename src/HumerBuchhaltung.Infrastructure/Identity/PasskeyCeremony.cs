using System.Text.Json;
using Microsoft.AspNetCore.Identity;

namespace HumerBuchhaltung.Infrastructure.Identity;

internal static class PasskeyCeremony
{
    /// <summary>
    /// Runs a passkey ceremony step on what the browser sent. Identity throws when the step has no
    /// challenge to answer (expired, already used, or never requested) or the answer cannot be read;
    /// for the caller that is simply a failure, and so is a request that sent no answer at all.
    /// </summary>
    public static async Task<T?> TryAsync<T>(string? credentialJson, Func<string, Task<T>> step)
        where T : class
    {
        if (credentialJson is null)
        {
            return null;
        }

        try
        {
            return await step(credentialJson);
        }
        catch (Exception exception) when (exception is InvalidOperationException or PasskeyException or JsonException)
        {
            return null;
        }
    }
}
