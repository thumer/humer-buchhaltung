using System.Text.Json;
using System.Text.Json.Serialization;
using HumerBuchhaltung.Domain.Buchhaltung;
using App = HumerBuchhaltung.Application.Uebernahmen;

namespace HumerBuchhaltung.Uebernahme.Tests;

/// <summary>What the tool writes is what the application reads: the same file passes the application's strict check.</summary>
[TestClass]
public sealed class TransferFileContractTests
{
    private static readonly JsonSerializerOptions ApiJson = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    [TestMethod]
    public void WrittenFile_PassesTheApplicationsCheck_WithEveryRowAndTotal()
    {
        using var source = new TempFolder();
        using var target = new TempFolder();
        Muster.Quartal(1)
            .Text("A34", "Eigenleistung")
            .Date("A35", 2026, 2, 1).Text("B35", "Wechselrichter tauschen").Text("C35", "2 Std a 40").Number("D35", 80.00)
            .Save(source.Path, Muster.FileName(1));
        Muster.Quartal(2)
            .Income(10, new DateOnly(2026, 6, 29), Muster.Abnehmer, "Stromerzeugung Mai 26 Storno", -310.05)
            .Save(source.Path, Muster.FileName(2));
        var file = target.File("uebernahme.privat.json");

        var exit = Cli.Run(["read", "--year", "2026", "--folder", source.Path, "--target", file], TextWriter.Null, TextWriter.Null, new FixedTime(DateTimeOffset.UnixEpoch));

        Assert.AreEqual(Cli.Ok, exit);
        var datei = JsonSerializer.Deserialize<App.UebernahmeDatei>(File.ReadAllBytes(file), ApiJson)!;
        Assert.IsEmpty(App.UebernahmeRegeln.Pruefen(datei));
        Assert.HasCount(2, datei.Quartale!);
        var q1 = datei.Quartale![0];
        Assert.HasCount(10, q1.Buchungen!);
        Assert.AreEqual(App.UebernahmeAbschnitt.Eigenleistung, q1.Buchungen!.Single(buchung => buchung.Quelle!.Zeile == 35).Abschnitt);
        var gutschrift = q1.Buchungen!.Single(buchung => buchung.Quelle!.Zeile == 7);
        Assert.AreEqual(BuchungArt.Einnahme, gutschrift.Art);
        Assert.AreEqual("strom muster ag", App.UebernahmeRegeln.Normalisieren(gutschrift.Partner!.Name));
        Assert.AreEqual(gutschrift.Partner.Normalisiert, App.UebernahmeRegeln.Normalisieren(gutschrift.Partner.Name), "Tool and application normalise names the same way.");
        Assert.AreEqual(Muster.EinnahmenNetto, q1.Kontrollsummen!.First(summe => summe.Bedeutung == "EinnahmenNetto" && summe.Art == "Quartalssumme").Wert);
        Assert.AreEqual(Muster.Vorsteuer, q1.Berechnet!.Vorsteuer);
        Assert.IsTrue(datei.Quartale[1].Buchungen!.Single(buchung => buchung.Quelle!.Zeile == 10).Hinweise!.Any(hinweis => hinweis.Stufe == App.UebernahmeStufe.Info));

        // The same row read again has the same fingerprint, so it is recognised as taken over.
        var again = JsonSerializer.Deserialize<App.UebernahmeDatei>(File.ReadAllBytes(file), ApiJson)!;
        Assert.AreEqual(App.UebernahmeRegeln.Fingerabdruck(gutschrift), App.UebernahmeRegeln.Fingerabdruck(again.Quartale![0].Buchungen![0]));
    }
}
