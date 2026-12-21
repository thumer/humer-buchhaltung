using System.Threading.Channels;

namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <summary>
/// The Mandanten whose fetched Belege the recognition should read soon, without waiting for the next run in the background:
/// a fetch that took over a Beleg puts its Mandant here, <see cref="PostfachAbholung"/> takes it out. Lives in memory; what
/// is lost with a restart is read by the next regular run.
/// </summary>
internal sealed class PostfachImportAnstoesse
{
    // Not a single-reader channel: there a second waiter cancels the first, which would end the loop of a service that was
    // started twice.
    private readonly Channel<Guid> _kanal = Channel.CreateUnbounded<Guid>();

    public void Erkennungen(Guid mandantId) => _kanal.Writer.TryWrite(mandantId);

    public bool TryLesen(out Guid mandantId) => _kanal.Reader.TryRead(out mandantId);

    public ValueTask<bool> WartenAsync(CancellationToken cancellationToken) => _kanal.Reader.WaitToReadAsync(cancellationToken);
}
