namespace HumerBuchhaltung.Infrastructure.Belege.Erkennung;

/// <summary>
/// Settings of the Belegerkennung (section <c>Belegerkennung</c>). Without <see cref="Enabled"/> and an
/// <see cref="Endpoint"/> the feature is off. There is no key: the application signs in with its
/// managed identity in Azure and with the developer's sign-in locally.
/// </summary>
public sealed class BelegerkennungOptions
{
    public const string SectionName = "Belegerkennung";

    public bool Enabled { get; set; }

    /// <summary>The endpoint of the Foundry resource, for example <c>https://name.cognitiveservices.azure.com/</c>.</summary>
    public string? Endpoint { get; set; }

    /// <summary>The analyzer the application creates and uses; its field schema ships with the application.</summary>
    public string AnalyzerId { get; set; } = "humerBeleg";

    public string ApiVersion { get; set; } = "2025-11-01";

    /// <summary>
    /// Where the service may process content: <c>geography</c>, <c>dataZone</c> (EU) or <c>global</c>.
    /// The default of the service is <c>global</c>, so it is always sent.
    /// </summary>
    public string ProcessingLocation { get; set; } = "dataZone";

    /// <summary>The name of the chat model the analyzer uses (must be one Content Understanding supports).</summary>
    public string CompletionModel { get; set; } = "gpt-5.4-mini";

    /// <summary>The name of its deployment in the resource.</summary>
    public string CompletionDeployment { get; set; } = "gpt-5.4-mini";

    public string EmbeddingModel { get; set; } = "text-embedding-3-large";

    public string EmbeddingDeployment { get; set; } = "text-embedding-3-large";

    /// <summary>The most pages one recognition reads; longer documents are refused before they are sent (costs are per page).</summary>
    public int MaxSeiten { get; set; } = 10;

    /// <summary>How long one recognition may take in all, sending and waiting for the result.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(120);

    public bool IsConfigured =>
        Enabled
        && Uri.TryCreate(Endpoint, UriKind.Absolute, out var endpoint)
        && endpoint.Scheme == Uri.UriSchemeHttps
        && !string.IsNullOrWhiteSpace(AnalyzerId);
}
