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
    /// <summary>What the text recognition of scans is recorded as: pages, no tokens.</summary>
    internal const string TexterkennungZweck = "Texterkennung";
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
            .GroupBy(verbrauch => new { verbrauch.Zweck, verbrauch.Stufe })
            .Select(gruppe => new
            {
                gruppe.Key.Zweck,
                gruppe.Key.Stufe,
                Eingabe = gruppe.Sum(verbrauch => (long)verbrauch.EingabeTokens),
                Gecacht = gruppe.Sum(verbrauch => (long)verbrauch.GecachteTokens),
                Ausgabe = gruppe.Sum(verbrauch => (long)verbrauch.AusgabeTokens),
                Seiten = gruppe.Sum(verbrauch => (long)verbrauch.Seiten),
            })
            .ToListAsync(cancellationToken);

        // The Steuerwissen apart: vectors only, at their own price and against their own limit; the pages of scans as pages;
        // the cheap tier at its own prices and against its own limit.
        var guenstig = zwecke.Where(zweck => zweck.Stufe == ModellStufe.Guenstig).ToList();
        var chat = zwecke.Where(zweck => zweck.Stufe == ModellStufe.Standard && zweck.Zweck != Steuerwissen.SteuerwissenService.Zweck && zweck.Zweck != TexterkennungZweck).ToList();
        var eingabe = chat.Sum(zweck => zweck.Eingabe);
        var gecacht = chat.Sum(zweck => zweck.Gecacht);
        var ausgabe = chat.Sum(zweck => zweck.Ausgabe);
        var wissen = zwecke.Where(zweck => zweck.Zweck == Steuerwissen.SteuerwissenService.Zweck).Sum(zweck => zweck.Eingabe + zweck.Ausgabe);
        var limit = options.Value.MonatslimitTokens;
        var limitWissen = options.Value.MonatslimitTokensSteuerwissen;
        var seiten = zwecke.Where(zweck => zweck.Zweck == TexterkennungZweck).Sum(zweck => zweck.Seiten);
        var limitSeiten = options.Value.MonatslimitSeitenTexterkennung;
        var guenstigeTokens = new GuenstigeTokens(
            guenstig.Sum(zweck => zweck.Eingabe), guenstig.Sum(zweck => zweck.Gecacht), guenstig.Sum(zweck => zweck.Ausgabe), options.Value.GuenstigePreiseOderNichts);
        var tokensGuenstig = guenstigeTokens.Eingabe + guenstigeTokens.Ausgabe;
        var limitGuenstig = options.Value.MonatslimitTokensPostfach;
        var preise = options.Value.PreiseOderNichts;
        return new AssistentVerbrauchView(
            AssistentRegeln.Monat(heute),
            eingabe + ausgabe,
            limit,
            eingabe + ausgabe >= limit,
            AssistentRegeln.Euro(eingabe, gecacht, ausgabe, preise, wissen, seiten, guenstigeTokens),
            preise?.Stand ?? guenstigeTokens.Preise?.Stand,
            wissen,
            limitWissen,
            wissen >= limitWissen,
            seiten,
            limitSeiten,
            seiten >= limitSeiten,
            tokensGuenstig,
            limitGuenstig,
            tokensGuenstig >= limitGuenstig);
    }

    /// <summary>
    /// The pages of scans read this month: of the open Mandant, or – with <paramref name="allgemein"/> – of the general
    /// Unterlagen; with the limit that applies.
    /// </summary>
    internal async Task<(long Seiten, long Limit)> TexterkennungMonatAsync(bool allgemein, CancellationToken cancellationToken)
    {
        var heute = Heute(time);
        var beginn = new DateTime(heute.Year, heute.Month, 1, 0, 0, 0, DateTimeKind.Unspecified);
        var ab = new DateTimeOffset(beginn, Wien.GetUtcOffset(beginn));
        if (allgemein)
        {
            var seiten = await context.Set<Domain.Steuerwissen.AllgemeinerVerbrauch>().AsNoTracking()
                .Where(verbrauch => verbrauch.Am >= ab && verbrauch.Zweck == TexterkennungZweck)
                .SumAsync(verbrauch => (long)verbrauch.Seiten, cancellationToken);
            return (seiten, options.Value.MonatslimitSeitenTexterkennungAllgemein);
        }

        _ = scope.CurrentMandantId ?? throw new InvalidOperationException("No Mandant is open; the access check must run first.");
        var eigene = await context.Set<AssistentVerbrauch>().AsNoTracking()
            .Where(verbrauch => verbrauch.Am >= ab && verbrauch.Zweck == TexterkennungZweck)
            .SumAsync(verbrauch => (long)verbrauch.Seiten, cancellationToken);
        return (eigene, options.Value.MonatslimitSeitenTexterkennung);
    }

    /// <summary>
    /// Records the pages one text recognition was charged, for <paramref name="mandantId"/> or – without – for the general
    /// Unterlagen, in a scope and save of its own.
    /// </summary>
    internal async Task TexterkennungErfassenAsync(Guid? mandantId, int seiten)
    {
        if (seiten <= 0)
        {
            return;
        }

        await using var eigener = scopeFactory.CreateAsyncScope();
        var zeilen = eigener.ServiceProvider.GetRequiredService<AppDbContext>();
        if (mandantId is { } id)
        {
            eigener.ServiceProvider.GetRequiredService<MandantScope>().Open(id);
            zeilen.Add(AssistentVerbrauch.Erfassen(Guid.CreateVersion7(), id, time.GetUtcNow(), TexterkennungZweck, 0, 0, 0, seiten));
        }
        else
        {
            zeilen.Add(Domain.Steuerwissen.AllgemeinerVerbrauch.Erfassen(Guid.CreateVersion7(), time.GetUtcNow(), TexterkennungZweck, 0, 0, seiten));
        }

        await zeilen.SaveChangesAsync(CancellationToken.None);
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
        var seiten = await monat.Where(verbrauch => verbrauch.Zweck == TexterkennungZweck).SumAsync(verbrauch => (long)verbrauch.Seiten, cancellationToken);
        var limitSeiten = options.Value.MonatslimitSeitenTexterkennungAllgemein;
        return new Application.Steuerwissen.AllgemeinerVerbrauchView(AssistentRegeln.Monat(heute), tokens, limit, tokens >= limit, seiten, limitSeiten, seiten >= limitSeiten);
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

    /// <summary>
    /// Records the tokens of one call for <paramref name="mandantId"/> in the tier it was asked for (<paramref name="stufe"/>:
    /// its limit, and – with a deployment of its own – its prices), in a scope and save of its own.
    /// </summary>
    internal async Task ErfassenAsync(Guid mandantId, string zweck, ModellVerbrauch verbrauch, ModellStufe stufe = ModellStufe.Standard)
    {
        if (verbrauch.Eingabe == 0 && verbrauch.Ausgabe == 0)
        {
            return;
        }

        await using var eigener = scopeFactory.CreateAsyncScope();
        eigener.ServiceProvider.GetRequiredService<MandantScope>().Open(mandantId);
        var zeilen = eigener.ServiceProvider.GetRequiredService<AppDbContext>();
        zeilen.Add(AssistentVerbrauch.Erfassen(
            Guid.CreateVersion7(), mandantId, time.GetUtcNow(), zweck, verbrauch.Eingabe, Math.Min(verbrauch.GecachteEingabe, verbrauch.Eingabe), verbrauch.Ausgabe, stufe: stufe));
        await zeilen.SaveChangesAsync(CancellationToken.None);
    }
}
