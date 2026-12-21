using System.IO.Compression;
using System.Security.Cryptography;
using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Application.Postfach;
using HumerBuchhaltung.Application.Uploads;
using HumerBuchhaltung.Domain.Postfach;
using HumerBuchhaltung.Infrastructure.Bank;
using HumerBuchhaltung.Infrastructure.Belege.Erkennung;
using HumerBuchhaltung.Infrastructure.Postfach;

namespace HumerBuchhaltung.Infrastructure.Tests.Postfach;

/// <summary>
/// The invented mailbox of the demo mode: it answers like a real connector (from a moment on, oldest first, at most as many
/// as asked for, an attachment refused beyond the byte cap, only with its own access), and its files are what the demo cases
/// need – readable invoices that name the right firm, the terms and conditions, a doctor's letter, a Word file, a photo.
/// </summary>
[TestClass]
public sealed class DemoPostfachTests
{
    private static readonly DateTimeOffset Jetzt = new(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);
    private static readonly PostfachZugriff Zugriff = new(DemoPostfach.Zugriffswert);

    private static readonly string[] Pdfs =
    [
        DemoPostfachDokumente.Modulreinigung,
        DemoPostfachDokumente.Monitoring,
        DemoPostfachDokumente.MonitoringAgb,
        DemoPostfachDokumente.Druckerei,
        DemoPostfachDokumente.Mobilfunk,
        DemoPostfachDokumente.Autoservice,
        DemoPostfachDokumente.Bahnreisen,
        DemoPostfachDokumente.Baumarkt,
        DemoPostfachDokumente.Buerobedarf,
        DemoPostfachDokumente.Elektrohandel,
        DemoPostfachDokumente.Arztbrief,
    ];

    /// <summary>The marks of the two demo firms as the Stammdaten of the demo name them (firm, UID, persons).</summary>
    private static readonly string[] MerkmaleSonnenstrom = ["Sonnenstrom Muster GesbR", "Muster Anna u Bernd", "ATU12345678", "Anna Muster", "Bernd Beispiel"];

    private static readonly string[] MerkmaleVermittlung = ["Bernd Beispiel Vermittlung", "Bernd Beispiel"];

    private static DemoPostfach Postfach() => new(new StellbareZeit(Jetzt));

    private static async Task<IReadOnlyList<string>> ListeAsync(DemoPostfach postfach, string ordner, DateTimeOffset ab, int hoechstens = 100)
    {
        var antwort = await postfach.NachrichtenAsync(Zugriff, ordner, ab, hoechstens, CancellationToken.None);
        Assert.IsTrue(antwort.Ok, antwort.Problem?.ToString());
        return antwort.Wert!;
    }

    private static string Text(string dateiname) =>
        PostfachVorpruefungRegeln.TextAus(PdfTextschicht.Lesen(DemoPostfachDokumente.Datei(dateiname), CancellationToken.None, out _)!);

    [TestMethod]
    public async Task Ordner_ListsTheFourFoldersWithTheirPaths_AndTheAccount()
    {
        var postfach = Postfach();

        var ordner = (await postfach.OrdnerAsync(Zugriff, CancellationToken.None)).Wert!;
        var konto = (await postfach.KontoAsync(Zugriff, CancellationToken.None)).Wert!;

        CollectionAssert.AreEqual(
            new[] { "Posteingang", "Posteingang/Sonnenstrom", "Posteingang/Vermittlung", "Archiv" },
            ordner.Select(eintrag => eintrag.Pfad).ToArray());
        Assert.AreEqual(DemoPostfach.KontoAdresse, konto.Adresse);
        Assert.AreEqual(PostfachAnbieter.Microsoft, postfach.Anbieter);
    }

    [TestMethod]
    public async Task Nachrichten_OldestFirst_FromTheMomentOn_AtMostAsMany()
    {
        var postfach = Postfach();

        var alle = await ListeAsync(postfach, DemoPostfach.Posteingang, Jetzt.AddDays(-30));
        var empfangen = new List<DateTimeOffset>();
        foreach (var kennung in alle)
        {
            empfangen.Add((await postfach.NachrichtAsync(Zugriff, kennung, CancellationToken.None)).Wert!.EmpfangenAm);
        }

        var abVorgestern = await ListeAsync(postfach, DemoPostfach.Posteingang, Jetzt.AddDays(-3));
        var zwei = await ListeAsync(postfach, DemoPostfach.Posteingang, Jetzt.AddDays(-30), hoechstens: 2);

        Assert.HasCount(7, alle);
        CollectionAssert.AreEqual(empfangen.Order().ToList(), empfangen, "The oldest first, as Microsoft Graph lists them.");
        Assert.IsTrue(empfangen.All(wann => wann < Jetzt && wann > Jetzt.AddDays(-8)), "Received within the last days.");
        CollectionAssert.AreEqual(alle.Where((_, index) => empfangen[index] >= Jetzt.AddDays(-3)).ToList(), abVorgestern.ToList());
        CollectionAssert.AreEqual(alle.Take(2).ToList(), zwei.ToList());
        Assert.IsEmpty(await ListeAsync(postfach, DemoPostfach.Archiv, Jetzt.AddDays(-30)));
    }

    [TestMethod]
    public async Task Nachrichten_TheLaterInvoice_ArrivesOnlyWhenReleased()
    {
        var postfach = Postfach();

        var vorher = await ListeAsync(postfach, DemoPostfach.OrdnerSonnenstrom, Jetzt.AddDays(-30));
        var gesucht = await postfach.NachrichtAsync(Zugriff, DemoPostfach.SpaeterKennung, CancellationToken.None);
        postfach.WeitereFreigeben();
        var nachher = await ListeAsync(postfach, DemoPostfach.OrdnerSonnenstrom, Jetzt.AddDays(-30));

        Assert.HasCount(5, vorher);
        Assert.AreEqual(PostfachProblem.NichtGefunden, gesucht.Problem);
        CollectionAssert.AreEqual(vorher.Append(DemoPostfach.SpaeterKennung).ToList(), nachher.ToList(), "The newest, so it comes last.");
    }

    [TestMethod]
    public async Task AnhangOeffnen_RefusesBeyondTheByteCap_AndOpensWithin()
    {
        var postfach = Postfach();
        var nachricht = (await postfach.NachrichtAsync(Zugriff, "demo-nachricht-sonnenstrom-1", CancellationToken.None)).Wert!;
        var anhang = nachricht.Anhaenge.Single();

        var zuKlein = await postfach.AnhangOeffnenAsync(Zugriff, nachricht.Kennung, anhang.Kennung, anhang.Groesse - 1, CancellationToken.None);
        var genau = await postfach.AnhangOeffnenAsync(Zugriff, nachricht.Kennung, anhang.Kennung, anhang.Groesse, CancellationToken.None);
        var fremd = await postfach.AnhangOeffnenAsync(Zugriff, nachricht.Kennung, "kein-anhang", anhang.Groesse, CancellationToken.None);

        Assert.AreEqual(PostfachProblem.Abgelehnt, zuKlein.Problem);
        await using var inhalt = genau.Wert!;
        using var kopie = new MemoryStream();
        await inhalt.CopyToAsync(kopie);
        CollectionAssert.AreEqual(DemoPostfachDokumente.Datei(DemoPostfachDokumente.Modulreinigung), kopie.ToArray());
        Assert.AreEqual(PostfachProblem.NichtGefunden, fremd.Problem);
    }

    [TestMethod]
    public async Task EveryCall_WithAnotherAccess_IsNoLongerValid()
    {
        var postfach = Postfach();
        var fremd = new PostfachZugriff("ein-anderer-zugriff");

        Assert.AreEqual(PostfachProblem.AnmeldungUngueltig, (await postfach.KontoAsync(fremd, CancellationToken.None)).Problem);
        Assert.AreEqual(PostfachProblem.AnmeldungUngueltig, (await postfach.OrdnerAsync(fremd, CancellationToken.None)).Problem);
        Assert.AreEqual(PostfachProblem.AnmeldungUngueltig, (await postfach.NachrichtenAsync(fremd, DemoPostfach.Posteingang, Jetzt.AddDays(-30), 10, CancellationToken.None)).Problem);
        Assert.AreEqual(PostfachProblem.AnmeldungUngueltig, (await postfach.NachrichtAsync(fremd, "demo-nachricht-sonnenstrom-1", CancellationToken.None)).Problem);
        Assert.AreEqual(PostfachProblem.AnmeldungUngueltig, (await postfach.AnhangOeffnenAsync(fremd, "demo-nachricht-sonnenstrom-1", "demo-anhang-s1-1", 1_000_000, CancellationToken.None)).Problem);
        Assert.AreEqual(PostfachProblem.NichtGefunden, (await postfach.NachrichtenAsync(Zugriff, "kein-ordner", Jetzt.AddDays(-30), 10, CancellationToken.None)).Problem);
    }

    [TestMethod]
    public void EveryPdf_HasAReadableTextLayer_AndPassesTheUploadCheck()
    {
        foreach (var name in Pdfs)
        {
            var inhalt = DemoPostfachDokumente.Datei(name);
            var seiten = PdfTextschicht.Lesen(inhalt, CancellationToken.None, out _);

            Assert.IsNotNull(seiten, name);
            Assert.IsGreaterThan(40, seiten.Sum(seite => seite.Woerter.Sum(wort => wort.Text.Length)), name);
            Assert.AreEqual(new UploadCheckResult(UploadKind.Pdf, null), UploadCheck.Inspect(name, inhalt.Length, inhalt.AsSpan(0, UploadCheck.HeaderLength)), name);
            CollectionAssert.AreEqual(inhalt, DemoPostfachDokumente.Datei(name), "The same bytes every time.");
        }
    }

    [TestMethod]
    public void Texts_SayWhatTheDemoCasesNeed()
    {
        StringAssert.Contains(Text(DemoPostfachDokumente.MonitoringAgb), "Allgemeine Geschäftsbedingungen");
        StringAssert.Contains(Text(DemoPostfachDokumente.Arztbrief), "Arztbrief");
        Assert.DoesNotContain("Rechnung", Text(DemoPostfachDokumente.Arztbrief));
        foreach (var rechnung in DemoPostfachDokumente.Belege().Select(beleg => beleg.FileName))
        {
            StringAssert.Contains(Text(rechnung), "Rechnung", rechnung);
        }

        StringAssert.Contains(DemoPostfachDokumente.Elektrohandel, "Rechnung");
    }

    [TestMethod]
    public void Invoices_NameExactlyTheirFirm_AndNothingOfTheOther()
    {
        string[] sonnenstrom = [DemoPostfachDokumente.Modulreinigung, DemoPostfachDokumente.Monitoring, DemoPostfachDokumente.Mobilfunk, DemoPostfachDokumente.Baumarkt];
        string[] vermittlung = [DemoPostfachDokumente.Druckerei, DemoPostfachDokumente.Autoservice, DemoPostfachDokumente.Bahnreisen, DemoPostfachDokumente.Buerobedarf];

        foreach (var name in sonnenstrom)
        {
            var text = Text(name);
            StringAssert.Contains(text, "Sonnenstrom Muster GesbR", name);
            Assert.IsFalse(MerkmaleVermittlung.Any(merkmal => text.Contains(merkmal, StringComparison.OrdinalIgnoreCase)), name);
        }

        foreach (var name in vermittlung)
        {
            var text = Text(name);
            StringAssert.Contains(text, "Bernd Beispiel Vermittlung", name);
            Assert.IsFalse(MerkmaleSonnenstrom.Except(MerkmaleVermittlung).Any(merkmal => text.Contains(merkmal, StringComparison.OrdinalIgnoreCase)), name);
        }

        var kunde = Text(DemoPostfachDokumente.Elektrohandel);
        Assert.IsFalse(MerkmaleSonnenstrom.Concat(MerkmaleVermittlung).Any(merkmal => kunde.Contains(merkmal, StringComparison.OrdinalIgnoreCase)));
        StringAssert.Contains(kunde, "Kunde");
    }

    [TestMethod]
    public void WordFile_IsAnOfficeDocument_TheUploadCheckDoesNotKnow()
    {
        var inhalt = DemoPostfachDokumente.Datei(DemoPostfachDokumente.Angebot);

        using var zip = new ZipArchive(new MemoryStream(inhalt), ZipArchiveMode.Read);

        Assert.IsNotNull(zip.GetEntry("word/document.xml"));
        Assert.IsNotNull(zip.GetEntry("[Content_Types].xml"));
        Assert.AreEqual(UploadProblem.UnknownContent, UploadCheck.Inspect(DemoPostfachDokumente.Angebot, inhalt.Length, inhalt.AsSpan(0, UploadCheck.HeaderLength)).Problem);
    }

    [TestMethod]
    public void Kassenbon_IsABaselineJpeg_WithoutTextLayer()
    {
        var inhalt = DemoPostfachDokumente.Datei(DemoPostfachDokumente.Kassenbon);
        var sof = inhalt.AsSpan().IndexOf((ReadOnlySpan<byte>)[0xFF, 0xC0]);

        Assert.AreEqual(new UploadCheckResult(UploadKind.Jpeg, null), UploadCheck.Inspect(DemoPostfachDokumente.Kassenbon, inhalt.Length, inhalt.AsSpan(0, UploadCheck.HeaderLength)));
        Assert.IsGreaterThan(0, sof, "A baseline frame.");
        Assert.AreEqual(320, (inhalt[sof + 5] << 8) | inhalt[sof + 6], "Height.");
        Assert.AreEqual(240, (inhalt[sof + 7] << 8) | inhalt[sof + 8], "Width.");
        CollectionAssert.AreEqual(new byte[] { 0xFF, 0xD9 }, inhalt[^2..]);
        Assert.IsTrue(BelegFiles.IsAccepted(UploadKind.Jpeg));
    }

    [TestMethod]
    public async Task DemoBelegErkennung_KnowsEveryInvoiceOfTheMailbox_ByItsChecksum()
    {
        var erkennung = new DemoBelegErkennung { Dauer = TimeSpan.Zero };

        foreach (var (name, inhalt) in DemoPostfachDokumente.Belege())
        {
            var antwort = await erkennung.ErkennenAsync(
                new BelegErkennungEingabe(Guid.NewGuid(), "application/pdf", Convert.ToHexStringLower(SHA256.HashData(inhalt)), inhalt.Length, new MemoryStream(inhalt)),
                CancellationToken.None);
            var beleg = antwort.Beleg!;

            Assert.AreEqual(DemoBelegErkennung.QuelleText, beleg.Quelle, name);
            Assert.IsNotNull(beleg.Belegnummer, name);
            Assert.AreEqual(beleg.SummeBrutto!.Wert, beleg.SummeNetto!.Wert + beleg.SummeUmsatzsteuer!.Wert, name);
            Assert.AreEqual(beleg.SummeNetto.Wert, beleg.Positionen.Sum(position => position.Netto!.Wert), name);
            StringAssert.Contains(Text(name), beleg.Belegnummer.Wert, name);
        }
    }
}
