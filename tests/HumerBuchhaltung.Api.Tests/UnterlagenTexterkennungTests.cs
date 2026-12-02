using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Application.Steuerwissen;
using HumerBuchhaltung.Domain.Steuerwissen;
using HumerBuchhaltung.Infrastructure.Persistence;
using HumerBuchhaltung.Infrastructure.Steuerwissen;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using static HumerBuchhaltung.Api.Tests.AssistentTests;

namespace HumerBuchhaltung.Api.Tests;

/// <summary>
/// Scanned Unterlagen through the API and the database, with a stand-in for the text recognition that the test scripts:
/// stored at once and read in the background, cut into sections with their pages, marked and searchable; a failure shown
/// with its reason and tried again; what waited at a restart read after the start; the pages of the month counted and
/// limited; a version replaced by a scan; a Unterlage deleted while it is read skipped without a word. Generated PDFs and
/// invented texts only.
/// </summary>
[TestClass]
public sealed class UnterlagenTexterkennungTests
{
    private const string Satz = "Ein erfundener Satz in der Textschicht dieses Test-PDFs.";

    private static readonly SkriptTexterkennung s_erkennung = new();
    private static readonly CapturingLoggerProvider s_log = new();
    private static ApiFactory s_factory = null!;

    private sealed record UnterlageBody(Guid Id, string Titel, Guid? ErsetztDurchId, string Vorbereitung, bool Eingebettet, int Abschnitte, int Version, string? Texterkennung, string? TexterkennungProblem);

    private sealed record AbschnittBody(int Nr, int? Seite, string? Ueberschrift, string Text);

    private sealed record DetailBody(UnterlageBody Unterlage, AbschnittBody[] Abschnitte);

    [ClassInitialize]
    public static async Task StartAsync(TestContext context)
    {
        s_factory = new ApiFactory(
            ("Assistent:UnterlagenJeZehnMinuten", "1000"),
            ("Assistent:MonatslimitSeitenTexterkennung", "3"),
            ("Assistent:TexterkennungMaxSeiten", "4"))
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAll<ITexterkennung>();
                services.AddSingleton<ITexterkennung>(s_erkennung);
                services.AddSingleton<ILoggerProvider>(s_log);
            },
        };
        await s_factory.InitializeAsync();
    }

    [ClassCleanup]
    public static async Task StopAsync() => await s_factory.DisposeAsync();

    /// <summary>
    /// A PDF of <paramref name="seiten"/> pages, the ones in <paramref name="mitText"/> with a line in their text layer, the
    /// others empty as a scanned page; the marker stands in a comment, for the stand-in to know which test sent it.
    /// </summary>
    private static byte[] ScanPdf(string marke, int seiten, params int[] mitText)
    {
        var objekte = new List<string> { "<< /Type /Catalog /Pages 2 0 R >>", string.Empty, "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>" };
        var kinder = new List<int>();
        for (var seite = 1; seite <= seiten; seite++)
        {
            if (mitText.Contains(seite))
            {
                var text = $"BT /F1 12 Tf 72 720 Td ({Satz}) Tj ET";
                objekte.Add($"<< /Length {text.Length} >>\nstream\n{text}\nendstream");
                objekte.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R >> >> /Contents {objekte.Count} 0 R >>");
            }
            else
            {
                objekte.Add("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] >>");
            }

            kinder.Add(objekte.Count);
        }

        objekte[1] = $"<< /Type /Pages /Kids [{string.Join(' ', kinder.Select(kind => $"{kind} 0 R"))}] /Count {seiten} >>";
        var pdf = new StringBuilder($"%PDF-1.4\n%marke:{marke}\n");
        var offsets = new List<int>();
        for (var index = 0; index < objekte.Count; index++)
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{index + 1} 0 obj\n{objekte[index]}\nendobj\n");
        }

        var xref = pdf.Length;
        pdf.Append($"xref\n0 {objekte.Count + 1}\n0000000000 65535 f \n");
        offsets.ForEach(offset => pdf.Append($"{offset:D10} 00000 n \n"));
        pdf.Append($"trailer\n<< /Size {objekte.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }

    private static MultipartFormDataContent Upload(byte[] inhalt, string titel = "Gescannte Testanleitung")
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(titel), "titel" },
            { new StringContent("Anleitung"), "art" },
            { new StringContent("2026"), "jahrVon" },
            { new StringContent("Test-Redaktion (erfunden)"), "herausgeber" },
            { new StringContent("2026-01-01"), "stand" },
        };
        var datei = new ByteArrayContent(inhalt);
        datei.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(datei, "datei", "scan.pdf");
        return form;
    }

    private static string Marke() => Guid.NewGuid().ToString("N")[..12];

    private static async Task<UnterlageBody> OkAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<UnterlageBody>())!;
        }
    }

    /// <summary>Until the text is read and the preparation is done (a few moments at most).</summary>
    private static async Task<DetailBody> FertigAsync(HttpClient client, string pfad)
    {
        var bis = DateTime.UtcNow.AddSeconds(30);
        DetailBody detail;
        do
        {
            detail = (await client.GetFromJsonAsync<DetailBody>(pfad))!;
            if (detail.Unterlage.Texterkennung != "Wartet" && detail.Unterlage.Vorbereitung != "Wartet")
            {
                return detail;
            }

            await Task.Delay(100);
        }
        while (DateTime.UtcNow < bis);
        return detail;
    }

    private static async Task<SteuerwissenSuche> SuchenAsync(Guid mandantId, string frage)
    {
        await using var scope = s_factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<MandantScope>().Open(mandantId);
        return await scope.ServiceProvider.GetRequiredService<ISteuerwissenService>().SuchenAsync(frage, 2026, 5, CancellationToken.None);
    }

    [TestMethod]
    public async Task Scan_IsStoredAtOnce_ReadInTheBackground_CutByPage_MarkedSearchable_AndItsPagesCounted()
    {
        using var work = await NewWorkspaceAsync(s_factory);
        using var fremd = await NewWorkspaceAsync(s_factory);
        var marke = Marke();

        var gespeichert = await OkAsync(await work.Client.PostAsync($"{work.Path}/unterlagen", Upload(ScanPdf(marke, 2))));
        var detail = await FertigAsync(work.Client, $"{work.Path}/unterlagen/{gespeichert.Id}");
        var suche = await SuchenAsync(work.MandantId, $"Erkannter Testtext {marke}");
        var verbrauch = (await work.Client.GetFromJsonAsync<JsonElement>(work.Assistent)).GetProperty("verbrauch");
        using var fremderBlick = await fremd.Client.GetAsync($"{work.Path}/unterlagen/{gespeichert.Id}");

        Assert.AreEqual(("Wartet", "Wartet", 0), (gespeichert.Texterkennung, gespeichert.Vorbereitung, gespeichert.Abschnitte), "Stored at once, read in the background.");
        Assert.AreEqual(("Erkannt", "Bereit", (string?)null), (detail.Unterlage.Texterkennung, detail.Unterlage.Vorbereitung, detail.Unterlage.TexterkennungProblem));
        CollectionAssert.AreEqual(new int?[] { 1, 2 }, detail.Abschnitte.Select(abschnitt => abschnitt.Seite).ToArray(), "Every section keeps its page.");
        Assert.AreEqual("Kapitel 1", detail.Abschnitte[0].Ueberschrift);
        Assert.IsFalse(detail.Abschnitte.Any(abschnitt => abschnitt.Text.Contains("<!--", StringComparison.Ordinal) || abschnitt.Text.Contains("Testkopf", StringComparison.Ordinal)), "Page marks, header and footer go.");
        Assert.IsTrue(suche.Treffer.Any(treffer => treffer.UnterlageId == gespeichert.Id && treffer.Seite is not null), "The recognised text is searched like every text.");
        Assert.AreEqual(2L, verbrauch.GetProperty("texterkennungSeiten").GetInt64());
        Assert.AreEqual(3L, verbrauch.GetProperty("texterkennungLimit").GetInt64());
        Assert.AreEqual(HttpStatusCode.NotFound, fremderBlick.StatusCode, "Another Mandant's people never see it.");
        Assert.IsFalse(s_log.Lines.Any(line => line.Contains($"Erkannter Testtext {marke}", StringComparison.Ordinal)), "No recognised text in the log.");
    }

    [TestMethod]
    public async Task Scan_RecognitionFails_ShowsWhy_ChargesNothing_AndNeuVorbereitenTriesAgain()
    {
        using var work = await NewWorkspaceAsync(s_factory);
        var marke = Marke();
        s_erkennung.Skripte[marke] = _ => Task.FromResult(TexterkennungAntwort.Failed(TexterkennungProblem.NichtErreichbar));

        var gespeichert = await OkAsync(await work.Client.PostAsync($"{work.Path}/unterlagen", Upload(ScanPdf(marke, 1))));
        var fehlgeschlagen = await FertigAsync(work.Client, $"{work.Path}/unterlagen/{gespeichert.Id}");
        var verbrauch = (await work.Client.GetFromJsonAsync<JsonElement>(work.Assistent)).GetProperty("verbrauch");
        s_erkennung.Skripte.TryRemove(marke, out _);
        using var nochmal = await work.Client.PostAsync($"{work.Path}/unterlagen/{gespeichert.Id}/vorbereitung", null);
        var wieder = await FertigAsync(work.Client, $"{work.Path}/unterlagen/{gespeichert.Id}");

        Assert.AreEqual(("Fehlgeschlagen", "NichtErreichbar", "Fehlgeschlagen", 0), (fehlgeschlagen.Unterlage.Texterkennung, fehlgeschlagen.Unterlage.TexterkennungProblem, fehlgeschlagen.Unterlage.Vorbereitung, fehlgeschlagen.Abschnitte.Length));
        Assert.AreEqual(0L, verbrauch.GetProperty("texterkennungSeiten").GetInt64(), "A failed recognition is not charged.");
        Assert.AreEqual(HttpStatusCode.OK, nochmal.StatusCode);
        Assert.AreEqual(("Erkannt", "Bereit", 1), (wieder.Unterlage.Texterkennung, wieder.Unterlage.Vorbereitung, wieder.Abschnitte.Length));
    }

    [TestMethod]
    public async Task Scan_NoTextOnItsPages_FailsAsKeinText_ButIsCharged()
    {
        using var work = await NewWorkspaceAsync(s_factory);
        var marke = Marke();
        s_erkennung.Skripte[marke] = _ => Task.FromResult(TexterkennungAntwort.Ok([new ErkannteSeite(1, "<!-- PageNumber=\"1\" -->")], 1, "Test"));

        var gespeichert = await OkAsync(await work.Client.PostAsync($"{work.Path}/unterlagen", Upload(ScanPdf(marke, 1))));
        var detail = await FertigAsync(work.Client, $"{work.Path}/unterlagen/{gespeichert.Id}");
        var verbrauch = (await work.Client.GetFromJsonAsync<JsonElement>(work.Assistent)).GetProperty("verbrauch");

        Assert.AreEqual(("Fehlgeschlagen", "KeinText"), (detail.Unterlage.Texterkennung, detail.Unterlage.TexterkennungProblem));
        Assert.AreEqual(1L, verbrauch.GetProperty("texterkennungSeiten").GetInt64(), "The service read the page; it is charged.");
    }

    [TestMethod]
    public async Task Scan_PagesOfTheMonth_AreLimited_AtTheUpload_AndAgainInTheBackground_AndTooLongIsRefused()
    {
        using var work = await NewWorkspaceAsync(s_factory);
        var (a, b, c) = (Marke(), Marke(), Marke());
        var tor = new TaskCompletionSource();
        s_erkennung.Skripte[a] = async eingabe =>
        {
            await tor.Task;
            return SkriptTexterkennung.Standard(a, eingabe);
        };

        // Limit 3 pages: while A waits nothing is counted yet, so B and C pass the upload; then A and B use all three.
        var erste = await OkAsync(await work.Client.PostAsync($"{work.Path}/unterlagen", Upload(ScanPdf(a, 2), "A")));
        await s_erkennung.AufgerufenAsync(a);
        var zweite = await OkAsync(await work.Client.PostAsync($"{work.Path}/unterlagen", Upload(ScanPdf(b, 1), "B")));
        var dritte = await OkAsync(await work.Client.PostAsync($"{work.Path}/unterlagen", Upload(ScanPdf(c, 2), "C")));
        tor.SetResult();
        var ersteFertig = await FertigAsync(work.Client, $"{work.Path}/unterlagen/{erste.Id}");
        var zweiteFertig = await FertigAsync(work.Client, $"{work.Path}/unterlagen/{zweite.Id}");
        var dritteFertig = await FertigAsync(work.Client, $"{work.Path}/unterlagen/{dritte.Id}");
        using var voll = await work.Client.PostAsync($"{work.Path}/unterlagen", Upload(ScanPdf(Marke(), 1), "D"));
        var gemischt = await OkAsync(await work.Client.PostAsync($"{work.Path}/unterlagen", Upload(ScanPdf(Marke(), 2, mitText: 1), "Gemischt")));
        using var zuLang = await work.Client.PostAsync($"{work.Path}/unterlagen", Upload(ScanPdf(Marke(), 5), "Zu lang"));

        Assert.AreEqual(("Erkannt", "Erkannt"), (ersteFertig.Unterlage.Texterkennung, zweiteFertig.Unterlage.Texterkennung));
        Assert.AreEqual(("Fehlgeschlagen", "LimitErreicht"), (dritteFertig.Unterlage.Texterkennung, dritteFertig.Unterlage.TexterkennungProblem), "Checked again right before the service is called.");
        Assert.AreEqual(0, s_erkennung.Aufrufe.GetValueOrDefault(c), "Nothing is sent once the pages are used up.");
        Assert.AreEqual(HttpStatusCode.UnprocessableEntity, voll.StatusCode);
        StringAssert.Contains((await voll.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString(), "Seiten der Texterkennung");
        Assert.AreEqual((null, 1), (gemischt.Texterkennung, gemischt.Abschnitte), "A half-scanned PDF that cannot be read keeps its text layer.");
        Assert.AreEqual(HttpStatusCode.UnprocessableEntity, zuLang.StatusCode);
        StringAssert.Contains((await zuLang.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString(), "mehr Seiten");
    }

    [TestMethod]
    public async Task Scan_ReplacesAVersion_LikeAFirstUpload()
    {
        using var work = await NewWorkspaceAsync(s_factory);
        var alt = await OkAsync(await work.Client.PostAsJsonAsync(
            $"{work.Path}/unterlagen/text",
            new { titel = "Getippte Fassung", art = "Anleitung", jahrVon = 2026, herausgeber = "Test-Redaktion (erfunden)", stand = "2026-01-01", text = "Der Testwert der getippten Fassung." }));
        var marke = Marke();

        var neu = await OkAsync(await work.Client.PostAsync($"{work.Path}/unterlagen/{alt.Id}/ersetzen", Upload(ScanPdf(marke, 1), "Gescannte Fassung")));
        var fertig = await FertigAsync(work.Client, $"{work.Path}/unterlagen/{neu.Id}");
        var alte = (await work.Client.GetFromJsonAsync<DetailBody>($"{work.Path}/unterlagen/{alt.Id}"))!;

        Assert.AreEqual("Wartet", neu.Texterkennung);
        Assert.AreEqual(("Erkannt", 1), (fertig.Unterlage.Texterkennung, fertig.Abschnitte.Length));
        Assert.AreEqual(neu.Id, alte.Unterlage.ErsetztDurchId);
    }

    [TestMethod]
    public async Task Scan_General_CountsAgainstThePagesOfTheGeneralUnterlagen()
    {
        var (admin, _) = await s_factory.SignInNewUserAsync(isAdmin: true);
        using var _ = admin;
        var vorher = (await admin.GetFromJsonAsync<JsonElement>("/api/admin/unterlagen/verbrauch")).GetProperty("seiten").GetInt64();

        var gespeichert = await OkAsync(await admin.PostAsync("/api/admin/unterlagen", Upload(ScanPdf(Marke(), 2))));
        var fertig = await FertigAsync(admin, $"/api/unterlagen/{gespeichert.Id}");
        var nachher = await admin.GetFromJsonAsync<JsonElement>("/api/admin/unterlagen/verbrauch");

        Assert.AreEqual("Erkannt", fertig.Unterlage.Texterkennung);
        Assert.AreEqual(vorher + 2, nachher.GetProperty("seiten").GetInt64());
        Assert.AreEqual(1000L, nachher.GetProperty("seitenLimit").GetInt64());
    }

    [TestMethod]
    public async Task Scan_DeletedWhileItIsRead_IsSkippedWithoutAWord_AndTheNextOneIsRead()
    {
        using var work = await NewWorkspaceAsync(s_factory);
        var marke = Marke();
        var tor = new TaskCompletionSource();
        s_erkennung.Skripte[marke] = async eingabe =>
        {
            await tor.Task;
            return SkriptTexterkennung.Standard(marke, eingabe);
        };
        var weg = await OkAsync(await work.Client.PostAsync($"{work.Path}/unterlagen", Upload(ScanPdf(marke, 1), "Wird gelöscht")));
        await s_erkennung.AufgerufenAsync(marke);

        await using (var scope = s_factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<MandantScope>().Open(work.MandantId);
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Set<MandantUnterlage>().Where(unterlage => unterlage.Id == weg.Id).ExecuteDeleteAsync();
        }

        tor.SetResult();
        var naechste = await OkAsync(await work.Client.PostAsync($"{work.Path}/unterlagen", Upload(ScanPdf(Marke(), 1), "Die nächste")));
        var fertig = await FertigAsync(work.Client, $"{work.Path}/unterlagen/{naechste.Id}");
        using var geloescht = await work.Client.GetAsync($"{work.Path}/unterlagen/{weg.Id}");

        Assert.AreEqual("Erkannt", fertig.Unterlage.Texterkennung);
        Assert.AreEqual(HttpStatusCode.NotFound, geloescht.StatusCode);
        Assert.IsFalse(s_log.Lines.Any(line => line.Contains($"Preparing Unterlage {weg.Id} failed", StringComparison.Ordinal)), "Skipped, not failed.");
    }

    [TestMethod]
    public async Task Start_ReadsTheScansThatWaited()
    {
        // An application of its own: stopping its preparation must not touch the tests running beside it.
        await using var factory = new ApiFactory
        {
            ConfigureTestServices = services =>
            {
                services.RemoveAll<ITexterkennung>();
                services.AddSingleton<ITexterkennung>(s_erkennung);
            },
        };
        await factory.InitializeAsync();
        using var work = await NewWorkspaceAsync(factory);
        var marke = Marke();
        var gespeichert = await OkAsync(await work.Client.PostAsync($"{work.Path}/unterlagen", Upload(ScanPdf(marke, 1))));
        await FertigAsync(work.Client, $"{work.Path}/unterlagen/{gespeichert.Id}");

        // Stopped, as before a restart; meanwhile the version waits for its text again, as if the process had ended mid-way.
        var dienst = factory.Services.GetServices<IHostedService>().OfType<UnterlagenVorbereitung>().Single();
        await dienst.StopAsync(CancellationToken.None);
        try
        {
            await using (var scope = factory.Services.CreateAsyncScope())
            {
                scope.ServiceProvider.GetRequiredService<MandantScope>().Open(work.MandantId);
                var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                await context.Set<MandantUnterlageAbschnitt>().Where(abschnitt => abschnitt.UnterlageId == gespeichert.Id).ExecuteDeleteAsync();
                (await context.Set<MandantUnterlage>().SingleAsync(unterlage => unterlage.Id == gespeichert.Id)).TextErkennen();
                await context.SaveChangesAsync();
            }

            var vorStart = (await work.Client.GetFromJsonAsync<DetailBody>($"{work.Path}/unterlagen/{gespeichert.Id}"))!;
            Assert.AreEqual(("Wartet", 0), (vorStart.Unterlage.Texterkennung, vorStart.Abschnitte.Length));
        }
        finally
        {
            await dienst.StartAsync(CancellationToken.None);
        }

        var nachStart = await FertigAsync(work.Client, $"{work.Path}/unterlagen/{gespeichert.Id}");

        Assert.AreEqual(("Erkannt", 1), (nachStart.Unterlage.Texterkennung, nachStart.Abschnitte.Length), "What waited at the start is read without anyone starting it again.");
        Assert.AreEqual(2, s_erkennung.Aufrufe[marke]);
    }

    /// <summary>
    /// The text recognition as the test scripts it: by the marker in the PDF a script of the test, or the standard answer –
    /// every page with a heading, a line of text with the marker and the page marks of the service.
    /// </summary>
    private sealed class SkriptTexterkennung : ITexterkennung
    {
        public bool IsAvailable => true;

        public ConcurrentDictionary<string, Func<TexterkennungEingabe, Task<TexterkennungAntwort>>> Skripte { get; } = new();

        public ConcurrentDictionary<string, int> Aufrufe { get; } = new();

        public static TexterkennungAntwort Standard(string marke, TexterkennungEingabe eingabe)
        {
            var text = Encoding.ASCII.GetString(eingabe.Inhalt.Span);
            var seiten = (text.Length - text.Replace("/Type /Page /Parent", string.Empty, StringComparison.Ordinal).Length) / "/Type /Page /Parent".Length;
            return TexterkennungAntwort.Ok(
                [.. Enumerable.Range(1, seiten).Select(seite => new ErkannteSeite(seite, $"<!-- PageHeader=\"Testkopf\" -->\n# Kapitel {seite}\n\nErkannter Testtext {marke} auf Seite {seite}.\n<!-- PageNumber=\"{seite}\" -->"))],
                seiten,
                "Test-Texterkennung");
        }

        public async Task<TexterkennungAntwort> ErkennenAsync(TexterkennungEingabe eingabe, CancellationToken cancellationToken)
        {
            var text = Encoding.ASCII.GetString(eingabe.Inhalt.Span);
            var anfang = text.IndexOf("%marke:", StringComparison.Ordinal) + "%marke:".Length;
            var marke = text[anfang..text.IndexOf('\n', anfang)];
            Aufrufe.AddOrUpdate(marke, 1, (_, anzahl) => anzahl + 1);
            return Skripte.TryGetValue(marke, out var skript) ? await skript(eingabe) : Standard(marke, eingabe);
        }

        /// <summary>Until the stand-in was called for the marker (a few moments at most).</summary>
        public async Task AufgerufenAsync(string marke)
        {
            for (var versuch = 0; versuch < 300 && !Aufrufe.ContainsKey(marke); versuch++)
            {
                await Task.Delay(100);
            }

            Assert.IsTrue(Aufrufe.ContainsKey(marke));
        }
    }
}
