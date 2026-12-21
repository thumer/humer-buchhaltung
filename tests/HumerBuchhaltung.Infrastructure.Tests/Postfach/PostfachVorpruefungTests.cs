using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using HumerBuchhaltung.Application.Assistent;
using HumerBuchhaltung.Application.Postfach;
using HumerBuchhaltung.Domain.Assistent;
using HumerBuchhaltung.Domain.Postfach;
using HumerBuchhaltung.Infrastructure.Assistent;
using HumerBuchhaltung.Infrastructure.Belege;
using HumerBuchhaltung.Infrastructure.Postfach;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace HumerBuchhaltung.Infrastructure.Tests.Postfach;

/// <summary>
/// The pre-check of one attachment against a stand-in for the model: asked only about a PDF with text, in the cheap tier, with
/// a small answer and a short time; only „no“ holds back; switched off, without model, for pictures, scans and unreadable
/// files nothing is asked; every problem and every failure takes the attachment over; nothing of it reaches the log.
/// </summary>
[TestClass]
public sealed class PostfachVorpruefungTests
{
    private const string Betreff = "Ihre Rechnung Zeichen 4711-Geheim";
    private const string Absender = "Erika Beispiel <erika@beispiel.example>";
    private const string Dateiname = "Vertrauliche-Unterlage-0815.pdf";

    /// <summary>A PDF whose pages hold the given lines; an empty page has none (a scanned page has only a picture).</summary>
    private static byte[] Pdf(params string[][] seiten)
    {
        var builder = new PdfDocumentBuilder();
        var schrift = builder.AddStandard14Font(Standard14Font.Helvetica);
        foreach (var zeilen in seiten)
        {
            var seite = builder.AddPage(PageSize.A4);
            var hoehe = 780.0;
            foreach (var zeile in zeilen)
            {
                hoehe -= 14;
                seite.AddText(zeile, 11, new PdfPoint(72, hoehe), schrift);
            }
        }

        return builder.Build();
    }

    /// <summary>A one-page PDF as the demo draws its Belege (WinAnsi, so with umlauts).</summary>
    private static byte[] Einseitig(params string[] zeilen) =>
        DemoBelegDocuments.Pdf([.. zeilen.Select((zeile, index) => new DemoBelegDocuments.PdfLine(56, 780 - (index * 16), 11, zeile))], []);

    private static readonly byte[] Rechnung = Pdf(["Musterhandel Beispiel GmbH", "Rechnung Nr. 2026-0042", "Leistung: Wartung der Anlage", "Summe brutto 120,00 EUR"]);

    private static (PostfachVorpruefung Pruefung, FakeModell Modell, ListLogger Log) Create(bool vorpruefung = true, bool verfuegbar = true)
    {
        var modell = new FakeModell { IsAvailable = verfuegbar };
        var log = new ListLogger();
        return (new PostfachVorpruefung(modell, Options.Create(new PostfachOptions { Vorpruefung = vorpruefung }), log), modell, log);
    }

    private static PostfachVorpruefungDatei Datei(byte[] inhalt, string medientyp = "application/pdf") =>
        new(Betreff, Absender, Dateiname, medientyp, new MemoryStream(inhalt));

    [TestMethod]
    public async Task TextPdf_IsAskedOnce_InTheCheapTier_WithASmallAnswerAndAShortTime()
    {
        var (pruefung, modell, _) = Create();
        modell.Antwort = _ => new StrukturierteAntwort("""{"beleg":"ja","art":"Rechnung"}""", new ModellVerbrauch(500, 0, 10));
        var datei = Datei(Rechnung);
        datei.Inhalt.Position = datei.Inhalt.Length;

        var ergebnis = await pruefung.PruefenAsync(datei, CancellationToken.None);

        Assert.AreEqual(new PostfachVorpruefungErgebnis(false, PostfachBelegArt.Rechnung), ergebnis);
        var anfrage = modell.Anfragen.Single();
        Assert.AreEqual(ModellStufe.Guenstig, anfrage.Stufe);
        Assert.AreEqual(PostfachVorpruefungRegeln.SchemaName, anfrage.SchemaName);
        Assert.AreEqual(PostfachVorpruefungRegeln.Schema, anfrage.Schema);
        Assert.AreEqual(PostfachVorpruefungRegeln.Anweisungen, anfrage.Anweisungen);
        Assert.IsLessThanOrEqualTo(1_000, anfrage.MaxAusgabeTokens, "A few words of answer.");
        Assert.AreEqual(TimeSpan.FromSeconds(20), anfrage.Zeitlimit);
        using var eingabe = JsonDocument.Parse(anfrage.Eingabe);
        Assert.AreEqual(Betreff, eingabe.RootElement.GetProperty("betreff").GetString());
        Assert.AreEqual(Dateiname, eingabe.RootElement.GetProperty("dateiname").GetString());
        Assert.AreEqual(1, eingabe.RootElement.GetProperty("seiten").GetInt32());
        StringAssert.Contains(eingabe.RootElement.GetProperty("text").GetString(), "Rechnung Nr. 2026-0042", "Read from the start, wherever the stream stood.");
        Assert.IsTrue(datei.Inhalt.CanRead, "The stream belongs to the caller; it is not disposed.");
    }

    [TestMethod]
    public async Task No_HoldsBack_WithTheKind()
    {
        var (pruefung, modell, _) = Create();
        modell.Antwort = _ => new StrukturierteAntwort("""{"beleg":"nein","art":"Agb"}""", new ModellVerbrauch(500, 0, 10));

        var ergebnis = await pruefung.PruefenAsync(Datei(Einseitig("Allgemeine Geschäftsbedingungen", "1. Geltungsbereich", "Diese Bedingungen gelten für alle Lieferungen.")), CancellationToken.None);

        Assert.AreEqual(new PostfachVorpruefungErgebnis(true, PostfachBelegArt.Agb), ergebnis);
    }

    [TestMethod]
    [DataRow("image/jpeg", DisplayName = "Photo")]
    [DataRow("image/png", DisplayName = "Picture")]
    public async Task Picture_IsNotAsked_AndTakenOver(string medientyp)
    {
        var (pruefung, modell, _) = Create();

        var ergebnis = await pruefung.PruefenAsync(Datei([0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3], medientyp), CancellationToken.None);

        Assert.AreEqual(PostfachVorpruefungErgebnis.Uebernehmen, ergebnis);
        Assert.IsEmpty(modell.Anfragen);
    }

    [TestMethod]
    [DataRow(true, DisplayName = "Scan: no text at all")]
    [DataRow(false, DisplayName = "Scan: half the pages without text")]
    public async Task Scan_IsNotAsked_AndTakenOver(bool ganzLeer)
    {
        var (pruefung, modell, _) = Create();
        var scan = ganzLeer ? Pdf(Array.Empty<string>()) : Pdf(["Rechnung Nr. 2026-0042 der Musterhandel Beispiel GmbH"], Array.Empty<string>());

        var ergebnis = await pruefung.PruefenAsync(Datei(scan), CancellationToken.None);

        Assert.AreEqual(PostfachVorpruefungErgebnis.Uebernehmen, ergebnis);
        Assert.IsEmpty(modell.Anfragen);
    }

    [TestMethod]
    public async Task UnreadablePdf_IsNotAsked_AndTakenOver()
    {
        var (pruefung, modell, _) = Create();

        var ergebnis = await pruefung.PruefenAsync(Datei(Encoding.ASCII.GetBytes("%PDF-1.7\nkaputt, kein PDF")), CancellationToken.None);

        Assert.AreEqual(PostfachVorpruefungErgebnis.Uebernehmen, ergebnis);
        Assert.IsEmpty(modell.Anfragen);
    }

    [TestMethod]
    public async Task SwitchedOff_IsNotAsked_AndTakenOver()
    {
        var (pruefung, modell, _) = Create(vorpruefung: false);

        Assert.AreEqual(PostfachVorpruefungErgebnis.Uebernehmen, await pruefung.PruefenAsync(Datei(Rechnung), CancellationToken.None));
        Assert.IsEmpty(modell.Anfragen);
    }

    [TestMethod]
    public async Task ModelNotSetUp_IsNotAsked_AndTakenOver()
    {
        var (pruefung, modell, _) = Create(verfuegbar: false);

        Assert.AreEqual(PostfachVorpruefungErgebnis.Uebernehmen, await pruefung.PruefenAsync(Datei(Rechnung), CancellationToken.None));
        Assert.IsEmpty(modell.Anfragen);
    }

    [TestMethod]
    public async Task EveryProblemOfTheModel_TakesOver()
    {
        foreach (var problem in Enum.GetValues<ModellProblem>())
        {
            var (pruefung, modell, _) = Create();
            modell.Antwort = _ => new StrukturierteAntwort("""{"beleg":"nein","art":"Werbung"}""", ModellVerbrauch.Keiner, problem);

            var ergebnis = await pruefung.PruefenAsync(Datei(Rechnung), CancellationToken.None);

            Assert.AreEqual(PostfachVorpruefungErgebnis.Uebernehmen, ergebnis, problem.ToString());
            Assert.HasCount(1, modell.Anfragen);
        }
    }

    [TestMethod]
    [DataRow("""{"beleg":"Nein","art":"Werbung"}""", DisplayName = "Another spelling")]
    [DataRow("Kein Beleg.", DisplayName = "No JSON")]
    [DataRow(null, DisplayName = "Nothing")]
    public async Task UnusableAnswer_TakesOver(string? json)
    {
        var (pruefung, modell, _) = Create();
        modell.Antwort = _ => new StrukturierteAntwort(json, new ModellVerbrauch(500, 0, 10));

        Assert.AreEqual(PostfachVorpruefungErgebnis.Uebernehmen, await pruefung.PruefenAsync(Datei(Rechnung), CancellationToken.None));
    }

    [TestMethod]
    public async Task Failure_TakesOver_AndTheLogNamesOnlyTheKindOfIt()
    {
        var (pruefung, modell, log) = Create();
        modell.Antwort = _ => throw new InvalidOperationException($"Kaputt bei {Betreff} von {Absender}, Datei {Dateiname}");

        var ergebnis = await pruefung.PruefenAsync(Datei(Rechnung), CancellationToken.None);

        Assert.AreEqual(PostfachVorpruefungErgebnis.Uebernehmen, ergebnis);
        Assert.IsTrue(log.Lines.Any(line => line.Contains("InvalidOperationException", StringComparison.Ordinal)), string.Join(" | ", log.Lines));
        AssertNichtsVomInhalt(log);
    }

    [TestMethod]
    public async Task Cancelled_IsPassedOn()
    {
        var (pruefung, modell, _) = Create();
        using var abbruch = new CancellationTokenSource();
        modell.Antwort = _ =>
        {
            abbruch.Cancel();
            throw new OperationCanceledException(abbruch.Token);
        };

        await Assert.ThrowsAsync<OperationCanceledException>(() => pruefung.PruefenAsync(Datei(Rechnung), abbruch.Token));
    }

    [TestMethod]
    public async Task ATimeoutOfItsOwn_IsNoCancellation_AndTakesOver()
    {
        var (pruefung, modell, _) = Create();
        modell.Antwort = _ => throw new TaskCanceledException("Zeit überschritten");

        Assert.AreEqual(PostfachVorpruefungErgebnis.Uebernehmen, await pruefung.PruefenAsync(Datei(Rechnung), CancellationToken.None));
    }

    [TestMethod]
    public async Task TheLog_KeepsNothingOfTheInputOrTheAnswer()
    {
        var (pruefung, modell, log) = Create();
        modell.Antwort = _ => new StrukturierteAntwort("""{"beleg":"nein","art":"Werbung"}""", new ModellVerbrauch(500, 0, 10));

        await pruefung.PruefenAsync(Datei(Einseitig("Großer Ausverkauf bei Musterhandel Beispiel", "Nur diese Woche alles billiger")), CancellationToken.None);
        modell.Antwort = _ => new StrukturierteAntwort(null, ModellVerbrauch.Keiner, ModellProblem.Gefiltert);
        await pruefung.PruefenAsync(Datei(Rechnung), CancellationToken.None);

        Assert.HasCount(2, log.Lines, string.Join(" | ", log.Lines));
        Assert.IsTrue(log.Lines.Any(line => line.Contains("HeldBack", StringComparison.Ordinal)));
        Assert.IsTrue(log.Lines.Any(line => line.Contains("Gefiltert", StringComparison.Ordinal)));
        AssertNichtsVomInhalt(log);
        Assert.IsFalse(log.Lines.Any(line => line.Contains("Werbung", StringComparison.Ordinal)), "Not even the kind the model named.");
    }

    [TestMethod]
    public async Task DemoStandIn_HoldsBackTermsAndConditions_TakesOverAnInvoice_AndIsUnsureOfTheRest()
    {
        var pruefung = new PostfachVorpruefung(
            new DemoAssistentModell([new PostfachVorpruefungDemoAntwort()]),
            Options.Create(new PostfachOptions()),
            new ListLogger());
        var agb = Einseitig("Allgemeine Geschäftsbedingungen der Musterhandel Beispiel GmbH", "1. Geltungsbereich und Lieferung");
        var brief = Einseitig("Sehr geehrte Damen und Herren,", "anbei unsere neuen Öffnungszeiten ab Jänner.");

        Assert.AreEqual(new PostfachVorpruefungErgebnis(true, PostfachBelegArt.Agb), await pruefung.PruefenAsync(Datei(agb), CancellationToken.None));
        Assert.AreEqual(new PostfachVorpruefungErgebnis(false, PostfachBelegArt.Rechnung), await pruefung.PruefenAsync(Datei(Rechnung), CancellationToken.None));
        Assert.AreEqual(new PostfachVorpruefungErgebnis(false, PostfachBelegArt.Sonstiges), await pruefung.PruefenAsync(Datei(brief), CancellationToken.None));
    }

    private static void AssertNichtsVomInhalt(ListLogger log)
    {
        foreach (var geheim in new[] { "4711", "Erika", "beispiel.example", "Vertrauliche", "0815", "Musterhandel", "Ausverkauf", "2026-0042" })
        {
            Assert.IsFalse(log.Lines.Any(line => line.Contains(geheim, StringComparison.Ordinal)), $"'{geheim}' reached the log: {string.Join(" | ", log.Lines)}");
        }
    }

    private sealed class FakeModell : IAssistentModell
    {
        public ConcurrentQueue<StrukturierteAnfrage> Anfragen { get; } = new();

        public Func<StrukturierteAnfrage, StrukturierteAntwort> Antwort { get; set; } =
            _ => new StrukturierteAntwort("""{"beleg":"unsicher","art":"Sonstiges"}""", new ModellVerbrauch(500, 0, 10));

        public bool IsAvailable { get; init; } = true;

        public string Quelle => "Test";

        public Task<ModellAntwort> AntwortenAsync(ModellAnfrage anfrage, CancellationToken cancellationToken) => throw new NotSupportedException("The pre-check holds no conversation.");

        public Task<EinbettungsAntwort> EinbettenAsync(EinbettungsAnfrage anfrage, CancellationToken cancellationToken) => throw new NotSupportedException("The pre-check makes no vectors.");

        public Task<StrukturierteAntwort> StrukturiertAsync(StrukturierteAnfrage anfrage, CancellationToken cancellationToken)
        {
            Anfragen.Enqueue(anfrage);
            return Task.FromResult(Antwort(anfrage));
        }
    }

    /// <summary>Keeps every log line with its exception, to see what an administrator would read.</summary>
    private sealed class ListLogger : ILogger<PostfachVorpruefung>
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Enqueue(formatter(state, exception) + (exception is null ? string.Empty : " " + exception));
    }
}
