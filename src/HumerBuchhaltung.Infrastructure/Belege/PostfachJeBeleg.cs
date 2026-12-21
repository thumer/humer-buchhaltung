using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Application.Postfach;
using HumerBuchhaltung.Domain.Postfach;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Belege;

/// <summary>The mail each Beleg was fetched with from the mailbox (<see cref="BelegInfo.Postfach"/>), read for a whole list at once.</summary>
internal static class PostfachJeBeleg
{
    /// <summary>
    /// The mail of each of <paramref name="belegIds"/>, by Beleg; a Beleg that came with no fetched mail is missing. When
    /// several mails name the same Beleg, the one it was taken over from counts, else the one fetched first. One query,
    /// within the open Mandant.
    /// </summary>
    /// <remarks>
    /// The hint at the Beleg: one that looks like a Beleg of another Mandant names that Mandant only when
    /// <paramref name="meineMandanten"/> holds it (the person works there), and then by <paramref name="namen"/>; else it says
    /// only that the firm may be wrong. One that the language model gave to this Mandant from a shared folder asks for a look
    /// while it is not booked (<paramref name="gebucht"/>: at a confirmed Buchung – a Vorschlag of the recognition does not
    /// count). A person who dismisses the hint ends both.
    /// </remarks>
    public static async Task<Dictionary<Guid, BelegPostfach>> LesenAsync(
        AppDbContext context,
        IReadOnlyCollection<Guid> belegIds,
        IReadOnlySet<Guid> gebucht,
        Func<CancellationToken, Task<IReadOnlyDictionary<Guid, string>>> meineMandanten,
        CancellationToken cancellationToken)
    {
        if (belegIds.Count == 0)
        {
            return [];
        }

        var ids = belegIds.Distinct().ToList();
        var gefunden = await context.Set<PostfachAnhang>().AsNoTracking()
            .Where(anhang => anhang.BelegId != null && ids.Contains(anhang.BelegId.Value))
            .Join(
                context.Set<PostfachNachricht>().AsNoTracking(),
                anhang => anhang.NachrichtId,
                nachricht => nachricht.Id,
                (anhang, nachricht) => new
                {
                    BelegId = anhang.BelegId!.Value,
                    anhang.Ergebnis,
                    anhang.Zuordnung,
                    anhang.HinweisMandantId,
                    nachricht.Absender,
                    nachricht.Betreff,
                    nachricht.EmpfangenAm,
                    nachricht.AbgeholtAm,
                })
            .ToListAsync(cancellationToken);
        IReadOnlyDictionary<Guid, string>? meine = null;
        if (gefunden.Any(entry => entry.HinweisMandantId is not null))
        {
            meine = await meineMandanten(cancellationToken);
        }

        return gefunden
            .GroupBy(entry => entry.BelegId)
            .ToDictionary(
                gruppe => gruppe.Key,
                gruppe =>
                {
                    var mail = gruppe
                        .OrderBy(entry => entry.Ergebnis == PostfachAnhangErgebnis.Uebernommen ? 0 : 1)
                        .ThenBy(entry => entry.AbgeholtAm)
                        .First();
                    var anderer = gruppe.Select(entry => entry.HinweisMandantId).FirstOrDefault(id => id is not null);
                    var (hinweis, hinweisMandantId) = anderer is { } andererId
                        ? meine is not null && meine.TryGetValue(andererId, out var name)
                            ? (PostfachTexte.AndereFirma(name), (Guid?)andererId)
                            : (PostfachTexte.VielleichtAndereFirma, null)
                        : mail.Zuordnung == PostfachZuordnungsart.Modell && !gebucht.Contains(gruppe.Key)
                            ? (PostfachTexte.VomModellZugeordnet, null)
                            : ((string?)null, (Guid?)null);
                    return new BelegPostfach(mail.Absender, mail.Betreff, mail.EmpfangenAm, mail.Zuordnung, hinweis, hinweisMandantId);
                });
    }
}
