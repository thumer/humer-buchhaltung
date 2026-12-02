using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Application.Mandanten;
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

    public async Task<StrukturierteAntwort> StrukturiertAsync(StrukturierteAnfrage anfrage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(anfrage);
        var mandantId = MandantId;
        if ((await verbrauch.MonatAsync(cancellationToken)).LimitErreicht)
        {
            LogLimit(logger, anfrage.SchemaName);
            return new StrukturierteAntwort(null, ModellVerbrauch.Keiner, ModellProblem.LimitErreicht);
        }

        var antwort = await anbindung.StrukturiertAsync(anfrage, cancellationToken);
        await verbrauch.ErfassenAsync(mandantId, anfrage.SchemaName, antwort.Verbrauch);
        return antwort;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "The monthly limit of the language model is reached; a call for {Purpose} was not sent.")]
    private static partial void LogLimit(ILogger logger, string purpose);
}
