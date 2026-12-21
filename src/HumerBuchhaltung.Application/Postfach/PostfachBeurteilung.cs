namespace HumerBuchhaltung.Application.Postfach;

/// <summary>
/// One Mandant an attachment can belong to, as the judgement of an attachment sees it: its name and kind for the language
/// model, and the marks the application itself looks for in the text of the document (its name, its UID, the names of its
/// persons) before it believes the model.
/// </summary>
public sealed record PostfachFirma(Guid MandantId, string Name, string Art, IReadOnlyList<string> Merkmale);

/// <summary>
/// What the judgement of one attachment says: whether it is a Beleg, what kind, and which of the given Mandanten it
/// belongs to.
/// </summary>
/// <param name="Beurteilt">False when the language model was not asked or gave no usable answer; then nothing below says anything.</param>
/// <param name="Urteil">Whether it is a Beleg. A "no" that contradicts its own kind (a "no" to an invoice) counts as unsure.</param>
/// <param name="Art">What kind of document the model takes it for.</param>
/// <param name="MandantId">The Mandant the model named among those given; null when it named none or none were given.</param>
/// <param name="MandantBestaetigt">
/// True only when the text of the document itself carries a mark of that Mandant and of no other given one. The
/// application checks this, not the model: only then is a Mandant taken as certain.
/// </param>
public sealed record PostfachBeurteilung(bool Beurteilt, PostfachBelegUrteil Urteil, Domain.Postfach.PostfachBelegArt? Art, Guid? MandantId, bool MandantBestaetigt)
{
    /// <summary>No judgement: the model was not asked or did not answer.</summary>
    public static PostfachBeurteilung Keine { get; } = new(false, PostfachBelegUrteil.Unsicher, null, null, false);
}
