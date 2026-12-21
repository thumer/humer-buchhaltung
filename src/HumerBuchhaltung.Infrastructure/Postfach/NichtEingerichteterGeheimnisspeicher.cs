using HumerBuchhaltung.Application.Postfach;

namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <summary>
/// No secret store is set up (no Key Vault configured): nothing can be read, and writing fails with
/// <c>not_configured</c>, so no connection is pretended that could never hold.
/// </summary>
internal sealed class NichtEingerichteterGeheimnisspeicher : IGeheimnisspeicher
{
    public const string Code = "not_configured";

    public bool IsAvailable => false;

    public Task<Geheimnis?> LesenAsync(string name, CancellationToken cancellationToken) => Task.FromResult<Geheimnis?>(null);

    public Task SetzenAsync(string name, string wert, CancellationToken cancellationToken) => Task.FromException(new GeheimnisspeicherException(Code));

    public Task EntfernenAsync(string name, CancellationToken cancellationToken) => Task.FromException(new GeheimnisspeicherException(Code));
}
