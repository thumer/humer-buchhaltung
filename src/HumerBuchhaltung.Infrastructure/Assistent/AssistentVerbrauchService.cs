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
        var zwecke = await context.Set<AssistentVerbrauch>().AsNoTracking()
            .Where(verbrauch => verbrauch.Am >= ab)
            .GroupBy(verbrauch => verbrauch.Zweck)
            .Select(gruppe => new
            {
                Zweck = gruppe.Key,
                Eingabe = gruppe.Sum(verbrauch => (long)verbrauch.EingabeTokens),
                Gecacht = gruppe.Sum(verbrauch => (long)verbrauch.GecachteTokens),
                Ausgabe = gruppe.Sum(verbrauch => (long)verbrauch.AusgabeTokens),
            })
            .ToListAsync(cancellationToken);

        // The Steuerwissen apart: vectors only, at their own price and against their own limit.
        var chat = zwecke.Where(zweck => zweck.Zweck != Steuerwissen.SteuerwissenService.Zweck).ToList();
        var eingabe = chat.Sum(zweck => zweck.Eingabe);
        var gecacht = chat.Sum(zweck => zweck.Gecacht);
        var ausgabe = chat.Sum(zweck => zweck.Ausgabe);
        var wissen = zwecke.Where(zweck => zweck.Zweck == Steuerwissen.SteuerwissenService.Zweck).Sum(zweck => zweck.Eingabe + zweck.Ausgabe);
        var limit = options.Value.MonatslimitTokens;
        var limitWissen = options.Value.MonatslimitTokensSteuerwissen;
        var preise = options.Value.PreiseOderNichts;
        return new AssistentVerbrauchView(
            AssistentRegeln.Monat(heute),
            eingabe + ausgabe,
            limit,
            eingabe + ausgabe >= limit,
            AssistentRegeln.Euro(eingabe, gecacht, ausgabe, preise, wissen),
            preise?.Stand,
            wissen,
            limitWissen,
            wissen >= limitWissen);
    }

    /// <summary>The use this month of what belongs to no Mandant (preparing general Unterlagen), and its limit.</summary>
    internal async Task<Application.Steuerwissen.AllgemeinerVerbrauchView> AllgemeinMonatAsync(CancellationToken cancellationToken)
    {
        var heute = Heute(time);
        var beginn = new DateTime(heute.Year, heute.Month, 1, 0, 0, 0, DateTimeKind.Unspecified);
        var ab = new DateTimeOffset(beginn, Wien.GetUtcOffset(beginn));
        var monat = context.Set<Domain.Steuerwissen.AllgemeinerVerbrauch>().AsNoTracking().Where(verbrauch => verbrauch.Am >= ab);
        var tokens = await monat.SumAsync(verbrauch => (long)verbrauch.EingabeTokens + verbrauch.AusgabeTokens, cancellationToken);
        var limit = options.Value.MonatslimitTokensAllgemein;
        return new Application.Steuerwissen.AllgemeinerVerbrauchView(AssistentRegeln.Monat(heute), tokens, limit, tokens >= limit);
    }

    /// <summary>Records the tokens of one call that belongs to no Mandant, in a scope and save of its own.</summary>
    internal async Task AllgemeinErfassenAsync(string zweck, ModellVerbrauch verbrauch)
    {
        if (verbrauch.Eingabe == 0 && verbrauch.Ausgabe == 0)
        {
            return;
        }

        await using var eigener = scopeFactory.CreateAsyncScope();
        var zeilen = eigener.ServiceProvider.GetRequiredService<AppDbContext>();
        zeilen.Add(Domain.Steuerwissen.AllgemeinerVerbrauch.Erfassen(Guid.CreateVersion7(), time.GetUtcNow(), zweck, verbrauch.Eingabe, verbrauch.Ausgabe));
        await zeilen.SaveChangesAsync(CancellationToken.None);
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
