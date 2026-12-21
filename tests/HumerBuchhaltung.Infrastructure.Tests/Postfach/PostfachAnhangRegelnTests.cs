using HumerBuchhaltung.Application.Postfach;
using HumerBuchhaltung.Domain.Postfach;

namespace HumerBuchhaltung.Infrastructure.Tests.Postfach;

/// <summary>
/// Which attachments of a fetched mail are loaded, and from when on mails count, against invented mails as the providers
/// list them: an invoice with a logo in the signature, a forwarded mail as attachment, a scan too large, a mail with a dozen
/// files. Every name and size is invented.
/// </summary>
[TestClass]
public sealed class PostfachAnhangRegelnTests
{
    private const long Max = 25 * 1024 * 1024;

    private static readonly TimeZoneInfo Wien = TimeZoneInfo.FindSystemTimeZoneById("Europe/Vienna");

    private static PostfachAnhangEintrag Datei(string kennung, long groesse = 40_000, bool eingebettet = false, bool istDatei = true) =>
        new(kennung, $"{kennung}.pdf", "application/pdf", groesse, eingebettet, istDatei);

    [TestMethod]
    public void Waehlen_EmbeddedPicture_IsLeftOut_AndNotCounted()
    {
        var auswahl = PostfachAnhangRegeln.Waehlen([Datei("logo", 3_000, eingebettet: true), Datei("rechnung")], 10, Max);

        Assert.HasCount(1, auswahl);
        Assert.AreEqual(("rechnung", 1, true), (auswahl[0].Eintrag.Kennung, auswahl[0].Nr, auswahl[0].Laden));
    }

    [TestMethod]
    public void Waehlen_AttachedMailOrLink_IsNotSupported_WithoutLoading()
    {
        var auswahl = PostfachAnhangRegeln.Waehlen([Datei("weitergeleitet", istDatei: false), Datei("rechnung")], 10, Max);

        Assert.AreEqual(PostfachAnhangErgebnis.NichtUnterstuetzt, auswahl[0].Ergebnis);
        Assert.IsTrue(auswahl[1].Laden);
        Assert.AreEqual((1, 2), (auswahl[0].Nr, auswahl[1].Nr));
    }

    [TestMethod]
    public void Waehlen_FileLargerThanABeleg_IsTooLarge_ByItsStatedSize()
    {
        var auswahl = PostfachAnhangRegeln.Waehlen([Datei("scan", Max + 1), Datei("genau", Max)], 10, Max);

        Assert.AreEqual(PostfachAnhangErgebnis.ZuGross, auswahl[0].Ergebnis);
        Assert.IsTrue(auswahl[1].Laden, "Exactly the limit is still a Beleg.");
    }

    [TestMethod]
    public void Waehlen_BeyondTheLimit_FurtherFilesAreTooMany_AndWhatIsNotLoadedDoesNotCount()
    {
        List<PostfachAnhangEintrag> anhaenge = [Datei("keine-datei", istDatei: false), Datei("zu-gross", Max + 1), .. Enumerable.Range(1, 4).Select(nr => Datei($"datei-{nr}"))];

        var auswahl = PostfachAnhangRegeln.Waehlen(anhaenge, 3, Max);

        CollectionAssert.AreEqual(
            new PostfachAnhangErgebnis?[] { PostfachAnhangErgebnis.NichtUnterstuetzt, PostfachAnhangErgebnis.ZuGross, null, null, null, PostfachAnhangErgebnis.ZuViele },
            auswahl.Select(entry => entry.Ergebnis).ToArray());
        CollectionAssert.AreEqual(new[] { 1, 2, 3, 4, 5, 6 }, auswahl.Select(entry => entry.Nr).ToArray());
    }

    [TestMethod]
    public void Waehlen_IdentifierThatCannotBeKept_IsLeftOut()
    {
        var auswahl = PostfachAnhangRegeln.Waehlen([Datei(" "), Datei(new string('a', PostfachAnhang.AnhangKennungMaxLength + 1)), Datei("rechnung")], 10, Max);

        Assert.AreEqual(("rechnung", 1), (auswahl.Single().Eintrag.Kennung, auswahl.Single().Nr));
    }

    [TestMethod]
    public void Ab_IsMidnightInVienna_InWinterAndSummer()
    {
        Assert.AreEqual(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.FromHours(1)), PostfachAnhangRegeln.Ab(new DateOnly(2026, 12, 1), Wien));
        Assert.AreEqual(new DateTimeOffset(2026, 7, 1, 0, 0, 0, TimeSpan.FromHours(2)), PostfachAnhangRegeln.Ab(new DateOnly(2026, 7, 1), Wien));
    }

    [TestMethod]
    public void Monatsbeginn_FollowsTheCalendarInVienna_NotInUtc()
    {
        // 31 December, 23:30 UTC is already 1 January in Vienna.
        var silvester = new DateTimeOffset(2026, 12, 31, 23, 30, 0, TimeSpan.Zero);

        Assert.AreEqual(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.FromHours(1)), PostfachAnhangRegeln.Monatsbeginn(silvester, Wien));
        Assert.AreEqual(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.FromHours(1)), PostfachAnhangRegeln.Monatsbeginn(silvester.AddHours(-1), Wien));
    }

    [TestMethod]
    public void ZuKlaeren_EverythingNotTakenOver_ButNotWhatIsABelegOrMoved()
    {
        var zuKlaeren = Enum.GetValues<PostfachAnhangErgebnis>().Where(PostfachAnhangRegeln.ZuKlaeren).ToArray();

        CollectionAssert.AreEquivalent(
            new[] { PostfachAnhangErgebnis.KeinBeleg, PostfachAnhangErgebnis.NichtUnterstuetzt, PostfachAnhangErgebnis.ZuGross, PostfachAnhangErgebnis.ZuViele, PostfachAnhangErgebnis.NichtLesbar },
            zuKlaeren);
    }

    [TestMethod]
    [DataRow("rechnung.pdf", "application/pdf", true)]
    [DataRow("scan", "application/PDF; name=scan", true)]
    [DataRow("foto.jpeg", null, true)]
    [DataRow("bild", "image/webp", true)]
    [DataRow("BON.PNG", "application/octet-stream", true)]
    [DataRow("notiz.txt", "text/plain", false)]
    [DataRow("tabelle.xlsx", null, false)]
    [DataRow(null, null, false)]
    public void PdfOderBild_ByStatedTypeOrExtension(string? dateiname, string? medientyp, bool erwartet)
    {
        Assert.AreEqual(erwartet, PostfachAnhangRegeln.PdfOderBild(new PostfachAnhangEintrag("a", dateiname, medientyp, 100, false, true)));
    }

    [TestMethod]
    public void PdfOderBild_NeverForAnEmbeddedPictureOrSomethingThatIsNoFile()
    {
        Assert.IsFalse(PostfachAnhangRegeln.PdfOderBild(new PostfachAnhangEintrag("a", "logo.png", "image/png", 100, true, true)));
        Assert.IsFalse(PostfachAnhangRegeln.PdfOderBild(new PostfachAnhangEintrag("b", "weiter.pdf", "application/pdf", 100, false, false)));
    }
}
