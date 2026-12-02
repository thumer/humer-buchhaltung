namespace HumerBuchhaltung.Infrastructure.Pruefung;

/// <summary>
/// Settings of the review by the language model (section <c>PruefDurchsicht</c>). The model itself is the one of the Assistent
/// with its settings; only what differs for a review is here.
/// </summary>
public sealed class PruefDurchsichtOptions
{
    public const string SectionName = "PruefDurchsicht";

    /// <summary>
    /// How long the one call of a review may take. Longer than a question of the chat (a review sends up to
    /// <see cref="Domain.Pruefung.PruefDurchsichtRegeln.MaxBuchungen"/> Buchungen and the model reasons over all of them), and
    /// below the 230 seconds after which App Service drops a request; the review would still end and be stored then, but the
    /// page would only learn it by asking again.
    /// </summary>
    public TimeSpan Zeitlimit { get; set; } = TimeSpan.FromSeconds(180);

    /// <summary>What is wrong with these settings; empty when they are usable. Checked at the start of the application.</summary>
    public IReadOnlyList<string> Fehler() =>
        Zeitlimit <= TimeSpan.Zero || Zeitlimit > TimeSpan.FromMinutes(10)
            ? ["PruefDurchsicht:Zeitlimit must be greater than zero and at most ten minutes."]
            : [];
}
