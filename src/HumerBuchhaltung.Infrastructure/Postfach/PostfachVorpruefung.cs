using HumerBuchhaltung.Application.Postfach;

namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <summary>
/// One attachment as the pre-check sees it: what the mail says about it and the checked file. <see cref="Inhalt"/> can be
/// read from its start more than once (seekable); the pre-check leaves it at any position and never disposes it.
/// </summary>
internal sealed record PostfachVorpruefungDatei(string? Betreff, string? Absender, string? Dateiname, string Medientyp, Stream Inhalt);

/// <summary>
/// The pre-check „Beleg oder nicht“ for an attachment fetched from the mailbox of the open Mandant, before it is stored.
/// Never fails: whatever goes wrong, the attachment is taken over.
/// </summary>
internal sealed class PostfachVorpruefung
{
    public Task<PostfachVorpruefungErgebnis> PruefenAsync(PostfachVorpruefungDatei datei, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(datei);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(PostfachVorpruefungErgebnis.Uebernehmen);
    }
}
