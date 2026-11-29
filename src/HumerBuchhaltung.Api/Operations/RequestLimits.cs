namespace HumerBuchhaltung.Api.Operations;

internal static class RequestLimits
{
    /// <summary>Enough for every JSON request the application knows.</summary>
    public const long DefaultBodyBytes = 1 * 1024 * 1024;

    /// <summary>A seed file with several Mandanten and all their master data.</summary>
    public const long ImportBodyBytes = 5 * 1024 * 1024;
}
