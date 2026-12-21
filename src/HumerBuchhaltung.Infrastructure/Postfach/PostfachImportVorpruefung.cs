using HumerBuchhaltung.Application.Postfach;

namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <summary>
/// How the Postfachimport asks the pre-check „Beleg oder nicht“. In operation it is always <see cref="PostfachVorpruefung"/>;
/// the seam exists so that tests can decide per attachment without a language model.
/// </summary>
internal interface IPostfachImportVorpruefung
{
    /// <summary>Never fails: whatever goes wrong, the attachment is taken over (see <see cref="PostfachVorpruefung"/>).</summary>
    Task<PostfachVorpruefungErgebnis> PruefenAsync(PostfachVorpruefungDatei datei, CancellationToken cancellationToken);
}

/// <summary>The pre-check of operation, passed on unchanged.</summary>
internal sealed class PostfachImportVorpruefung(PostfachVorpruefung vorpruefung) : IPostfachImportVorpruefung
{
    public Task<PostfachVorpruefungErgebnis> PruefenAsync(PostfachVorpruefungDatei datei, CancellationToken cancellationToken) =>
        vorpruefung.PruefenAsync(datei, cancellationToken);
}
