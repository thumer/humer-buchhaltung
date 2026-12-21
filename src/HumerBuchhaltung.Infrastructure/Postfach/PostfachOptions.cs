namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <summary>
/// Settings of the Postfachimport (section <c>Postfach</c>). Without <see cref="Enabled"/> and a
/// <see cref="KeyVaultUri"/> nothing is fetched and the administration says so. There is no secret here: the client
/// secrets and the tokens lie in the Key Vault, which the application reaches with its managed identity.
/// </summary>
public sealed class PostfachOptions
{
    public const string SectionName = "Postfach";

    public bool Enabled { get; set; }

    /// <summary>The address of the Key Vault, for example <c>https://kv-name.vault.azure.net/</c>.</summary>
    public string? KeyVaultUri { get; set; }

    /// <summary>How often the folders of all Mandanten are read in the background; 0 switches the background run off.</summary>
    public int AbholenAlleMinuten { get; set; } = 15;

    /// <summary>The most new mails one run takes from one folder; the next run continues.</summary>
    public int MaxNachrichtenJeLauf { get; set; } = 50;

    /// <summary>The most mails of one folder (from its „Abholen ab“ on) one run lists to find the new ones.</summary>
    public int MaxNachrichtenJeOrdner { get; set; } = 5_000;

    /// <summary>The most attachments taken from one mail; further ones are listed as not taken over.</summary>
    public int MaxAnhaengeJeNachricht { get; set; } = 10;

    /// <summary>The most fetched Belege the Belegerkennung reads for a Mandant in a month; further ones wait for a person.</summary>
    public int MonatslimitErkennungen { get; set; } = 200;

    /// <summary>Whether the cheap language model decides „Beleg oder nicht“ before an attachment is stored.</summary>
    public bool Vorpruefung { get; set; } = true;

    /// <summary>How long one request to a mailbox may take.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(100);

    public PostfachMicrosoftOptions Microsoft { get; set; } = new();

    public PostfachGoogleOptions Google { get; set; } = new();

    public bool IsConfigured =>
        Enabled
        && Uri.TryCreate(KeyVaultUri, UriKind.Absolute, out var vault)
        && vault.Scheme == Uri.UriSchemeHttps;

    /// <summary>What is wrong with these settings; empty when they are usable. Checked at the start of the application.</summary>
    public IReadOnlyList<string> Fehler()
    {
        var fehler = new List<string>();
        if (Enabled && !IsConfigured)
        {
            fehler.Add("Postfach:Enabled needs an https KeyVaultUri.");
        }

        if (AbholenAlleMinuten < 0)
        {
            fehler.Add("Postfach:AbholenAlleMinuten must not be negative (0 switches the background run off).");
        }

        void Positiv(string name, double wert)
        {
            if (wert <= 0)
            {
                fehler.Add($"Postfach:{name} must be greater than zero.");
            }
        }

        Positiv(nameof(MaxNachrichtenJeLauf), MaxNachrichtenJeLauf);
        Positiv(nameof(MaxNachrichtenJeOrdner), MaxNachrichtenJeOrdner);
        Positiv(nameof(MaxAnhaengeJeNachricht), MaxAnhaengeJeNachricht);
        Positiv(nameof(MonatslimitErkennungen), MonatslimitErkennungen);
        Positiv(nameof(Timeout), Timeout.TotalSeconds);
        if (string.IsNullOrWhiteSpace(Microsoft.Authority) || Microsoft.Authority.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not '-' and not '.'))
        {
            fehler.Add("Postfach:Microsoft:Authority must be consumers, common, organizations or a tenant.");
        }

        if (!PostfachResponseMode.IsValid(Microsoft.ResponseMode))
        {
            fehler.Add("Postfach:Microsoft:ResponseMode must be fragment or query.");
        }

        if (!PostfachResponseMode.IsValid(Google.ResponseMode))
        {
            fehler.Add("Postfach:Google:ResponseMode must be fragment or query.");
        }

        return fehler;
    }
}

/// <summary>
/// How a provider hands the code back to the return page: in the fragment of the address (the default, so the code never
/// reaches a server log or the telemetry) or in its query. The return page reads both; <c>query</c> is the way out should a
/// provider ignore or refuse the fragment for this flow.
/// </summary>
public static class PostfachResponseMode
{
    public const string Fragment = "fragment";

    public const string Query = "query";

    public static bool IsValid(string? mode) => mode is Fragment or Query;
}

/// <summary>The app registration at Microsoft. The client ID is no secret; the client secret lies in the Key Vault.</summary>
public sealed class PostfachMicrosoftOptions
{
    public string? ClientId { get; set; }

    /// <summary>
    /// Who may sign in: <c>consumers</c> (personal Microsoft accounts, the default), <c>common</c> (also work accounts),
    /// <c>organizations</c> or one tenant.
    /// </summary>
    public string Authority { get; set; } = "consumers";

    /// <summary>Sent as <c>response_mode</c>: <c>fragment</c> (default) or <c>query</c>; see <see cref="PostfachResponseMode"/>.</summary>
    public string ResponseMode { get; set; } = PostfachResponseMode.Fragment;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ClientId);
}

/// <summary>The OAuth client at Google. The client ID is no secret; the client secret lies in the Key Vault.</summary>
public sealed class PostfachGoogleOptions
{
    public string? ClientId { get; set; }

    /// <summary>
    /// Sent as <c>response_mode</c>: <c>fragment</c> (default) or <c>query</c>; see <see cref="PostfachResponseMode"/>. Google's
    /// guide for web server applications does not name the parameter (its discovery document lists both modes), so the
    /// first real sign-in shows whether the fragment holds.
    /// </summary>
    public string ResponseMode { get; set; } = PostfachResponseMode.Fragment;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ClientId);
}
