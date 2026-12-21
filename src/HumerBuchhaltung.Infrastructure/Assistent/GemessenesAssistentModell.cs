using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Assistent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace HumerBuchhaltung.Infrastructure.Assistent;

/// <summary>
/// The <see cref="IAssistentModell"/> every part of the application gets: the connection to the service (registered under
/// <see cref="AssistentModellAnbindung.Schluessel"/>) behind the monthly limit of the open Mandant. A call without an open
/// Mandant is a programming error; a call with the limit reached is answered with <see cref="ModellProblem.LimitErreicht"/>
/// and sends nothing; the tokens of every call that went out are recorded – the chat and every structured answer alike.
/// </summary>
internal sealed partial class GemessenesAssistentModell(
    [FromKeyedServices(AssistentModellAnbindung.Schluessel)] IAssistentModell anbindung,
    AssistentVerbrauchService verbrauch,
    MandantScope scope,
    ILogger<GemessenesAssistentModell> logger) : IAssistentModell
{
    /// <summary>The purpose recorded for the chat.</summary>
    internal const string Chat = "Assistent";

    public bool IsAvailable => anbindung.IsAvailable;

    public string Quelle => anbindung.Quelle;

    private Guid MandantId =>
        scope.CurrentMandantId ?? throw new InvalidOperationException("The language model is called for an open Mandant only; its use counts against that Mandant's limit.");

    public async Task<ModellAntwort> AntwortenAsync(ModellAnfrage anfrage, CancellationToken cancellationToken)
    {
        var mandantId = MandantId;
        if ((await verbrauch.MonatAsync(cancellationToken)).LimitErreicht)
        {
            LogLimit(logger, Chat);
            return ModellAntwort.Failed(ModellProblem.LimitErreicht);
        }

        var antwort = await anbindung.AntwortenAsync(anfrage, cancellationToken);
        await verbrauch.ErfassenAsync(mandantId, Chat, antwort.Verbrauch);
        return antwort;
    }

    /// <summary>
    /// A structured answer counts in the tier it is asked for: the cheap tier against its own limit
    /// (<see cref="AssistentOptions.MonatslimitTokensPostfach"/>), everything else against the limit of the chat – neither ever
    /// blocks the other. The row keeps the tier asked for also when no cheap deployment is set and the standard one answered:
    /// the limit stays apart, and the estimate prices those tokens at the standard prices then
    /// (<see cref="AssistentOptions.GuenstigePreiseOderNichts"/>).
    /// </summary>
    public async Task<StrukturierteAntwort> StrukturiertAsync(StrukturierteAnfrage anfrage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(anfrage);
        var mandantId = MandantId;
        var monat = await verbrauch.MonatAsync(cancellationToken);
        if (anfrage.Stufe == ModellStufe.Guenstig ? monat.GuenstigLimitErreicht : monat.LimitErreicht)
        {
            LogLimit(logger, anfrage.SchemaName);
            return new StrukturierteAntwort(null, ModellVerbrauch.Keiner, ModellProblem.LimitErreicht);
        }

        var antwort = await anbindung.StrukturiertAsync(anfrage, cancellationToken);
        await verbrauch.ErfassenAsync(mandantId, anfrage.SchemaName, antwort.Verbrauch, anfrage.Stufe);
        return antwort;
    }

    /// <summary>
    /// Vectors count like every call: for the open Mandant – those of the Steuerwissen against its own limit of the Steuerwissen,
    /// so that a long Unterlage never blocks the chat –, and – only here, for preparing what belongs to no Mandant (the
    /// general Unterlagen) – without an open Mandant against the general limit of the application.
    /// </summary>
    public async Task<EinbettungsAntwort> EinbettenAsync(EinbettungsAnfrage anfrage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(anfrage);
        if (scope.CurrentMandantId is { } mandantId)
        {
            var monat = await verbrauch.MonatAsync(cancellationToken);
            if (anfrage.Zweck == Steuerwissen.SteuerwissenService.Zweck ? monat.SteuerwissenLimitErreicht : monat.LimitErreicht)
            {
                LogLimit(logger, anfrage.Zweck);
                return EinbettungsAntwort.Failed(ModellProblem.LimitErreicht);
            }

            var antwort = await anbindung.EinbettenAsync(anfrage, cancellationToken);
            await verbrauch.ErfassenAsync(mandantId, anfrage.Zweck, antwort.Verbrauch);
            return antwort;
        }

        if ((await verbrauch.AllgemeinMonatAsync(cancellationToken)).LimitErreicht)
        {
            LogLimit(logger, anfrage.Zweck);
            return EinbettungsAntwort.Failed(ModellProblem.LimitErreicht);
        }

        var allgemein = await anbindung.EinbettenAsync(anfrage, cancellationToken);
        await verbrauch.AllgemeinErfassenAsync(anfrage.Zweck, allgemein.Verbrauch);
        return allgemein;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "The monthly limit of the language model is reached; a call for {Purpose} was not sent.")]
    private static partial void LogLimit(ILogger logger, string purpose);
}
