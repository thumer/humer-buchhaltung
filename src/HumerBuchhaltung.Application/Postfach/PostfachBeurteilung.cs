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
/// <param name="Beurteilt">False when the language model could not be asked right now; then nothing below says anything.</param>
/// <param name="Urteil">Whether it is a Beleg. A "no" that contradicts its own kind (a "no" to an invoice) counts as unsure.</param>
/// <param name="Art">What kind of document the model takes it for.</param>
/// <param name="MandantId">The Mandant the model named among those given; null when it named none or none were given.</param>
/// <param name="MandantBestaetigt">
/// True only when the text of the document itself carries a mark of that Mandant and of no other given one. The
/// application checks this, not the model: only then is a Mandant taken as certain.
/// </param>
/// <param name="OhneBezug">
/// True when it is probably no Beleg and has nothing to do with any of the given Mandanten: the model is unsure, names no kind
/// of Beleg and none of the Mandanten, and the text carries no mark of any of them. A shared folder drops it like a „no“; a
/// folder of one Mandant, sorted by a person, takes it over all the same.
/// </param>
public sealed record PostfachBeurteilung(
    bool Beurteilt,
    PostfachBelegUrteil Urteil,
    Domain.Postfach.PostfachBelegArt? Art,
    Guid? MandantId,
    bool MandantBestaetigt,
    bool OhneBezug = false)
{
    /// <summary>
    /// No judgement for now: the model was not asked or did not answer (not set up, not reachable, monthly limit). Asking
    /// again later can help, so a shared folder leaves the mail in the mailbox and looks at it again.
    /// </summary>
    public static PostfachBeurteilung Keine { get; } = new(false, PostfachBelegUrteil.Unsicher, null, null, false);

    /// <summary>
    /// This document cannot be judged, however often it is asked: its text is too large to read, the content filter of the
    /// service holds it back, or the answer to it is unusable. It counts as unsure, without a kind and without a Mandant –
    /// a folder of one Mandant takes it over, a shared folder lets a person decide. It must not count as
    /// <see cref="Keine"/>: one such document would keep a shared folder from ever being read further.
    /// </summary>
    public static PostfachBeurteilung Unbeurteilbar { get; } = new(true, PostfachBelegUrteil.Unsicher, null, null, false);
}
