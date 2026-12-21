namespace HumerBuchhaltung.Application.Postfach;

/// <summary>
/// The place outside the database where the application keeps what gives access elsewhere (Azure Key Vault in operation,
/// the memory of the process in demo mode and tests). Nothing kept here is part of the backup.
/// </summary>
/// <remarks>
/// An implementation never writes a value into a log. When the store cannot be reached or refuses, it throws
/// <see cref="GeheimnisspeicherException"/>.
/// </remarks>
public interface IGeheimnisspeicher
{
    /// <summary>Whether a store is set up at all.</summary>
    bool IsAvailable { get; }

    /// <summary>Null when there is no secret of that name.</summary>
    Task<Geheimnis?> LesenAsync(string name, CancellationToken cancellationToken);

    /// <summary>Writes the secret, replacing an earlier value.</summary>
    Task SetzenAsync(string name, string wert, CancellationToken cancellationToken);

    /// <summary>Removes the secret for good, with every earlier value; nothing happens when there is none.</summary>
    Task EntfernenAsync(string name, CancellationToken cancellationToken);
}

/// <summary>A secret and when it was last written.</summary>
public sealed record Geheimnis(string Wert, DateTimeOffset? GeaendertAm)
{
    /// <summary>Never the value, also not by accident in a log or an exception.</summary>
    public override string ToString() => nameof(Geheimnis);
}

/// <summary>The secret store could not be reached or refused. <see cref="Code"/> is a short code, never a message with content.</summary>
public sealed class GeheimnisspeicherException : Exception
{
    public GeheimnisspeicherException()
        : this("unavailable")
    {
    }

    public GeheimnisspeicherException(string code)
        : base($"The secret store failed ({code}).")
    {
        Code = code;
    }

    public GeheimnisspeicherException(string code, Exception innerException)
        : base($"The secret store failed ({code}).", innerException)
    {
        Code = code;
    }

    public string Code { get; } = "unavailable";
}

/// <summary>The names of what the Postfachimport keeps in the secret store (letters, digits and dashes only).</summary>
public static class PostfachGeheimnisse
{
    /// <summary>The client secret of the app registration at Microsoft; set by a person, only read by the application.</summary>
    public const string MicrosoftClientSecret = "postfach-microsoft-client-secret";

    /// <summary>The client secret of the OAuth client at Google; set by a person, only read by the application.</summary>
    public const string GoogleClientSecret = "postfach-google-client-secret";

    /// <summary>The lasting access (refresh token) of one connection; written and removed by the application.</summary>
    public static string Token(Guid verbindungId) => $"postfach-token-{verbindungId:N}";
}
