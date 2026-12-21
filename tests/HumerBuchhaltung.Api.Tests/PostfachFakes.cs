using System.Collections.Concurrent;
using HumerBuchhaltung.Application.Postfach;
using HumerBuchhaltung.Domain.Postfach;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>One invented mail of the <see cref="FakePostfach"/>.</summary>
internal sealed record FakeNachricht(string Kennung, DateTimeOffset EmpfangenAm, string? Absender, string? Betreff, IReadOnlyList<FakeAnhang> Anhaenge);

/// <summary>One invented attachment; <see cref="Inhalt"/> is what the mailbox hands out for it.</summary>
internal sealed record FakeAnhang(string Kennung, string? Dateiname, string? Medientyp, byte[] Inhalt, bool Eingebettet = false, bool IstDatei = true);

/// <summary>
/// A mailbox in memory in place of Microsoft Graph and the Gmail API: folders with mails a test puts in, every call
/// counted, and a problem a test can switch on. The access it accepts is the one <see cref="FakePostfachAnmeldung"/> hands out.
/// </summary>
internal sealed class FakePostfach(PostfachAnbieter anbieter) : IPostfach
{
    public const string Zugriff = "fake-access";

    private readonly ConcurrentDictionary<string, (string Pfad, List<FakeNachricht> Nachrichten)> _ordner = new();
    private readonly ConcurrentQueue<string> _aufrufe = new();

    public PostfachAnbieter Anbieter => anbieter;

    public PostfachKonto Konto { get; set; } = new("konto-1", "belege@example.invalid");

    /// <summary>While set, every call fails with it (and <see cref="Fehlercode"/>).</summary>
    public PostfachProblem? Problem { get; set; }

    public string? Fehlercode { get; set; }

    /// <summary>Attachments (by their identifier) the mailbox no longer hands out.</summary>
    public ConcurrentDictionary<string, PostfachProblem> AnhangProbleme { get; } = new();

    /// <summary>Every call in order: „Konto“, „Ordner“, „Nachrichten:&lt;Ordner&gt;“, „Nachricht:&lt;Kennung&gt;“, „Anhang:&lt;Nachricht&gt;/&lt;Anhang&gt;“.</summary>
    public IReadOnlyCollection<string> Aufrufe => _aufrufe;

    public void Ordner(string kennung, string pfad) => _ordner[kennung] = (pfad, []);

    public void Legen(string ordnerKennung, FakeNachricht nachricht)
    {
        var (_, nachrichten) = _ordner[ordnerKennung];
        lock (nachrichten)
        {
            nachrichten.Add(nachricht);
        }
    }

    public void Entfernen(string ordnerKennung, string nachrichtKennung)
    {
        var (_, nachrichten) = _ordner[ordnerKennung];
        lock (nachrichten)
        {
            nachrichten.RemoveAll(nachricht => nachricht.Kennung == nachrichtKennung);
        }
    }

    public Task<PostfachAntwort<PostfachKonto>> KontoAsync(PostfachZugriff zugriff, CancellationToken cancellationToken) =>
        Task.FromResult(Antwort("Konto", zugriff, () => new PostfachAntwort<PostfachKonto>(Konto)));

    public Task<PostfachAntwort<IReadOnlyList<PostfachOrdnerEintrag>>> OrdnerAsync(PostfachZugriff zugriff, CancellationToken cancellationToken) =>
        Task.FromResult(Antwort("Ordner", zugriff, () => new PostfachAntwort<IReadOnlyList<PostfachOrdnerEintrag>>(
            [.. _ordner.OrderBy(ordner => ordner.Value.Pfad, StringComparer.Ordinal).Select(ordner => new PostfachOrdnerEintrag(ordner.Key, ordner.Value.Pfad))])));

    public Task<PostfachAntwort<IReadOnlyList<string>>> NachrichtenAsync(PostfachZugriff zugriff, string ordnerKennung, DateTimeOffset ab, int hoechstens, CancellationToken cancellationToken) =>
        Task.FromResult(Antwort($"Nachrichten:{ordnerKennung}", zugriff, () =>
        {
            if (!_ordner.TryGetValue(ordnerKennung, out var ordner))
            {
                return PostfachAntwort<IReadOnlyList<string>>.Failed(PostfachProblem.NichtGefunden, "ErrorItemNotFound");
            }

            lock (ordner.Nachrichten)
            {
                return new PostfachAntwort<IReadOnlyList<string>>(
                    [.. ordner.Nachrichten.Where(nachricht => nachricht.EmpfangenAm >= ab).OrderBy(nachricht => nachricht.EmpfangenAm).Take(hoechstens).Select(nachricht => nachricht.Kennung)]);
            }
        }));

    public Task<PostfachAntwort<PostfachNachrichtInhalt>> NachrichtAsync(PostfachZugriff zugriff, string nachrichtKennung, CancellationToken cancellationToken) =>
        Task.FromResult(Antwort($"Nachricht:{nachrichtKennung}", zugriff, () => Finden(nachrichtKennung) is { } nachricht
            ? new PostfachAntwort<PostfachNachrichtInhalt>(new PostfachNachrichtInhalt(
                nachricht.Kennung,
                nachricht.EmpfangenAm,
                nachricht.Absender,
                nachricht.Betreff,
                [.. nachricht.Anhaenge.Select(anhang => new PostfachAnhangEintrag(anhang.Kennung, anhang.Dateiname, anhang.Medientyp, anhang.Inhalt.LongLength, anhang.Eingebettet, anhang.IstDatei))]))
            : PostfachAntwort<PostfachNachrichtInhalt>.Failed(PostfachProblem.NichtGefunden, "ErrorItemNotFound")));

    public Task<PostfachAntwort<Stream>> AnhangOeffnenAsync(PostfachZugriff zugriff, string nachrichtKennung, string anhangKennung, long hoechstensBytes, CancellationToken cancellationToken) =>
        Task.FromResult(Antwort($"Anhang:{nachrichtKennung}/{anhangKennung}", zugriff, () =>
        {
            if (AnhangProbleme.TryGetValue(anhangKennung, out var problem))
            {
                return PostfachAntwort<Stream>.Failed(problem, "fake");
            }

            var anhang = Finden(nachrichtKennung)?.Anhaenge.FirstOrDefault(candidate => candidate.Kennung == anhangKennung);
            return anhang is null ? PostfachAntwort<Stream>.Failed(PostfachProblem.NichtGefunden, "ErrorItemNotFound")
                : anhang.Inhalt.LongLength > hoechstensBytes ? PostfachAntwort<Stream>.Failed(PostfachProblem.Abgelehnt, "too_large")
                : new PostfachAntwort<Stream>(new MemoryStream(anhang.Inhalt, writable: false));
        }));

    private FakeNachricht? Finden(string nachrichtKennung)
    {
        foreach (var (_, nachrichten) in _ordner.Values)
        {
            lock (nachrichten)
            {
                if (nachrichten.FirstOrDefault(nachricht => nachricht.Kennung == nachrichtKennung) is { } gefunden)
                {
                    return gefunden;
                }
            }
        }

        return null;
    }

    private PostfachAntwort<T> Antwort<T>(string aufruf, PostfachZugriff zugriff, Func<PostfachAntwort<T>> antwort)
    {
        _aufrufe.Enqueue(aufruf);
        Assert.AreEqual(Zugriff, zugriff.Token, "The mailbox was called with an access the sign-in never handed out.");
        return Problem is { } problem ? PostfachAntwort<T>.Failed(problem, Fehlercode) : antwort();
    }
}

/// <summary>
/// The sign-in at the providers in memory: „the provider“ accepts the code <see cref="GueltigerCode"/>, the account is the
/// one of the <see cref="FakePostfach"/>, and the lasting access lies in the given secret store like the real one.
/// </summary>
internal sealed class FakePostfachAnmeldung(IEnumerable<IPostfach> postfaecher, IGeheimnisspeicher geheimnisse) : IPostfachAnmeldung
{
    public const string GueltigerCode = "code-ok";

    private readonly ConcurrentDictionary<string, (PostfachAnbieter Anbieter, Guid AdministratorId)> _begonnen = new();
    private readonly ConcurrentDictionary<Guid, PostfachAnbieter> _abgeschlossen = new();

    public IReadOnlyList<PostfachAnbieter> Eingerichtet { get; set; } = [PostfachAnbieter.Microsoft, PostfachAnbieter.Google];

    /// <summary>Connections whose consent no longer holds.</summary>
    public ConcurrentDictionary<Guid, bool> Ungueltig { get; } = new();

    public Task<PostfachAntwort<PostfachAnmeldungBeginn>> BeginnenAsync(PostfachAnbieter anbieter, Guid administratorId, CancellationToken cancellationToken)
    {
        if (!Eingerichtet.Contains(anbieter))
        {
            return Task.FromResult(PostfachAntwort<PostfachAnmeldungBeginn>.Failed(PostfachProblem.NichtEingerichtet));
        }

        var state = Guid.NewGuid().ToString("N");
        _begonnen[state] = (anbieter, administratorId);
        return Task.FromResult(new PostfachAntwort<PostfachAnmeldungBeginn>(new PostfachAnmeldungBeginn($"https://login.example.invalid/authorize?state={state}")));
    }

    public async Task<PostfachAntwort<PostfachAnmeldungAbschluss>> AbschliessenAsync(string state, string code, Guid administratorId, CancellationToken cancellationToken)
    {
        if (!_begonnen.TryGetValue(state, out var begonnen) || begonnen.AdministratorId != administratorId || !_begonnen.TryRemove(state, out _))
        {
            return PostfachAntwort<PostfachAnmeldungAbschluss>.Failed(PostfachProblem.NichtGefunden);
        }

        if (code != GueltigerCode)
        {
            return PostfachAntwort<PostfachAnmeldungAbschluss>.Failed(PostfachProblem.AnmeldungUngueltig, "invalid_grant");
        }

        var konto = await postfaecher.Single(postfach => postfach.Anbieter == begonnen.Anbieter).KontoAsync(new PostfachZugriff(FakePostfach.Zugriff), cancellationToken);
        if (konto.Wert is null)
        {
            return konto.As<PostfachAnmeldungAbschluss>();
        }

        var anmeldungId = Guid.NewGuid();
        _abgeschlossen[anmeldungId] = begonnen.Anbieter;
        return new PostfachAntwort<PostfachAnmeldungAbschluss>(new PostfachAnmeldungAbschluss(anmeldungId, begonnen.Anbieter, konto.Wert));
    }

    public async Task<PostfachProblem?> UebernehmenAsync(Guid anmeldungId, Guid verbindungId, CancellationToken cancellationToken)
    {
        if (!_abgeschlossen.TryRemove(anmeldungId, out _))
        {
            return PostfachProblem.NichtGefunden;
        }

        await geheimnisse.SetzenAsync(PostfachGeheimnisse.Token(verbindungId), $"refresh-{verbindungId:N}", cancellationToken);
        Ungueltig.TryRemove(verbindungId, out _);
        return null;
    }

    public async Task<PostfachAntwort<PostfachZugriff>> ZugriffAsync(Guid verbindungId, PostfachAnbieter anbieter, CancellationToken cancellationToken) =>
        Ungueltig.ContainsKey(verbindungId) || await geheimnisse.LesenAsync(PostfachGeheimnisse.Token(verbindungId), cancellationToken) is null
            ? PostfachAntwort<PostfachZugriff>.Failed(PostfachProblem.AnmeldungUngueltig, "invalid_grant")
            : new PostfachAntwort<PostfachZugriff>(new PostfachZugriff(FakePostfach.Zugriff));

    public async Task<PostfachProblem?> VergessenAsync(Guid verbindungId, PostfachAnbieter anbieter, CancellationToken cancellationToken)
    {
        await geheimnisse.EntfernenAsync(PostfachGeheimnisse.Token(verbindungId), cancellationToken);
        return null;
    }
}

/// <summary>A secret store in memory, so a test can see what the application keeps there and what it removed.</summary>
internal sealed class FakeGeheimnisspeicher : IGeheimnisspeicher
{
    public ConcurrentDictionary<string, string> Werte { get; } = new();

    public bool IsAvailable => true;

    public Task<Geheimnis?> LesenAsync(string name, CancellationToken cancellationToken) =>
        Task.FromResult(Werte.TryGetValue(name, out var wert) ? new Geheimnis(wert, DateTimeOffset.UtcNow) : null);

    public Task SetzenAsync(string name, string wert, CancellationToken cancellationToken)
    {
        Werte[name] = wert;
        return Task.CompletedTask;
    }

    public Task EntfernenAsync(string name, CancellationToken cancellationToken)
    {
        Werte.TryRemove(name, out _);
        return Task.CompletedTask;
    }
}

/// <summary>What a test of the Postfachimport holds on to: the two invented mailboxes, the sign-in and the secret store.</summary>
internal sealed class PostfachFakes
{
    public FakePostfach Microsoft { get; } = new(PostfachAnbieter.Microsoft);

    public FakePostfach Google { get; } = new(PostfachAnbieter.Google) { Konto = new PostfachKonto("konto-2", "ablage@example.invalid") };

    public FakeGeheimnisspeicher Geheimnisse { get; } = new();

    public FakePostfachAnmeldung Anmeldung { get; private set; } = null!;

    /// <summary>For <see cref="ApiFactory.ConfigureTestServices"/>: replaces everything the Postfachimport reaches outside.</summary>
    public void Register(IServiceCollection services)
    {
        Anmeldung = new FakePostfachAnmeldung([Microsoft, Google], Geheimnisse);
        services.RemoveAll<IPostfach>();
        services.RemoveAll<IPostfachAnmeldung>();
        services.RemoveAll<IGeheimnisspeicher>();
        services.AddSingleton<IPostfach>(Microsoft);
        services.AddSingleton<IPostfach>(Google);
        services.AddSingleton<IPostfachAnmeldung>(Anmeldung);
        services.AddSingleton<IGeheimnisspeicher>(Geheimnisse);
    }
}
