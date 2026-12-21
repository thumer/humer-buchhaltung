using HumerBuchhaltung.Application.Postfach;

namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <summary>
/// How the Postfachimport asks for the judgement of an attachment („Beleg oder nicht“, and which firm). In operation it is
/// always <see cref="PostfachVorpruefung"/>; the seam exists so that tests can decide per attachment without a language model.
/// </summary>
internal interface IPostfachImportVorpruefung
{
    /// <summary>
    /// Never fails but for the caller's cancellation: without an answer it returns <see cref="PostfachBeurteilung.Keine"/>
    /// (see <see cref="PostfachVorpruefung.BeurteilenAsync"/>). The use of the language model counts for the Mandant open in
    /// the scope this is resolved from.
    /// </summary>
    Task<PostfachBeurteilung> BeurteilenAsync(PostfachVorpruefungDatei datei, IReadOnlyList<PostfachFirma> firmen, bool ohneTextFragen, CancellationToken cancellationToken);
}

/// <summary>The judgement of operation, passed on unchanged.</summary>
internal sealed class PostfachImportVorpruefung(PostfachVorpruefung vorpruefung) : IPostfachImportVorpruefung
{
    public Task<PostfachBeurteilung> BeurteilenAsync(PostfachVorpruefungDatei datei, IReadOnlyList<PostfachFirma> firmen, bool ohneTextFragen, CancellationToken cancellationToken) =>
        vorpruefung.BeurteilenAsync(datei, firmen, ohneTextFragen, cancellationToken);
}
