using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// Data shaped as the earlier rules stored it (docs/AENDERN-STATT-STORNO.md): a Storno of a Buchung whose year is open, which
/// the books no longer make. Tests that need such a pair – to show it stays valid and is shown as before – store it here,
/// through the same domain step the books used, in a scope with exactly the one Mandant open. All values fictitious.
/// </summary>
internal static class Bestandsdaten
{
    /// <summary>Stores a Storno of <paramref name="originalId"/> dated <paramref name="datum"/>, as the books made it before; returns its id.</summary>
    public static async Task<Guid> StornoAsync(
        ApiFactory factory,
        Guid mandantId,
        Guid originalId,
        DateOnly datum,
        string? begruendung = null,
        DateOnly? zahlungsdatum = null)
    {
        ArgumentNullException.ThrowIfNull(factory);
        await using var scope = factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<MandantScope>().Open(mandantId);
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var original = await context.Set<Buchung>().SingleAsync(buchung => buchung.Id == originalId);
        var bestaetigt = original.ConfirmedBy is { } userId ? new Confirmation(userId, new DateTimeOffset(datum.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero)) : throw new InvalidOperationException("Only a confirmed Buchung was cancelled.");
        var storno = Buchung.Storno(Guid.CreateVersion7(), original, datum, zahlungsdatum ?? (original.Zahlungsdatum is null ? null : datum), begruendung, bestaetigt);
        context.Add(storno);
        await context.SaveChangesAsync();
        return storno.Id;
    }

    /// <summary>
    /// Stores a confirmed Ausgabe whose Vorsteuer was caught up from <paramref name="nachgeholtAb"/> on, as the books did before
    /// for an invoice of a reported quarter; returns its id.
    /// </summary>
    public static async Task<Guid> NachgeholtAsync(ApiFactory factory, Guid mandantId, Guid userId, BuchungData data, DateOnly nachgeholtAb)
    {
        ArgumentNullException.ThrowIfNull(factory);
        await using var scope = factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<MandantScope>().Open(mandantId);
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var bestaetigt = new Confirmation(userId, new DateTimeOffset(nachgeholtAb.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero));
        var buchung = Buchung.Record(Guid.CreateVersion7(), mandantId, data, Herkunft.Manuell, bestaetigt, nachgeholtAb);
        context.Add(buchung);
        await context.SaveChangesAsync();
        return buchung.Id;
    }
}
