namespace HumerBuchhaltung.Application.Mandanten;

/// <summary>
/// Which Mandant the current unit of work may see. Every query on data of a Mandant is
/// limited to it. A request starts with no Mandant at all, so that forgetting the access
/// check yields nothing instead of leaking data; the check then opens exactly one Mandant.
/// </summary>
public sealed class MandantScope
{
    /// <summary>
    /// For work that is not done on behalf of a user: the migrator, start-up tasks and
    /// tests that prepare data. Never used for a request.
    /// </summary>
    public static MandantScope Unrestricted { get; } = new(isUnrestricted: true);

    public MandantScope()
        : this(isUnrestricted: false)
    {
    }

    private MandantScope(bool isUnrestricted) => IsUnrestricted = isUnrestricted;

    public bool IsUnrestricted { get; }

    /// <summary>The one Mandant that is open, or null when none is.</summary>
    public Guid? CurrentMandantId { get; private set; }

    /// <summary>Opens one Mandant after the access check has passed. A scope is never widened to a second one.</summary>
    public void Open(Guid mandantId)
    {
        if (IsUnrestricted)
        {
            throw new InvalidOperationException("The unrestricted scope cannot be narrowed; use a new scope.");
        }

        if (CurrentMandantId is { } current && current != mandantId)
        {
            throw new InvalidOperationException("This unit of work already works in another Mandant.");
        }

        CurrentMandantId = mandantId;
    }
}
