using HumerBuchhaltung.Domain.Postfach;

namespace HumerBuchhaltung.Application.Postfach;

/// <summary>
/// What the pre-check found for one attachment from the mailbox. Only a clear „no Beleg“ holds an attachment back
/// (<see cref="Zurueckhalten"/>); unsure, not asked or any failure takes it over. <see cref="Art"/>: what the pre-check
/// took it for, null when it was not asked or gave no usable answer.
/// </summary>
public sealed record PostfachVorpruefungErgebnis(bool Zurueckhalten, PostfachBelegArt? Art)
{
    /// <summary>Not asked, or no usable answer: the attachment is taken over.</summary>
    public static PostfachVorpruefungErgebnis Uebernehmen { get; } = new(false, null);
}
