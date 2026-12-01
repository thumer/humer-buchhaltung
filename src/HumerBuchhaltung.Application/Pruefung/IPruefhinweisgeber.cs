using HumerBuchhaltung.Domain.Pruefung;

namespace HumerBuchhaltung.Application.Pruefung;

/// <summary>
/// A further source of Prüfhinweise beside the fixed rules of the Fachkern, for example the review of an assistant for what looks
/// implausible. It reads the same prepared data of the scope and delivers hints of the same form (rule code, severity, sentence,
/// records concerned, stable key); decisions apply to them in the same way. It calculates nothing that goes into a declaration and
/// changes nothing. None is registered yet; every registered one is asked on every run.
/// </summary>
public interface IPruefhinweisgeber
{
    Task<IReadOnlyList<Pruefhinweis>> HinweiseAsync(PruefGrundlagen grundlagen, CancellationToken cancellationToken);
}
