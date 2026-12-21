using System.Collections.Concurrent;
using HumerBuchhaltung.Application.Postfach;

namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <summary>
/// A secret store in the memory of the process, for demo mode and tests: what it holds is gone when the process ends,
/// and there is no earlier value to remove.
/// </summary>
internal sealed class SpeicherGeheimnisspeicher(TimeProvider time) : IGeheimnisspeicher
{
    private readonly ConcurrentDictionary<string, Geheimnis> _werte = new(StringComparer.Ordinal);

    public bool IsAvailable => true;

    public Task<Geheimnis?> LesenAsync(string name, CancellationToken cancellationToken) =>
        Task.FromResult(_werte.TryGetValue(name, out var geheimnis) ? geheimnis : null);

    public Task SetzenAsync(string name, string wert, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(wert);
        _werte[name] = new Geheimnis(wert, time.GetUtcNow());
        return Task.CompletedTask;
    }

    public Task EntfernenAsync(string name, CancellationToken cancellationToken)
    {
        _werte.TryRemove(name, out _);
        return Task.CompletedTask;
    }
}
