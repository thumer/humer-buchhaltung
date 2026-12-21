using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Application.Postfach;
using HumerBuchhaltung.Domain.Postfach;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Infrastructure.Persistence;
using HumerBuchhaltung.Infrastructure.Postfach;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// Invented mailboxes, mails and attachments for the tests of the Postfachimport, and stand-ins for the pre-check and the
/// recognition. Every name, address and amount is invented.
/// </summary>
internal static class PostfachSamples
{
    /// <summary>Mails are received on this day; folders are read from the first of the month on.</summary>
    public static readonly DateTimeOffset Empfangen = new(2026, 12, 15, 9, 30, 0, TimeSpan.FromHours(1));

    public static readonly DateOnly AbholenAb = new(2026, 12, 1);

    public const string Absender = "rechnung@lieferant.example.invalid";

    public const string Betreff = "Ihre Rechnung Dezember";

    private static readonly Guid Administrator = Guid.Parse("0193a5f0-0000-7000-8000-0000000ad417");

    /// <summary>A short marker unique to one test, for identifiers of folders, mails and attachments in the shared fake mailbox.</summary>
    public static string Neu() => Guid.NewGuid().ToString("N")[..12];

    public static FakeNachricht Mail(string kennung, params FakeAnhang[] anhaenge) => new(kennung, Empfangen, Absender, Betreff, anhaenge);

    /// <summary>A PDF with a content of its own (so its own checksum), named after its identifier.</summary>
    public static FakeAnhang Pdf(string kennung, string? dateiname = null) =>
        new(kennung, dateiname ?? $"{kennung}.pdf", "application/pdf", Inhalt(kennung));

    /// <summary>The content <see cref="Pdf"/> hands out for an identifier.</summary>
    public static byte[] Inhalt(string kennung) => TestFiles.Pdf($"Postfach {kennung}");

    public static string Sha256(byte[] inhalt) => Convert.ToHexStringLower(SHA256.HashData(inhalt));

    /// <summary>
    /// A connected mailbox at <paramref name="postfach"/> with one folder assigned to the Mandant, written straight into the
    /// database as the administration would, and its lasting access in the secret store.
    /// </summary>
    public static async Task<(Guid VerbindungId, Guid OrdnerId, string OrdnerKennung)> OrdnerAsync(
        ApiFactory factory,
        PostfachFakes fakes,
        FakePostfach postfach,
        Guid mandantId,
        string pfad = "Posteingang/Belege Muster",
        string konto = "belege@example.invalid")
    {
        var ordnerKennung = $"ordner-{Neu()}";
        postfach.Ordner(ordnerKennung, pfad);
        await using var books = StandaloneAppDbContext.Create(factory.ConnectionString);
        var jetzt = DateTimeOffset.UtcNow;
        var verbindung = PostfachVerbindung.Create(Guid.CreateVersion7(), postfach.Anbieter, $"konto-{Neu()}", konto, jetzt, Administrator);
        var ordner = PostfachOrdner.Create(Guid.CreateVersion7(), mandantId, verbindung.Id, ordnerKennung, pfad, AbholenAb, jetzt, Administrator);
        books.AddRange(verbindung, ordner);
        await books.SaveChangesAsync();
        await fakes.Geheimnisse.SetzenAsync(PostfachGeheimnisse.Token(verbindung.Id), $"refresh-{verbindung.Id:N}", CancellationToken.None);
        return (verbindung.Id, ordner.Id, ordnerKennung);
    }

    /// <summary>
    /// A connected mailbox at <paramref name="postfach"/> with one folder shared by <paramref name="mandantIds"/> (in that order),
    /// written straight into the database as the administration would, and its lasting access in the secret store.
    /// </summary>
    public static async Task<(Guid VerbindungId, Guid SammelordnerId, string OrdnerKennung)> SammelordnerAsync(
        ApiFactory factory,
        PostfachFakes fakes,
        FakePostfach postfach,
        IReadOnlyList<Guid> mandantIds,
        string pfad = "Posteingang",
        string konto = "familie@example.invalid")
    {
        var ordnerKennung = $"sammel-{Neu()}";
        postfach.Ordner(ordnerKennung, pfad);
        await using var books = StandaloneAppDbContext.Create(factory.ConnectionString);
        var jetzt = DateTimeOffset.UtcNow;
        var verbindung = PostfachVerbindung.Create(Guid.CreateVersion7(), postfach.Anbieter, $"konto-{Neu()}", konto, jetzt, Administrator);
        var sammelordner = PostfachSammelordner.Create(Guid.CreateVersion7(), verbindung.Id, ordnerKennung, pfad, AbholenAb, mandantIds, jetzt, Administrator);
        books.AddRange(verbindung, sammelordner);
        await books.SaveChangesAsync();
        await fakes.Geheimnisse.SetzenAsync(PostfachGeheimnisse.Token(verbindung.Id), $"refresh-{verbindung.Id:N}", CancellationToken.None);
        return (verbindung.Id, sammelordner.Id, ordnerKennung);
    }

    /// <summary>One more folder of a Mandant on an existing connection, as the administration would assign it.</summary>
    public static async Task<string> WeitererOrdnerAsync(ApiFactory factory, FakePostfach postfach, Guid verbindungId, Guid mandantId, string pfad = "Posteingang/Vermittlung")
    {
        var ordnerKennung = $"ordner-{Neu()}";
        postfach.Ordner(ordnerKennung, pfad);
        await using var books = StandaloneAppDbContext.Create(factory.ConnectionString);
        books.Add(PostfachOrdner.Create(Guid.CreateVersion7(), mandantId, verbindungId, ordnerKennung, pfad, AbholenAb, DateTimeOffset.UtcNow, Administrator));
        await books.SaveChangesAsync();
        return ordnerKennung;
    }

    /// <summary>A new Mandant, created by the administrator and assigned to the given people.</summary>
    public static async Task<Guid> MandantAsync(HttpClient admin, string name, params Guid[] userIds)
    {
        using var create = await admin.PostAsJsonAsync("/api/admin/mandanten", new { name, type = "Personengemeinschaft" });
        Assert.IsTrue(create.IsSuccessStatusCode, await create.Content.ReadAsStringAsync());
        var mandantId = (await create.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        if (userIds.Length > 0)
        {
            using var assign = await admin.PutAsJsonAsync($"/api/admin/mandanten/{mandantId}/users", new { userIds });
            Assert.AreEqual(HttpStatusCode.OK, assign.StatusCode, await assign.Content.ReadAsStringAsync());
        }

        return mandantId;
    }

    /// <summary>The partner and category a recognised credit note of <see cref="Gutschrift"/> leads to, so that it becomes a Vorschlag.</summary>
    public static async Task StammdatenAsync(ApiFactory factory, Guid mandantId)
    {
        await using var books = StandaloneAppDbContext.Create(factory.ConnectionString);
        var einspeisung = Kategorie.Create(Guid.CreateVersion7(), mandantId, new KategorieData("Einspeisung", KategorieKind.Einnahme, true, 1, [], null));
        var partner = Geschaeftspartner.Create(
            Guid.CreateVersion7(),
            mandantId,
            new GeschaeftspartnerData("Stromabnehmer Muster AG", "ATU87654321", null, null, "Wien", "AT", true, false, null, [], [], einspeisung.Id, null, "RC"));
        books.AddRange(einspeisung, partner);
        await books.SaveChangesAsync();
    }

    private static Erkannt<T> E<T>(T wert) => new(wert, 0.95, new ErkannteStelle(1));

    /// <summary>What the stand-in of the recognition reads off a credit note of the invented partner.</summary>
    public static ErkannterBeleg Gutschrift(string belegnummer) => new()
    {
        Quelle = "Stand-in der Tests",
        Seiten = 1,
        Belegart = E(ErkannteBelegart.Gutschrift),
        AusstellerName = E("Stromabnehmer Muster AG"),
        AusstellerUid = E("ATU87654321"),
        Belegnummer = E(belegnummer),
        Belegdatum = E(new DateOnly(2026, 12, 3)),
        LeistungBis = E(new DateOnly(2026, 11, 30)),
        SummeNetto = E(97.40m),
        SummeUmsatzsteuer = E(0m),
        SummeBrutto = E(97.40m),
        UebergangSteuerschuld = E(true),
    };

    /// <summary>Waits until <paramref name="erfuellt"/> holds, at most a few seconds: for what the run in the background does.</summary>
    public static async Task WartenAsync(Func<Task<bool>> erfuellt, string was)
    {
        var bis = DateTime.UtcNow.AddSeconds(20);
        while (!await erfuellt())
        {
            if (DateTime.UtcNow > bis)
            {
                Assert.Fail($"Waited in vain for: {was}");
            }

            await Task.Delay(100);
        }
    }
}

/// <summary>
/// The judgement „Beleg oder nicht“ without a language model: answers by the name of the attachment (else
/// <see cref="Standard"/>), records what it was asked with, and leaves the content at its end, so that storing it has to start
/// from the beginning again.
/// </summary>
internal sealed class FakeVorpruefung : IPostfachImportVorpruefung
{
    private readonly ConcurrentDictionary<string, int> _gefragt = new(StringComparer.Ordinal);

    /// <summary>By file name.</summary>
    public ConcurrentDictionary<string, PostfachBeurteilung> Antworten { get; } = new(StringComparer.Ordinal);

    /// <summary>The answer for a name not listed; without a language model there is no judgement.</summary>
    public PostfachBeurteilung Standard { get; set; } = PostfachBeurteilung.Keine;

    /// <summary>What each question came with, in order: file name, the firms offered, and whether only text was to be read.</summary>
    public ConcurrentQueue<(string? Dateiname, IReadOnlyList<PostfachFirma> Firmen, bool OhneTextFragen)> Fragen { get; } = new();

    public int Gefragt(string dateiname) => _gefragt.GetValueOrDefault(dateiname);

    public static PostfachBeurteilung Ja(Guid? mandantId = null, bool bestaetigt = false, PostfachBelegArt art = PostfachBelegArt.Rechnung) =>
        new(true, PostfachBelegUrteil.Ja, art, mandantId, bestaetigt);

    public static PostfachBeurteilung Nein(PostfachBelegArt art = PostfachBelegArt.Werbung) => new(true, PostfachBelegUrteil.Nein, art, null, false);

    public async Task<PostfachBeurteilung> BeurteilenAsync(PostfachVorpruefungDatei datei, IReadOnlyList<PostfachFirma> firmen, bool ohneTextFragen, CancellationToken cancellationToken)
    {
        Assert.IsTrue(datei.Inhalt.CanSeek, "The judgement gets a content it can read more than once.");
        using var gelesen = new MemoryStream();
        await datei.Inhalt.CopyToAsync(gelesen, cancellationToken);
        Assert.IsGreaterThan(0L, gelesen.Length, "The judgement gets the content from its start.");
        _gefragt.AddOrUpdate(datei.Dateiname ?? string.Empty, 1, (_, count) => count + 1);
        Fragen.Enqueue((datei.Dateiname, firmen, ohneTextFragen));
        return Antworten.TryGetValue(datei.Dateiname ?? string.Empty, out var antwort) ? antwort : Standard;
    }
}

/// <summary>The recognition service outside, answering per file; a file without an answer is a kind it does not read.</summary>
internal sealed class FakePostfachErkennung : IBelegErkennung
{
    private readonly ConcurrentDictionary<string, int> _calls = new(StringComparer.Ordinal);

    public ConcurrentDictionary<string, BelegErkennungAntwort> Answers { get; } = new(StringComparer.Ordinal);

    public int CallsFor(string sha256) => _calls.GetValueOrDefault(sha256);

    public bool IsAvailable => true;

    public int MaxSeiten => 7;

    public Task<BelegErkennungAntwort> ErkennenAsync(BelegErkennungEingabe eingabe, CancellationToken cancellationToken)
    {
        _calls.AddOrUpdate(eingabe.Sha256, 1, (_, count) => count + 1);
        return Task.FromResult(Answers.TryGetValue(eingabe.Sha256, out var answer) ? answer : BelegErkennungAntwort.Failed(BelegErkennungProblem.FormatNichtUnterstuetzt));
    }
}
