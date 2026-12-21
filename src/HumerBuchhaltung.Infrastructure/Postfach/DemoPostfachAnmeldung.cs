using HumerBuchhaltung.Application.Postfach;
using HumerBuchhaltung.Domain.Postfach;

namespace HumerBuchhaltung.Infrastructure.Postfach;

/// <summary>
/// Demo mode only: the sign-in without a provider, for <see cref="DemoPostfach"/>. Beginning sends the browser straight to
/// the return page of the application, with an invented code and the state in the fragment, as a provider would; the page
/// hands both in, and the rules of the real sign-in hold: only the administrator who began completes it, only within ten
/// minutes, only once. There is no secret and no token: the access is a fixed invented value that opens nothing but the
/// demo mailbox in memory.
/// </summary>
internal sealed class DemoPostfachAnmeldung(TimeProvider time) : IPostfachAnmeldung
{
    private readonly Lock _sync = new();
    private readonly Dictionary<string, Begonnen> _begonnen = new(StringComparer.Ordinal);
    private readonly Dictionary<Guid, DateTimeOffset> _abgeschlossen = [];

    public IReadOnlyList<PostfachAnbieter> Eingerichtet { get; } = [PostfachAnbieter.Microsoft];

    public Task<PostfachAntwort<PostfachAnmeldungBeginn>> BeginnenAsync(PostfachAnbieter anbieter, Guid administratorId, CancellationToken cancellationToken)
    {
        if (administratorId == Guid.Empty)
        {
            throw new ArgumentException("A sign-in belongs to the administrator who starts it.", nameof(administratorId));
        }

        if (!Eingerichtet.Contains(anbieter))
        {
            return Task.FromResult(PostfachAntwort<PostfachAnmeldungBeginn>.Failed(PostfachProblem.NichtEingerichtet, "not_configured"));
        }

        var state = PostfachAnmeldung.Zufall();
        var code = "demo-" + PostfachAnmeldung.Zufall();
        var jetzt = time.GetUtcNow();
        lock (_sync)
        {
            Aufraeumen(jetzt);
            while (_begonnen.Count >= PostfachAnmeldung.MaxOffen)
            {
                _begonnen.Remove(_begonnen.MinBy(eintrag => eintrag.Value.Ablauf).Key);
            }

            _begonnen[state] = new Begonnen(administratorId, code, jetzt + PostfachAnmeldung.BeginnGueltig);
        }

        // Relative, so that it holds on whatever address and port the demo runs; the page follows only its own origin.
        return Task.FromResult(new PostfachAntwort<PostfachAnmeldungBeginn>(
            new PostfachAnmeldungBeginn($"{PostfachAnmeldung.RueckkehrPfad}#code={code}&state={state}")));
    }

    public Task<PostfachAntwort<PostfachAnmeldungAbschluss>> AbschliessenAsync(string state, string code, Guid administratorId, CancellationToken cancellationToken)
    {
        var jetzt = time.GetUtcNow();
        lock (_sync)
        {
            Aufraeumen(jetzt);

            // Someone else's attempt, or a wrong code, does not use it up.
            if (string.IsNullOrEmpty(state)
                || !_begonnen.TryGetValue(state, out var begonnen)
                || begonnen.AdministratorId != administratorId
                || !string.Equals(begonnen.Code, code, StringComparison.Ordinal))
            {
                return Task.FromResult(PostfachAntwort<PostfachAnmeldungAbschluss>.Failed(PostfachProblem.NichtGefunden));
            }

            _begonnen.Remove(state);
            var anmeldungId = Guid.NewGuid();
            _abgeschlossen[anmeldungId] = jetzt + PostfachAnmeldung.AbschlussGueltig;
            return Task.FromResult(new PostfachAntwort<PostfachAnmeldungAbschluss>(new PostfachAnmeldungAbschluss(
                anmeldungId,
                PostfachAnbieter.Microsoft,
                new PostfachKonto(DemoPostfach.KontoKennung, DemoPostfach.KontoAdresse))));
        }
    }

    public Task<PostfachProblem?> UebernehmenAsync(Guid anmeldungId, Guid verbindungId, CancellationToken cancellationToken)
    {
        lock (_sync)
        {
            Aufraeumen(time.GetUtcNow());
            return Task.FromResult<PostfachProblem?>(_abgeschlossen.Remove(anmeldungId) ? null : PostfachProblem.NichtGefunden);
        }
    }

    public Task<PostfachAntwort<PostfachZugriff>> ZugriffAsync(Guid verbindungId, PostfachAnbieter anbieter, CancellationToken cancellationToken) =>
        Task.FromResult(Eingerichtet.Contains(anbieter)
            ? new PostfachAntwort<PostfachZugriff>(new PostfachZugriff(DemoPostfach.Zugriffswert))
            : PostfachAntwort<PostfachZugriff>.Failed(PostfachProblem.NichtEingerichtet, "not_configured"));

    /// <summary>Nothing to withdraw: the demo keeps no access anywhere.</summary>
    public Task<PostfachProblem?> VergessenAsync(Guid verbindungId, PostfachAnbieter anbieter, CancellationToken cancellationToken) =>
        Task.FromResult<PostfachProblem?>(null);

    /// <summary>Drops what has run out. Called under the lock.</summary>
    private void Aufraeumen(DateTimeOffset jetzt)
    {
        foreach (var abgelaufen in _begonnen.Where(eintrag => eintrag.Value.Ablauf <= jetzt).Select(eintrag => eintrag.Key).ToList())
        {
            _begonnen.Remove(abgelaufen);
        }

        foreach (var abgelaufen in _abgeschlossen.Where(eintrag => eintrag.Value <= jetzt).Select(eintrag => eintrag.Key).ToList())
        {
            _abgeschlossen.Remove(abgelaufen);
        }
    }

    private sealed record Begonnen(Guid AdministratorId, string Code, DateTimeOffset Ablauf)
    {
        public override string ToString() => nameof(Begonnen);
    }
}
