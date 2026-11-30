using System.Collections.Concurrent;

namespace HumerBuchhaltung.Infrastructure.Export;

/// <summary>
/// At most one Jahresmappe per person is written at a time. A Mappe holds a database connection's
/// worth of reads, the evaluations in memory and a long response; a second click while the first
/// download runs would only double that.
/// </summary>
/// <remarks>
/// Kept in the memory of the process, a singleton: the application runs as one instance, and what
/// the limit protects (memory, connections, time of this process) is per process anyway. A lock in
/// the database would survive a restart that has already ended every stream, and would need a table
/// and a way to free it after a crash – more to go wrong for no gain. Released when the response ends,
/// however it ends (<see cref="Microsoft.AspNetCore.Http.HttpResponse.RegisterForDisposeAsync"/>).
/// </remarks>
internal sealed class JahresmappeSperre
{
    private readonly ConcurrentDictionary<Guid, byte> _laufend = new();

    public bool Laeuft(Guid person) => _laufend.ContainsKey(person);

    /// <summary>The lease of <paramref name="person"/>, or null while another one is held.</summary>
    public IDisposable? Betreten(Guid person) => _laufend.TryAdd(person, 0) ? new Lease(this, person) : null;

    private sealed class Lease(JahresmappeSperre sperre, Guid person) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                sperre._laufend.TryRemove(person, out _);
            }
        }
    }
}
