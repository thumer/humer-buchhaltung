using HumerBuchhaltung.Application.Assistent;

namespace HumerBuchhaltung.Infrastructure.Assistent;

/// <summary>
/// Settings of the Assistent (section <c>Assistent</c>). Without <see cref="Enabled"/> and an <see cref="Endpoint"/> the
/// model is not set up and the Assistent says so. There is no key: the application signs in with its managed identity in
/// Azure and with the developer's sign-in locally.
/// </summary>
public sealed class AssistentOptions
{
    public const string SectionName = "Assistent";

    public bool Enabled { get; set; }

    /// <summary>
    /// The Azure OpenAI endpoint of the Foundry resource, for example <c>https://name.openai.azure.com/</c>; the application
    /// calls <c>openai/v1/responses</c> below it.
    /// </summary>
    public string? Endpoint { get; set; }

    /// <summary>The name of the model deployment (the <c>model</c> of every request).</summary>
    public string Deployment { get; set; } = "gpt-6.1-sol";

    /// <summary>The deployment that makes the vectors of the Steuerwissen (<c>text-embedding-3-large</c> of the same resource).</summary>
    public string EmbeddingDeployment { get; set; } = "text-embedding-3-large";

    /// <summary>The length of a vector; text-embedding-3-large gives 3,072 and shortens on request. 1,024 keeps the rows small.</summary>
    public int EmbeddingDimensionen { get; set; } = 1024;

    /// <summary>
    /// The most tokens a month for what belongs to no Mandant: preparing the general Unterlagen. Its own limit, so that
    /// uploading a long instruction never uses up the limit of a Mandant.
    /// </summary>
    public long MonatslimitTokensAllgemein { get; set; } = 5_000_000;

    /// <summary>
    /// The most tokens a Mandant may use in a month for its Steuerwissen (the vectors of its Unterlagen and of the questions
    /// searched). Its own limit beside <see cref="MonatslimitTokens"/>, so that an uploaded book never blocks the chat.
    /// </summary>
    public long MonatslimitTokensSteuerwissen { get; set; } = 3_000_000;

    /// <summary>
    /// Whether a scanned PDF (no text layer) is read by the text recognition of the Belegerkennung resource (section
    /// <c>Belegerkennung</c>: endpoint, API version, processing location). Without that resource it is off anyway.
    /// </summary>
    public bool TexterkennungEnabled { get; set; } = true;

    /// <summary>
    /// The prebuilt analyzer that reads scans: <c>prebuilt-layout</c> (headings and tables, „Document Standard“) or the
    /// cheaper <c>prebuilt-read</c> (lines only, „Document Basic“). Neither needs a language model.
    /// </summary>
    public string TexterkennungAnalyzer { get; set; } = "prebuilt-layout";

    /// <summary>The most pages one scan may have; a longer one is refused at the upload, before anything is sent.</summary>
    public int TexterkennungMaxSeiten { get; set; } = 200;

    /// <summary>How long one recognition may take in all, sending and waiting for the result.</summary>
    public TimeSpan TexterkennungTimeout { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>The most pages of scans a Mandant may have read in a month.</summary>
    public int MonatslimitSeitenTexterkennung { get; set; } = 500;

    /// <summary>The most pages of scanned general Unterlagen read in a month, for all of them together.</summary>
    public int MonatslimitSeitenTexterkennungAllgemein { get; set; } = 1_000;

    /// <summary>The scope of the Entra token. The REST reference of the v1 API names this one; the Foundry pages name <c>https://ai.azure.com/.default</c>.</summary>
    public string Scope { get; set; } = "https://cognitiveservices.azure.com/.default";

    /// <summary>
    /// How much the model reasons before it answers: <c>low</c>, <c>medium</c>, <c>high</c> (gpt-6.1-sol refuses <c>none</c>).
    /// <c>medium</c>, because tax advice weighs several results against each other.
    /// </summary>
    public string ReasoningEffort { get; set; } = "medium";

    /// <summary>The most tokens one call may write, its reasoning included.</summary>
    public int MaxAusgabeTokens { get; set; } = 16_000;

    /// <summary>How long one call may take.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(120);

    /// <summary>How long one answer may take in all, every round of tools included; advice takes several rounds.</summary>
    public TimeSpan Gesamtzeit { get; set; } = TimeSpan.FromSeconds(300);

    /// <summary>The most rounds of tool calls one answer may take; the last round must answer in text.</summary>
    public int MaxRunden { get; set; } = 6;

    /// <summary>The most tool calls one round may run.</summary>
    public int MaxAufrufeJeRunde { get; set; } = 8;

    /// <summary>The most characters of one tool result the model gets; a longer one is cut with a note.</summary>
    public int MaxErgebnisZeichen { get; set; } = 16_000;

    /// <summary>The most earlier messages of a thread the model reads with a question; older ones are left out with a note.</summary>
    public int MaxVerlaufNachrichten { get; set; } = 20;

    /// <summary>The most characters of earlier messages the model reads with a question.</summary>
    public int MaxVerlaufZeichen { get; set; } = 24_000;

    /// <summary>
    /// The most tokens (input and output) a Mandant may use in a month. Reached, the Assistent answers with a sentence and
    /// sends nothing outside. Careful by default: about a hundred questions with a few rounds of tools.
    /// </summary>
    public long MonatslimitTokens { get; set; } = 2_000_000;

    /// <summary>Prices per million tokens for the estimate in euro; without them the page shows tokens only.</summary>
    public AssistentPreisOptions? Preise { get; set; }

    /// <summary>
    /// The deployment of the cheap model (<see cref="Domain.Assistent.ModellStufe.Guenstig"/>), for small decisions made in
    /// great number: whether an attachment from the mailbox is a Beleg. Empty: requests of the cheap tier go to
    /// <see cref="Deployment"/> with <see cref="ReasoningEffort"/>, are priced like it, and still count against
    /// <see cref="MonatslimitTokensPostfach"/>.
    /// </summary>
    public string GuenstigesDeployment { get; set; } = string.Empty;

    /// <summary>
    /// The <c>reasoning.effort</c> of requests to <see cref="GuenstigesDeployment"/>. The cheap model takes <c>none</c> and
    /// would otherwise be charged for reasoning; the deployment of the Assistent refuses <c>none</c>, so the two are apart.
    /// </summary>
    public string GuenstigerReasoningEffort { get; set; } = "none";

    /// <summary>
    /// The most tokens (input and output) of the cheap tier a Mandant may use in a month. Its own limit beside
    /// <see cref="MonatslimitTokens"/>, so that fetching the mailbox never blocks the chat and the chat never the fetching.
    /// </summary>
    public long MonatslimitTokensPostfach { get; set; } = 500_000;

    /// <summary>Prices of <see cref="GuenstigesDeployment"/> per million tokens; the prices of vectors and pages play no part there.</summary>
    public AssistentPreisOptions? GuenstigePreise { get; set; }

    /// <summary>Whether a deployment of its own answers the cheap tier.</summary>
    internal bool GuenstigEingerichtet => !string.IsNullOrWhiteSpace(GuenstigesDeployment);

    public bool IsConfigured =>
        Enabled
        && Uri.TryCreate(Endpoint, UriKind.Absolute, out var endpoint)
        && endpoint.Scheme == Uri.UriSchemeHttps
        && !string.IsNullOrWhiteSpace(Deployment);

    /// <summary>What is wrong with these settings; empty when they are usable. Checked at the start of the application.</summary>
    public IReadOnlyList<string> Fehler()
    {
        var fehler = new List<string>();
        if (Enabled && !IsConfigured)
        {
            fehler.Add("Assistent:Enabled needs an https Endpoint and a Deployment.");
        }

        void Positiv(string name, double wert)
        {
            if (wert <= 0)
            {
                fehler.Add($"Assistent:{name} must be greater than zero.");
            }
        }

        Positiv(nameof(MaxAusgabeTokens), MaxAusgabeTokens);
        Positiv(nameof(Timeout), Timeout.TotalSeconds);
        Positiv(nameof(Gesamtzeit), Gesamtzeit.TotalSeconds);
        Positiv(nameof(MaxRunden), MaxRunden);
        Positiv(nameof(MaxAufrufeJeRunde), MaxAufrufeJeRunde);
        Positiv(nameof(MaxErgebnisZeichen), MaxErgebnisZeichen);
        Positiv(nameof(MaxVerlaufNachrichten), MaxVerlaufNachrichten);
        Positiv(nameof(MaxVerlaufZeichen), MaxVerlaufZeichen);
        Positiv(nameof(MonatslimitTokens), MonatslimitTokens);
        Positiv(nameof(MonatslimitTokensAllgemein), MonatslimitTokensAllgemein);
        Positiv(nameof(MonatslimitTokensSteuerwissen), MonatslimitTokensSteuerwissen);
        Positiv(nameof(MonatslimitTokensPostfach), MonatslimitTokensPostfach);
        Positiv(nameof(EmbeddingDimensionen), EmbeddingDimensionen);
        Positiv(nameof(TexterkennungMaxSeiten), TexterkennungMaxSeiten);
        Positiv(nameof(TexterkennungTimeout), TexterkennungTimeout.TotalSeconds);
        Positiv(nameof(MonatslimitSeitenTexterkennung), MonatslimitSeitenTexterkennung);
        Positiv(nameof(MonatslimitSeitenTexterkennungAllgemein), MonatslimitSeitenTexterkennungAllgemein);
        if (TexterkennungAnalyzer is not ("prebuilt-layout" or "prebuilt-read"))
        {
            fehler.Add("Assistent:TexterkennungAnalyzer must be prebuilt-layout or prebuilt-read.");
        }

        if (string.IsNullOrWhiteSpace(EmbeddingDeployment))
        {
            fehler.Add("Assistent:EmbeddingDeployment must not be empty.");
        }
        if (string.IsNullOrWhiteSpace(Scope) || string.IsNullOrWhiteSpace(ReasoningEffort))
        {
            fehler.Add("Assistent:Scope and Assistent:ReasoningEffort must not be empty.");
        }

        if (Preise is { } preise && (preise.EingabeJeMillion < 0 || preise.GecachteEingabeJeMillion < 0 || preise.AusgabeJeMillion < 0 || preise.EinbettungJeMillion < 0 || preise.TexterkennungJeTausendSeiten < 0))
        {
            fehler.Add("Assistent:Preise must not be negative.");
        }

        if (string.IsNullOrWhiteSpace(GuenstigerReasoningEffort))
        {
            fehler.Add("Assistent:GuenstigerReasoningEffort must not be empty.");
        }

        if (GuenstigePreise is { } guenstig && (guenstig.EingabeJeMillion < 0 || guenstig.GecachteEingabeJeMillion < 0 || guenstig.AusgabeJeMillion < 0))
        {
            fehler.Add("Assistent:GuenstigePreise must not be negative.");
        }

        return fehler;
    }

    internal AssistentPreise? PreiseOderNichts => Gueltig(Preise);

    /// <summary>
    /// The prices of the tokens of the cheap tier: those of <see cref="GuenstigesDeployment"/>; without a deployment of its own
    /// the standard prices, because the standard deployment answered. Null when the cheap deployment has no prices: the
    /// estimate in euro then covers only what has a price.
    /// </summary>
    internal AssistentPreise? GuenstigePreiseOderNichts => GuenstigEingerichtet ? Gueltig(GuenstigePreise) : PreiseOderNichts;

    private static AssistentPreise? Gueltig(AssistentPreisOptions? preise) =>
        preise is { EingabeJeMillion: > 0m, AusgabeJeMillion: > 0m, Stand.Length: > 0 }
            ? new AssistentPreise(preise.EingabeJeMillion, preise.GecachteEingabeJeMillion, preise.AusgabeJeMillion, preise.Stand, preise.EinbettungJeMillion, preise.TexterkennungJeTausendSeiten)
            : null;
}

/// <summary>Prices of the deployment as read from Azure, with the day and the source; they change, so they are a setting.</summary>
public sealed class AssistentPreisOptions
{
    public decimal EingabeJeMillion { get; set; }

    public decimal GecachteEingabeJeMillion { get; set; }

    public decimal AusgabeJeMillion { get; set; }

    /// <summary>
    /// The price of the vectors (text-embedding-3-large) per million tokens. By default the Azure list price of
    /// 0.13 US dollars, about 0.12 euro – to be checked against the price list like the others.
    /// </summary>
    public decimal EinbettungJeMillion { get; set; } = 0.12m;

    /// <summary>
    /// The price of text recognition per thousand pages. By default the Azure retail price of „Doc Content Extraction
    /// Standard Pages“ (prebuilt-layout) in Sweden Central, 4.5577 euro, read on 02.12.2026; prebuilt-read („Basic
    /// Pages“) costs 0.9115 euro.
    /// </summary>
    public decimal TexterkennungJeTausendSeiten { get; set; } = 4.56m;

    /// <summary>„Azure-Preise vom 01.12.2026 (Sweden Central, Data Zone Standard)“.</summary>
    public string Stand { get; set; } = string.Empty;
}
