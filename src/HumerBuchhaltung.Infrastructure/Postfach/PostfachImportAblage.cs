using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Postfach;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <summary>The mail an attachment came with, as it is recorded in the Mandant that gets its Beleg.</summary>
internal sealed record PostfachImportMail(
    string NachrichtKennung,
    DateTimeOffset EmpfangenAm,
    string? Absender,
    string? Betreff,
    DateTimeOffset AbgeholtAm,
    string AnhangKennung,
    string? Dateiname,
    long Groesse,
    PostfachBelegArt? Art);

/// <summary>The Beleg the file is in that Mandant; <see cref="Neu"/>: it was taken over just now (the recognition has to read it).</summary>
internal sealed record PostfachImportAbgelegt(Guid BelegId, bool Neu);

/// <summary>
/// Stores a file from the mailbox as a Beleg of a given Mandant – the way of a moved Beleg, of an attachment of a shared folder
/// and of one a person assigned. It runs in a unit of work of its own with only that Mandant open, whichever Mandant the
/// request was made through, and records the mail there without a folder (it lay in no folder of that Mandant).
/// </summary>
/// <remarks>
/// Repeating it is harmless: the same file is found again by its checksum, an existing mail row without a folder is reused,
/// and an attachment row that names the Beleg or the same attachment of that mail is not written twice. A Beleg from the
/// mailbox that no attachment names yet was stored by an attempt that broke off; it counts as taken over now.
/// </remarks>
internal static class PostfachImportAblage
{
    public static async Task<PostfachImportAbgelegt> InMandantAsync(
        IServiceScopeFactory scopes,
        Guid mandantId,
        Stream inhalt,
        string? dateiname,
        DateTimeOffset? eingegangenAm,
        PostfachImportMail? mail,
        PostfachZuordnungsart zuordnung,
        bool erkennen,
        CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var provider = scope.ServiceProvider;
        provider.GetRequiredService<MandantScope>().Open(mandantId);
        var abgelegt = await provider.GetRequiredService<IBelegService>().AusPostfachAblegenAsync(inhalt, dateiname, eingegangenAm, cancellationToken);
        if (abgelegt.Beleg is not { } beleg)
        {
            // The content was checked before; a refusal here means it changed underneath.
            throw new InvalidOperationException($"A file from the mailbox was refused by Mandant {mandantId} ({abgelegt.Failure}, {abgelegt.Problem}).");
        }

        if (mail is null)
        {
            return new PostfachImportAbgelegt(beleg.Id, false);
        }

        var context = provider.GetRequiredService<AppDbContext>();
        var nachricht = await context.Set<PostfachNachricht>()
            .FirstOrDefaultAsync(entry => entry.OrdnerId == null && entry.NachrichtKennung == mail.NachrichtKennung, cancellationToken);
        if (nachricht is null)
        {
            nachricht = PostfachNachricht.Create(Guid.CreateVersion7(), mandantId, null, mail.NachrichtKennung, mail.EmpfangenAm, mail.Absender, mail.Betreff, mail.AbgeholtAm);
            context.Add(nachricht);
        }
        else if (await context.Set<PostfachAnhang>().AnyAsync(
                     anhang => anhang.NachrichtId == nachricht.Id && (anhang.BelegId == beleg.Id || anhang.AnhangKennung == mail.AnhangKennung),
                     cancellationToken))
        {
            // An attempt before recorded it already.
            return new PostfachImportAbgelegt(beleg.Id, false);
        }

        var nr = (await context.Set<PostfachAnhang>().Where(anhang => anhang.NachrichtId == nachricht.Id).MaxAsync(anhang => (int?)anhang.Nr, cancellationToken) ?? 0) + 1;
        var schonDa = abgelegt.Duplicate
            && (beleg.Herkunft != Herkunft.Email || await context.Set<PostfachAnhang>().AnyAsync(anhang => anhang.BelegId == beleg.Id, cancellationToken));
        var zeile = PostfachAnhang.Create(
            Guid.CreateVersion7(),
            mandantId,
            nachricht.Id,
            nr,
            mail.AnhangKennung,
            mail.Dateiname,
            mail.Groesse,
            schonDa ? PostfachAnhangErgebnis.SchonVorhanden : PostfachAnhangErgebnis.Uebernommen,
            mail.Art,
            beleg.Id,
            zuordnung);
        if (!erkennen)
        {
            zeile.ErkennungEntfaellt();
        }

        context.Add(zeile);
        await context.SaveChangesAsync(cancellationToken);
        return new PostfachImportAbgelegt(beleg.Id, !schonDa && erkennen);
    }
}
