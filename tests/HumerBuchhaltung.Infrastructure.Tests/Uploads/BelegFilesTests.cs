using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Application.Uploads;

namespace HumerBuchhaltung.Infrastructure.Tests.Uploads;

[TestClass]
public sealed class BelegFilesTests
{
    [TestMethod]
    public void KindsKeptAsBeleg_AreWhatEveryBrowserShows()
    {
        Assert.AreEqual("application/pdf", BelegFiles.MediaType(UploadKind.Pdf));
        Assert.AreEqual("image/jpeg", BelegFiles.MediaType(UploadKind.Jpeg));
        Assert.AreEqual("image/png", BelegFiles.MediaType(UploadKind.Png));
        Assert.AreEqual("image/webp", BelegFiles.MediaType(UploadKind.Webp));
        Assert.IsFalse(BelegFiles.IsAccepted(UploadKind.Heic), "Only Safari shows HEIC.");
        Assert.AreEqual(".jpg", BelegFiles.Extension(UploadKind.Jpeg));
    }

    [TestMethod]
    [DataRow("Rechnung.pdf", "Rechnung.pdf")]
    [DataRow(@"C:\fakepath\Rechnung.pdf", "Rechnung.pdf")]
    [DataRow("ordner/unterordner/Foto.jpg", "Foto.jpg")]
    [DataRow("  Beleg\u0000\u0007 Oktober.pdf ", "Beleg Oktober.pdf")]
    [DataRow("   ", null)]
    [DataRow(null, null)]
    [DataRow("ordner/", null)]
    public void FileName_IsCleanedForShowing(string? input, string? expected) =>
        Assert.AreEqual(expected, BelegFiles.CleanFileName(input, 255));

    [TestMethod]
    public void LongFileName_IsShortened_AndKeepsItsEnding()
    {
        var cleaned = BelegFiles.CleanFileName(new string('a', 300) + ".pdf", 255);

        Assert.AreEqual(255, cleaned!.Length);
        Assert.EndsWith(".pdf", cleaned);
    }
}
