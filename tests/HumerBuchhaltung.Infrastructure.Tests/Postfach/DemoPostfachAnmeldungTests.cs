using HumerBuchhaltung.Application.Postfach;
using HumerBuchhaltung.Domain.Postfach;
using HumerBuchhaltung.Infrastructure.Postfach;

namespace HumerBuchhaltung.Infrastructure.Tests.Postfach;

/// <summary>
/// The sign-in of the demo mode: no provider, the browser goes straight to the return page with an invented code and the
/// state in the fragment, and the rules of the real sign-in hold – the same administrator, within ten minutes, once.
/// </summary>
[TestClass]
public sealed class DemoPostfachAnmeldungTests
{
    private static readonly Guid Administrator = Guid.Parse("aaaaaaaa-0000-0000-0000-00000000d001");
    private static readonly Guid AndererAdministrator = Guid.Parse("aaaaaaaa-0000-0000-0000-00000000d002");

    private static (string Code, string State) Rueckkehr(string adresse)
    {
        Assert.StartsWith("/verwaltung/postfach/verbunden#", adresse, "Relative, to the return page of the application itself.");
        var teile = adresse[(adresse.IndexOf('#', StringComparison.Ordinal) + 1)..].Split('&')
            .Select(teil => teil.Split('=', 2))
            .ToDictionary(teil => teil[0], teil => Uri.UnescapeDataString(teil[1]), StringComparer.Ordinal);
        return (teile["code"], teile["state"]);
    }

    [TestMethod]
    public async Task Beginnen_LeadsToTheReturnPage_WithCodeAndStateInTheFragment()
    {
        var anmeldung = new DemoPostfachAnmeldung(new StellbareZeit(DateTimeOffset.UnixEpoch));

        var beginn = await anmeldung.BeginnenAsync(PostfachAnbieter.Microsoft, Administrator, CancellationToken.None);
        var google = await anmeldung.BeginnenAsync(PostfachAnbieter.Google, Administrator, CancellationToken.None);
        var (code, state) = Rueckkehr(beginn.Wert!.Adresse);

        CollectionAssert.AreEqual(new[] { PostfachAnbieter.Microsoft }, anmeldung.Eingerichtet.ToArray());
        Assert.IsGreaterThanOrEqualTo(43, state.Length);
        Assert.StartsWith("demo-", code);
        Assert.AreEqual(PostfachProblem.NichtEingerichtet, google.Problem);
    }

    [TestMethod]
    public async Task Abschliessen_OnlyByTheSameAdministrator_OnlyOnce_ThenTakenOver()
    {
        var anmeldung = new DemoPostfachAnmeldung(new StellbareZeit(DateTimeOffset.UnixEpoch));
        var (code, state) = Rueckkehr((await anmeldung.BeginnenAsync(PostfachAnbieter.Microsoft, Administrator, CancellationToken.None)).Wert!.Adresse);

        var fremd = await anmeldung.AbschliessenAsync(state, code, AndererAdministrator, CancellationToken.None);
        var falscherCode = await anmeldung.AbschliessenAsync(state, "demo-anderer-code", Administrator, CancellationToken.None);
        var abschluss = await anmeldung.AbschliessenAsync(state, code, Administrator, CancellationToken.None);
        var nochmals = await anmeldung.AbschliessenAsync(state, code, Administrator, CancellationToken.None);
        var uebernommen = await anmeldung.UebernehmenAsync(abschluss.Wert!.AnmeldungId, Guid.NewGuid(), CancellationToken.None);
        var zweimal = await anmeldung.UebernehmenAsync(abschluss.Wert.AnmeldungId, Guid.NewGuid(), CancellationToken.None);

        Assert.AreEqual(PostfachProblem.NichtGefunden, fremd.Problem, "Someone else cannot complete it …");
        Assert.AreEqual(PostfachProblem.NichtGefunden, falscherCode.Problem);
        Assert.AreEqual(new PostfachKonto(DemoPostfach.KontoKennung, DemoPostfach.KontoAdresse), abschluss.Wert.Konto, "… and does not use it up.");
        Assert.AreEqual(PostfachAnbieter.Microsoft, abschluss.Wert.Anbieter);
        Assert.AreEqual(PostfachProblem.NichtGefunden, nochmals.Problem, "Once.");
        Assert.IsNull(uebernommen);
        Assert.AreEqual(PostfachProblem.NichtGefunden, zweimal);
    }

    [TestMethod]
    public async Task Abschliessen_AfterTenMinutes_IsRefused()
    {
        var zeit = new StellbareZeit(DateTimeOffset.UnixEpoch);
        var anmeldung = new DemoPostfachAnmeldung(zeit);
        var (code, state) = Rueckkehr((await anmeldung.BeginnenAsync(PostfachAnbieter.Microsoft, Administrator, CancellationToken.None)).Wert!.Adresse);

        zeit.Weiter(TimeSpan.FromMinutes(10));
        var abgelaufen = await anmeldung.AbschliessenAsync(state, code, Administrator, CancellationToken.None);

        Assert.AreEqual(PostfachProblem.NichtGefunden, abgelaufen.Problem);
    }

    [TestMethod]
    public async Task Zugriff_IsTheFixedInventedAccess_ThatOpensTheDemoMailbox()
    {
        var zeit = new StellbareZeit(DateTimeOffset.UnixEpoch);
        var anmeldung = new DemoPostfachAnmeldung(zeit);
        var postfach = new DemoPostfach(zeit);

        var zugriff = await anmeldung.ZugriffAsync(Guid.NewGuid(), PostfachAnbieter.Microsoft, CancellationToken.None);
        var konto = await postfach.KontoAsync(zugriff.Wert!, CancellationToken.None);
        var google = await anmeldung.ZugriffAsync(Guid.NewGuid(), PostfachAnbieter.Google, CancellationToken.None);

        Assert.AreEqual(DemoPostfach.KontoAdresse, konto.Wert!.Adresse);
        Assert.AreEqual(PostfachProblem.NichtEingerichtet, google.Problem);
        Assert.IsNull(await anmeldung.VergessenAsync(Guid.NewGuid(), PostfachAnbieter.Microsoft, CancellationToken.None));
    }
}
