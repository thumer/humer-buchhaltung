using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Eigenverbrauch;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Tests.Eigenverbrauch;

/// <summary>The invariants of the Eigenverbrauch of a year and site. Fictitious figures of a house with a 6,6 kWp roof plant.</summary>
[TestClass]
public sealed class EigenverbrauchJahrTests
{
    private static readonly Guid MandantId = Guid.CreateVersion7();
    private static readonly Guid Wohnhaus = Guid.CreateVersion7();
    private static readonly Guid Lieferant = Guid.CreateVersion7();
    private static readonly Confirmation ByAnna = new(Guid.CreateVersion7(), new DateTimeOffset(2027, 1, 20, 9, 0, 0, TimeSpan.Zero));

    private static EigenverbrauchJahr Neu() => EigenverbrauchJahr.Create(Guid.CreateVersion7(), MandantId, 2026, Wohnhaus, EigenverbrauchJahrData.Standard);

    private static EigenverbrauchQuelleData Quelle(EigenverbrauchMenge menge, decimal kwh, EigenverbrauchQuellenArt art = EigenverbrauchQuellenArt.Netzbetreiber) =>
        new(menge, art, kwh, null, null, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), null);

    private static EigenverbrauchRechnungszeileData Rechnung(int vonMonat, int bisMonat, decimal kwh, decimal kosten) =>
        new(new DateOnly(2026, vonMonat, 1), new DateOnly(2026, bisMonat, 1).AddMonths(1).AddDays(-1), Lieferant, kwh, kosten, null, null, null);

    /// <summary>Bought 3.200 kWh, produced 6.100 kWh, fed in 3.900 kWh: 2.200 kWh self-consumed, 5.400 kWh used at the house.</summary>
    private static EigenverbrauchJahr MitMengen()
    {
        var jahr = Neu();
        jahr.AddQuelle(Guid.CreateVersion7(), Quelle(EigenverbrauchMenge.Zukauf, 3_200m));
        jahr.AddQuelle(Guid.CreateVersion7(), Quelle(EigenverbrauchMenge.Erzeugung, 6_100m, EigenverbrauchQuellenArt.Wechselrichterportal));
        jahr.AddQuelle(Guid.CreateVersion7(), Quelle(EigenverbrauchMenge.Verkauf, 3_900m));
        jahr.AddRechnungszeile(Guid.CreateVersion7(), Rechnung(1, 6, 1_700m, 255.00m));
        return jahr;
    }

    private static readonly EigenverbrauchErgebnis Ergebnis = new(2_200m, 0.15m, 330.00m, 0m, 330.00m);

    [TestMethod]
    public void Quantities_GiveConsumptionOfTheSiteAndSelfConsumedPvElectricity()
    {
        var jahr = MitMengen();

        Assert.AreEqual(5_400m, jahr.Standortverbrauch, "Zukauf + Erzeugung − Verkauf.");
        Assert.AreEqual(2_200m, jahr.EigenverbrauchKwh, "Erzeugung − Verkauf.");
        Assert.IsNull(Neu().EigenverbrauchKwh, "Without chosen sources there is nothing to say.");
    }

    [TestMethod]
    public void FirstSourceOfAQuantity_IsChosen_ASecondNeedsAPersonsChoice()
    {
        var jahr = MitMengen();
        var erste = jahr.GewaehlteQuelle(EigenverbrauchMenge.Zukauf)!;
        var version = jahr.Version;

        var rechnungen = jahr.AddQuelle(Guid.CreateVersion7(), Quelle(EigenverbrauchMenge.Zukauf, 3_180m, EigenverbrauchQuellenArt.Lieferantenrechnungen));

        Assert.AreSame(erste, jahr.GewaehlteQuelle(EigenverbrauchMenge.Zukauf), "A second figure does not replace the chosen one by itself.");
        Assert.IsFalse(rechnungen.Gewaehlt);

        jahr.WaehleQuelle(rechnungen.Id);

        Assert.AreSame(rechnungen, jahr.GewaehlteQuelle(EigenverbrauchMenge.Zukauf));
        Assert.IsFalse(erste.Gewaehlt);
        Assert.AreEqual(3_180m, jahr.MengeKwh(EigenverbrauchMenge.Zukauf));
        Assert.AreEqual(version + 2, jahr.Version, "Every change of a source raises the version of the year.");
    }

    [TestMethod]
    public void RemovingTheChosenOfTwo_LeavesTheOtherChosen_MovingAChosenOneKeepsOnePerQuantity()
    {
        var jahr = MitMengen();
        var zweite = jahr.AddQuelle(Guid.CreateVersion7(), Quelle(EigenverbrauchMenge.Zukauf, 3_180m));
        var erste = jahr.GewaehlteQuelle(EigenverbrauchMenge.Zukauf)!;

        jahr.RemoveQuelle(erste.Id);
        Assert.AreSame(zweite, jahr.GewaehlteQuelle(EigenverbrauchMenge.Zukauf));

        // The only Verkauf moves to Zukauf, which has a chosen one: it is not chosen there, and Verkauf has none left.
        var verkauf = jahr.GewaehlteQuelle(EigenverbrauchMenge.Verkauf)!;
        jahr.ChangeQuelle(verkauf.Id, verkauf.ToData() with { Menge = EigenverbrauchMenge.Zukauf });

        Assert.AreSame(zweite, jahr.GewaehlteQuelle(EigenverbrauchMenge.Zukauf));
        Assert.IsNull(jahr.GewaehlteQuelle(EigenverbrauchMenge.Verkauf));
        Assert.AreEqual(1, jahr.Quellen.Count(quelle => quelle.Gewaehlt && quelle.Menge == EigenverbrauchMenge.Zukauf));
    }

    [TestMethod]
    public void MeterReading_IsTheDifferenceOfTheTwoReadings()
    {
        var ablesung = new EigenverbrauchQuelleData(EigenverbrauchMenge.Zukauf, EigenverbrauchQuellenArt.Zaehlerstand, 3_200m, 41_250.5m, 44_450.5m, new DateOnly(2026, 1, 2), new DateOnly(2027, 1, 2), null);

        Assert.IsEmpty(EigenverbrauchQuelle.Validate(ablesung, 2026));
        CollectionAssert.AreEqual(new[] { "kwh" }, EigenverbrauchQuelle.Validate(ablesung with { Kwh = 3_000m }, 2026).Select(error => error.Field).ToArray());
        CollectionAssert.AreEqual(new[] { "zaehlerstandEnde" }, EigenverbrauchQuelle.Validate(ablesung with { ZaehlerstandEnde = 40_000m }, 2026).Select(error => error.Field).ToArray());
        CollectionAssert.AreEqual(new[] { "art" }, EigenverbrauchQuelle.Validate(ablesung with { Art = EigenverbrauchQuellenArt.Netzbetreiber }, 2026).Select(error => error.Field).ToArray());
        CollectionAssert.AreEqual(new[] { "von" }, EigenverbrauchQuelle.Validate(ablesung with { Von = new DateOnly(2027, 1, 2), Bis = new DateOnly(2027, 12, 31) }, 2026).Select(error => error.Field).ToArray());
    }

    [TestMethod]
    public void InvoiceLine_TouchesTheYear_HasKwhAndANonNegativeCost()
    {
        var ueberJahresgrenze = Rechnung(1, 6, 1_700m, 255.00m) with { Von = new DateOnly(2025, 11, 1) };

        Assert.IsEmpty(EigenverbrauchRechnungszeile.Validate(ueberJahresgrenze, 2026), "An invoice from November to June belongs to both years.");
        CollectionAssert.AreEquivalent(
            new[] { ("kwh", FieldErrorCode.OutOfRange), ("energiekostenNetto", FieldErrorCode.OutOfRange), ("lieferantId", FieldErrorCode.Required) },
            EigenverbrauchRechnungszeile.Validate(Rechnung(1, 6, 0m, -1m) with { LieferantId = null }, 2026).Select(error => (error.Field, error.Code)).ToArray());
        CollectionAssert.AreEqual(new[] { "von" }, EigenverbrauchRechnungszeile.Validate(Rechnung(1, 6, 1m, 1m) with { Von = new DateOnly(2027, 1, 1), Bis = new DateOnly(2027, 3, 31) }, 2026).Select(error => error.Field).ToArray());
    }

    [TestMethod]
    public void Settings_StateWhatCountsAndWhy_AndTheUmsatzsteuerAsAChoice()
    {
        static IEnumerable<(string, FieldErrorCode)> Errors(EigenverbrauchJahrData data) => EigenverbrauchJahr.Validate(data).Select(error => (error.Field, error.Code));

        Assert.IsEmpty(Errors(EigenverbrauchJahrData.Standard));
        Assert.AreEqual(Preisbestandteile.Energiepreis, EigenverbrauchJahrData.Standard.Preisbestandteile);
        Assert.AreEqual(EigenverbrauchUmsatzsteuer.KeineUmsatzsteuer, EigenverbrauchJahrData.Standard.Umsatzsteuer);
        Assert.IsEmpty(Errors(EigenverbrauchJahrData.Standard with { Umsatzsteuer = EigenverbrauchUmsatzsteuer.Umsatzsteuerpflichtig, Steuerschluessel = "USt20" }));
        CollectionAssert.AreEqual(new[] { ("steuerschluessel", FieldErrorCode.Required) }, Errors(EigenverbrauchJahrData.Standard with { Umsatzsteuer = EigenverbrauchUmsatzsteuer.Umsatzsteuerpflichtig }).ToArray());
        CollectionAssert.AreEqual(new[] { ("steuerschluessel", FieldErrorCode.Inconsistent) }, Errors(EigenverbrauchJahrData.Standard with { Steuerschluessel = "USt20" }).ToArray());
        CollectionAssert.AreEqual(new[] { ("preisbestandteile", FieldErrorCode.Required) }, Errors(EigenverbrauchJahrData.Standard with { Preisbestandteile = 0 }).ToArray());
        CollectionAssert.AreEqual(new[] { ("preisbestandteile", FieldErrorCode.InvalidValue) }, Errors(EigenverbrauchJahrData.Standard with { Preisbestandteile = (Preisbestandteile)32 }).ToArray());
        CollectionAssert.AreEqual(new[] { ("preisbestandteileBegruendung", FieldErrorCode.Required) }, Errors(EigenverbrauchJahrData.Standard with { PreisbestandteileBegruendung = " " }).ToArray());
    }

    [TestMethod]
    public void Valuation_StartsWithAnOwnValue_WhichComesWithItsSource()
    {
        static IEnumerable<(string, FieldErrorCode)> Errors(EigenverbrauchJahrData data) => EigenverbrauchJahr.Validate(data).Select(error => (error.Field, error.Code));
        var eigener = EigenverbrauchJahrData.Standard with { EigenerWertCent = 2.857m, EigenerWertQuelle = "Durchschnittlicher Einspeisepreis laut Portal" };
        var zukauf = EigenverbrauchJahrData.Standard with { Methode = Bewertungsmethode.Durchschnittspreis };

        Assert.AreEqual(Bewertungsmethode.EigenerWert, EigenverbrauchJahrData.Standard.Methode, "The family's way is the start of a year without predecessor.");
        Assert.IsNull(EigenverbrauchJahrData.Standard.EigenerWert, "Still to be entered.");
        Assert.IsEmpty(Errors(eigener));
        Assert.AreEqual(new EigenverbrauchEigenerWert(2.857m, "Durchschnittlicher Einspeisepreis laut Portal"), eigener.EigenerWert);
        Assert.IsEmpty(Errors(zukauf));
        CollectionAssert.AreEqual(new[] { ("eigenerWertQuelle", FieldErrorCode.Required) }, Errors(eigener with { EigenerWertQuelle = " " }).ToArray(), "A value without its source is refused.");
        CollectionAssert.AreEqual(new[] { ("eigenerWertCent", FieldErrorCode.Required) }, Errors(eigener with { EigenerWertCent = null }).ToArray());
        CollectionAssert.AreEqual(new[] { ("eigenerWertCent", FieldErrorCode.InvalidValue) }, Errors(eigener with { EigenerWertCent = 2.8571m }).ToArray());
        CollectionAssert.AreEqual(new[] { ("eigenerWertCent", FieldErrorCode.OutOfRange) }, Errors(eigener with { EigenerWertCent = 0m }).ToArray());
        CollectionAssert.AreEqual(new[] { ("eigenerWertCent", FieldErrorCode.OutOfRange) }, Errors(eigener with { EigenerWertCent = 100m }).ToArray());
        CollectionAssert.AreEqual(new[] { ("eigenerWertCent", FieldErrorCode.Inconsistent) }, Errors(zukauf with { EigenerWertCent = 2.9m, EigenerWertQuelle = "Portal" }).ToArray());
    }

    [TestMethod]
    public void OwnValue_IsProposedForTheNextYear_ToBeChecked_UntilAPersonConfirmsIt()
    {
        var vorjahr = EigenverbrauchJahr.Create(Guid.CreateVersion7(), MandantId, 2025, Wohnhaus, EigenverbrauchJahrData.Standard with { EigenerWertCent = 3.1m, EigenerWertQuelle = "Portal" });

        var neu = EigenverbrauchJahr.Create(Guid.CreateVersion7(), MandantId, 2026, Wohnhaus, vorjahr.ToData().FuerFolgejahr());
        var vorgeschlagen = neu.EigenerWert;
        neu.Change(neu.ToData());

        Assert.AreEqual(new EigenverbrauchEigenerWert(3.1m, "Portal", ZuPruefen: true), vorgeschlagen, "Last year's value, marked „bitte für dieses Jahr prüfen“.");
        Assert.AreEqual(new EigenverbrauchEigenerWert(3.1m, "Portal"), neu.EigenerWert, "Saving the settings confirms it.");
        Assert.IsFalse(EigenverbrauchJahrData.Standard.FuerFolgejahr().EigenerWertZuPruefen, "Nothing to check without a value.");
        Assert.AreEqual(
            Bewertungsmethode.Durchschnittspreis,
            EigenverbrauchJahr.Create(Guid.CreateVersion7(), MandantId, 2027, Wohnhaus, (EigenverbrauchJahrData.Standard with { Methode = Bewertungsmethode.Durchschnittspreis }).FuerFolgejahr()).Methode,
            "The choice of the valuation is carried over.");
    }

    [TestMethod]
    public void Valuation_CannotChangeAfterTheTransfer()
    {
        var jahr = MitMengen();
        jahr.Uebernehmen(Ergebnis, Guid.CreateVersion7(), ByAnna, "Wohnhaus", _ => null);

        Assert.AreEqual(
            EigenverbrauchViolation.Uebernommen,
            Assert.ThrowsExactly<EigenverbrauchException>(() => jahr.Change(EigenverbrauchJahrData.Standard with { Methode = Bewertungsmethode.Durchschnittspreis })).Violation);
        Assert.AreEqual(Bewertungsmethode.EigenerWert, jahr.Snapshot!.Methode, "The snapshot names the valuation.");
    }

    [TestMethod]
    public void Transfer_StoresTheResultAndASnapshot_AndFromThenOnNothingChanges()
    {
        var jahr = MitMengen();
        var buchungId = Guid.CreateVersion7();

        jahr.Uebernehmen(Ergebnis, buchungId, ByAnna, "Wohnhaus", _ => "Strom Muster AG");

        Assert.IsTrue(jahr.IsUebernommen);
        Assert.AreEqual(Ergebnis, jahr.Ergebnis);
        Assert.AreEqual((buchungId, ByAnna.UserId, ByAnna.At), (jahr.BuchungId!.Value, jahr.UebernommenVon!.Value, jahr.UebernommenAm!.Value));
        var snapshot = jahr.Snapshot!;
        Assert.AreEqual(("Wohnhaus", 3, 1, Ergebnis), (snapshot.StandortName, snapshot.Quellen.Count, snapshot.Rechnungszeilen.Count, snapshot.Ergebnis));
        Assert.AreEqual("Strom Muster AG", snapshot.Rechnungszeilen[0].LieferantName);
        Assert.IsTrue(snapshot.Quellen.All(quelle => quelle.Gewaehlt));

        var quelle = jahr.Quellen[0];
        Assert.AreEqual(EigenverbrauchViolation.Uebernommen, Assert.ThrowsExactly<EigenverbrauchException>(() => jahr.ChangeQuelle(quelle.Id, quelle.ToData() with { Kwh = 1m })).Violation);
        Assert.ThrowsExactly<EigenverbrauchException>(() => jahr.AddQuelle(Guid.CreateVersion7(), Quelle(EigenverbrauchMenge.Zukauf, 1m)));
        Assert.ThrowsExactly<EigenverbrauchException>(() => jahr.WaehleQuelle(quelle.Id));
        Assert.ThrowsExactly<EigenverbrauchException>(() => jahr.RemoveRechnungszeile(jahr.Rechnungszeilen[0].Id));
        Assert.ThrowsExactly<EigenverbrauchException>(() => jahr.Change(EigenverbrauchJahrData.Standard with { Note = "später" }));
        Assert.ThrowsExactly<EigenverbrauchException>(() => jahr.Uebernehmen(Ergebnis, buchungId, ByAnna, null, _ => null));
        Assert.ThrowsExactly<EigenverbrauchException>(jahr.EnsureDeletable);
    }

    [TestMethod]
    public void Transfer_NeedsEveryQuantityChosen_AndAResultThatFitsThem()
    {
        var ohneVerkauf = Neu();
        ohneVerkauf.AddQuelle(Guid.CreateVersion7(), Quelle(EigenverbrauchMenge.Zukauf, 3_200m));
        ohneVerkauf.AddQuelle(Guid.CreateVersion7(), Quelle(EigenverbrauchMenge.Erzeugung, 6_100m));
        var jahr = MitMengen();

        Assert.AreEqual(EigenverbrauchViolation.QuelleFehlt, Assert.ThrowsExactly<EigenverbrauchException>(() => ohneVerkauf.Uebernehmen(Ergebnis, Guid.CreateVersion7(), ByAnna, null, _ => null)).Violation);
        Assert.ThrowsExactly<ArgumentException>(() => jahr.Uebernehmen(Ergebnis with { Kwh = 2_300m, BetragNetto = 345.00m, BetragBrutto = 345.00m }, Guid.CreateVersion7(), ByAnna, null, _ => null), "Not Erzeugung − Verkauf.");
        Assert.ThrowsExactly<ArgumentException>(() => jahr.Uebernehmen(Ergebnis with { BetragNetto = 331.00m, BetragBrutto = 331.00m }, Guid.CreateVersion7(), ByAnna, null, _ => null), "Not kWh × price.");
        Assert.ThrowsExactly<ArgumentException>(() => jahr.Uebernehmen(Ergebnis with { Umsatzsteuer = 66.00m, BetragBrutto = 396.00m }, Guid.CreateVersion7(), ByAnna, null, _ => null), "No Umsatzsteuer was chosen.");
        Assert.IsFalse(jahr.IsUebernommen);
    }

    [TestMethod]
    public void UndoingTheTransfer_OpensTheYearAgain_AndTheAnnexComesOnceAfterTheTransfer()
    {
        var jahr = MitMengen();
        Assert.AreEqual(EigenverbrauchViolation.NichtUebernommen, Assert.ThrowsExactly<EigenverbrauchException>(() => jahr.AnhangAblegen("eigenverbrauch-2026.pdf")).Violation);
        jahr.Uebernehmen(Ergebnis, Guid.CreateVersion7(), ByAnna, "Wohnhaus", _ => null);

        jahr.AnhangAblegen("eigenverbrauch-2026.pdf");

        Assert.AreEqual("eigenverbrauch-2026.pdf", jahr.AnhangDocumentId);
        Assert.AreEqual(EigenverbrauchViolation.AnhangVorhanden, Assert.ThrowsExactly<EigenverbrauchException>(() => jahr.AnhangAblegen("andere.pdf")).Violation);

        jahr.UebernahmeZuruecknehmen();

        Assert.IsFalse(jahr.IsUebernommen);
        Assert.IsNull(jahr.Snapshot);
        Assert.IsNull(jahr.BuchungId);
        Assert.IsNull(jahr.AnhangDocumentId);
        jahr.AddQuelle(Guid.CreateVersion7(), Quelle(EigenverbrauchMenge.Zukauf, 3_180m));
        Assert.ThrowsExactly<EigenverbrauchException>(jahr.UebernahmeZuruecknehmen);
    }
}
