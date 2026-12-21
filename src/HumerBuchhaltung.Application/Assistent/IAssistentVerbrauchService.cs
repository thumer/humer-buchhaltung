namespace HumerBuchhaltung.Application.Assistent;

/// <summary>
/// The tokens of the open Mandant in the current month (in Austria), its monthly limit, and roughly what they cost.
/// <see cref="Euro"/> is null while no prices are set; <see cref="PreisStand"/> names date and source of the prices.
/// <see cref="Tokens"/> and <see cref="Limit"/> are the chat and every structured answer; the Steuerwissen (vectors of its
/// Unterlagen and questions) counts apart against a limit of its own, so that an uploaded book never blocks the chat.
/// Likewise the cheap tier of the model (<see cref="GuenstigTokens"/>: the pre-check of attachments from the mailbox), so that
/// fetching mail and the chat never block each other. <see cref="Euro"/> covers all of them, each where it has prices.
/// </summary>
public sealed record AssistentVerbrauchView(
    string Monat,
    long Tokens,
    long Limit,
    bool LimitErreicht,
    decimal? Euro,
    string? PreisStand,
    long SteuerwissenTokens = 0,
    long SteuerwissenLimit = 0,
    bool SteuerwissenLimitErreicht = false,
    long TexterkennungSeiten = 0,
    long TexterkennungLimit = 0,
    bool TexterkennungLimitErreicht = false,
    long GuenstigTokens = 0,
    long GuenstigLimit = 0,
    bool GuenstigLimitErreicht = false);

/// <summary>
/// The use of the language model by the open Mandant, from the one place every call is recorded in: the chat and every
/// structured answer alike. The metered <see cref="IAssistentModell"/> records each call and refuses calls once the limit
/// of the month is reached.
/// </summary>
public interface IAssistentVerbrauchService
{
    Task<AssistentVerbrauchView> MonatAsync(CancellationToken cancellationToken);
}
