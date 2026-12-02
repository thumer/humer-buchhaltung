using System.Collections.Concurrent;

namespace HumerBuchhaltung.Infrastructure.Pruefung;

/// <summary>
/// One review by the language model at a time per Mandant: a second click while one runs is refused, not charged twice. Holds
/// within one process of the application; with several instances the unique review per scope still keeps one result.
/// </summary>
internal sealed class PruefDurchsichtSperre
{
    private readonly ConcurrentDictionary<Guid, byte> _laufend = new();

    public bool TryEnter(Guid mandantId) => _laufend.TryAdd(mandantId, 0);

    public void Exit(Guid mandantId) => _laufend.TryRemove(mandantId, out _);

    public bool Laeuft(Guid mandantId) => _laufend.ContainsKey(mandantId);
}
