using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Assistent;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace HumerBuchhaltung.Infrastructure.Assistent;

/// <summary>
/// The use of the language model per Mandant and month, from the rows <see cref="AssistentVerbrauch"/> – the one source of
/// the monthly limit and the estimate in euro. Each call is recorded in a scope of its own, so that the row is saved at
/// once and never together with half-done changes of the caller, and also when the caller fails afterwards.
/// </summary>
internal sealed class AssistentVerbrauchService(
    AppDbContext context,
    MandantScope scope,
    IServiceScopeFactory scopeFactory,
    IOptions<AssistentOptions> options,
    TimeProvider time) : IAssistentVerbrauchService
{
    private static readonly TimeZoneInfo Wien =
        TimeZoneInfo.TryFindSystemTimeZoneById("Europe/Vienna", out var vienna) ? vienna
        : TimeZoneInfo.TryFindSystemTimeZoneById("W. Europe Standard Time", out var westEurope) ? westEurope
        : TimeZoneInfo.Utc;

    /// <summary>Today in Austria.</summary>
    internal static DateOnly Heute(TimeProvider time) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), Wien).DateTime);

    public async Task<AssistentVerbrauchView> MonatAsync(CancellationToken cancellationToken)
    {
        _ = scope.CurrentMandantId ?? throw new InvalidOperationException("No Mandant is open; the access check must run first.");
        var heute = Heute(time);
        var beginn = new DateTime(heute.Year, heute.Month, 1, 0, 0, 0, DateTimeKind.Unspecified);
        var ab = new DateTimeOffset(beginn, Wien.GetUtcOffset(beginn));
        var monat = context.Set<AssistentVerbrauch>().AsNoTracking().Where(verbrauch => verbrauch.Am >= ab);
        var eingabe = await monat.SumAsync(verbrauch => (long)verbrauch.EingabeTokens, cancellationToken);
        var gecacht = await monat.SumAsync(verbrauch => (long)verbrauch.GecachteTokens, cancellationToken);
        var ausgabe = await monat.SumAsync(verbrauch => (long)verbrauch.AusgabeTokens, cancellationToken);
        var limit = options.Value.MonatslimitTokens;
        var preise = options.Value.PreiseOderNichts;
        return new AssistentVerbrauchView(
            AssistentRegeln.Monat(heute),
            eingabe + ausgabe,
            limit,
            eingabe + ausgabe >= limit,
            AssistentRegeln.Euro(eingabe, gecacht, ausgabe, preise),
            preise?.Stand);
    }

    /// <summary>Records the tokens of one call for <paramref name="mandantId"/>, in a scope and save of its own.</summary>
    internal async Task ErfassenAsync(Guid mandantId, string zweck, ModellVerbrauch verbrauch)
    {
        if (verbrauch.Eingabe == 0 && verbrauch.Ausgabe == 0)
        {
            return;
        }

        await using var eigener = scopeFactory.CreateAsyncScope();
        eigener.ServiceProvider.GetRequiredService<MandantScope>().Open(mandantId);
        var zeilen = eigener.ServiceProvider.GetRequiredService<AppDbContext>();
        zeilen.Add(AssistentVerbrauch.Erfassen(
            Guid.CreateVersion7(), mandantId, time.GetUtcNow(), zweck, verbrauch.Eingabe, Math.Min(verbrauch.GecachteEingabe, verbrauch.Eingabe), verbrauch.Ausgabe));
        await zeilen.SaveChangesAsync(CancellationToken.None);
    }
}
