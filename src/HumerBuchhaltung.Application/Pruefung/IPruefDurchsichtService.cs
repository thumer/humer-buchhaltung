namespace HumerBuchhaltung.Application.Pruefung;

/// <summary>
/// What a review by the language model ended with: the review stored now (<see cref="Letzte"/>), or a calm sentence why there
/// is none this time (<see cref="Problem"/>: not set up, monthly limit, service not answering, nothing to review). An earlier
/// review of the scope stays as it was then, and the fixed rules are untouched either way.
/// </summary>
public sealed record PruefDurchsichtErgebnis(string? Problem, PruefDurchsichtLetzte? Letzte);

/// <summary>Whether a review by the language model runs for the Mandant right now; the page asks until it ended.</summary>
public sealed record PruefDurchsichtLaeuft(bool Laeuft);

/// <summary>
/// The review of the Buchungen of a scope by the language model of the Assistent (I-04, second part), only when a person asks for
/// it on the page of the Prüfung: the Buchungen of the scope go to the model in Azure (EU) and cost tokens of the monthly limit.
/// Its conjectures are stored per scope and appear as Prüfhinweise of the source „Assistent“ – at most „bitte ansehen“, never an
/// error, never counted against „sauber“. The model computes and changes nothing.
/// </summary>
public interface IPruefDurchsichtService
{
    /// <summary>
    /// Reviews the scope and stores the result in place of the earlier one. Runs to its end once started, even when the request
    /// is gone; one review per Mandant at a time (<see cref="PruefungFailure.Laeuft"/>).
    /// </summary>
    Task<PruefungResult<PruefDurchsichtErgebnis>> DurchsehenAsync(int? jahr, string? zeitraum, CancellationToken cancellationToken);

    /// <summary>Whether a review runs for the open Mandant now; reads nothing of the books and records nothing.</summary>
    PruefDurchsichtLaeuft Laeuft();
}
