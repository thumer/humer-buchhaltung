using HumerBuchhaltung.Domain.Buchhaltung;
using HumerBuchhaltung.Domain.Fahrten;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Tests.Fahrten;

[TestClass]
public sealed class FahrtTests
{
    private static readonly Guid MandantId = Guid.CreateVersion7();
    private static readonly Guid Anna = Guid.CreateVersion7();

    private static Strecke Wiese() => Strecke.Create(Guid.CreateVersion7(), MandantId, new StreckeData("Wohnhaus – Musterwiese", "Musterweg 1", "Feldweg", 8.4m, true, null));

    private static FahrtData Frei(decimal? km = 6.3m) =>
        new(new DateOnly(2026, 11, 6), null, "Musterweg 1", "Gewerbepark 7", km, true, "Schrauben gekauft", Anna, 0, null, null);

    private static IEnumerable<(string Field, FieldErrorCode Code)> Errors(FahrtData data) => Fahrt.Validate(data).Select(error => (error.Field, error.Code));

    [TestMethod]
    public void Trip_WithARoute_TakesFromToAndKilometresFromIt_UnlessGiven()
    {
        var strecke = Wiese();
        var ohne = new FahrtData(new DateOnly(2026, 3, 6), null, null, null, null, false, "Trackersteuerung neu gestartet", Anna, 0, null, null);

        var vonDerStrecke = Fahrt.MitStrecke(ohne, strecke, hinUndZurueckGiven: false);
        var nurHin = Fahrt.MitStrecke(ohne with { KmEinfach = 9.1m }, strecke, hinUndZurueckGiven: true);

        Assert.AreEqual((strecke.Id, "Musterweg 1", "Feldweg", 8.4m, true), (vonDerStrecke.StreckeId!.Value, vonDerStrecke.Von, vonDerStrecke.Nach, vonDerStrecke.KmEinfach!.Value, vonDerStrecke.HinUndZurueck));
        Assert.AreEqual((9.1m, false), (nurHin.KmEinfach!.Value, nurHin.HinUndZurueck), "What the input says wins over the route.");
        Assert.IsEmpty(Fahrt.Validate(vonDerStrecke));
    }

    [TestMethod]
    public void KmGefahren_IsTwiceTheWayThereAndBack()
    {
        var hin = Fahrt.Create(Guid.CreateVersion7(), MandantId, Frei() with { HinUndZurueck = false }, DateTimeOffset.UnixEpoch);
        var hinUndZurueck = Fahrt.Create(Guid.CreateVersion7(), MandantId, Frei(), DateTimeOffset.UnixEpoch);

        Assert.AreEqual(6.3m, hin.KmGefahren);
        Assert.AreEqual(12.6m, hinUndZurueck.KmGefahren);
        Assert.AreEqual(2026, hin.Jahr);
        Assert.AreEqual("Fahrt am 06.11.2026, Schrauben gekauft", hin.DisplayLabel);
    }

    [TestMethod]
    public void Trip_WithoutARoute_SaysWhereItWent_AndWhyAndWhoDrove()
    {
        var empty = new FahrtData(null, null, " ", null, null, false, null, null, 0, null, null);

        CollectionAssert.AreEquivalent(
            new[] { ("datum", FieldErrorCode.Required), ("von", FieldErrorCode.Required), ("nach", FieldErrorCode.Required), ("kmEinfach", FieldErrorCode.Required), ("zweck", FieldErrorCode.Required), ("fahrerId", FieldErrorCode.Required) },
            Errors(empty).ToArray());
    }

    [TestMethod]
    [DataRow("0", FieldErrorCode.OutOfRange)]
    [DataRow("-3", FieldErrorCode.OutOfRange)]
    [DataRow("5000.1", FieldErrorCode.OutOfRange)]
    [DataRow("8.45", FieldErrorCode.InvalidValue)]
    public void Kilometres_ArePositive_WithAtMostOneDecimal(string km, FieldErrorCode expected)
    {
        var errors = Errors(Frei(decimal.Parse(km, System.Globalization.CultureInfo.InvariantCulture))).ToList();

        CollectionAssert.AreEqual(new[] { ("kmEinfach", expected) }, errors);
    }

    [TestMethod]
    public void Passengers_AreZeroToEight_AndNamedOnlyWhenThereAreSome()
    {
        CollectionAssert.AreEqual(new[] { ("mitfahrer", FieldErrorCode.OutOfRange) }, Errors(Frei() with { Mitfahrer = 9 }).ToArray());
        CollectionAssert.AreEqual(new[] { ("mitfahrer", FieldErrorCode.OutOfRange) }, Errors(Frei() with { Mitfahrer = -1 }).ToArray());
        CollectionAssert.AreEqual(new[] { ("mitfahrerNamen", FieldErrorCode.Inconsistent) }, Errors(Frei() with { MitfahrerNamen = "Bernd" }).ToArray());
        Assert.IsEmpty(Errors(Frei() with { Mitfahrer = 2, MitfahrerNamen = "Bernd und der Elektriker" }));
    }

    [TestMethod]
    public void References_AreTheRouteAndTheDriver()
    {
        var strecke = Wiese();

        var references = Fahrt.References(Frei() with { StreckeId = strecke.Id });

        CollectionAssert.AreEquivalent(
            new[] { new Reference("streckeId", typeof(Strecke), strecke.Id), new Reference("fahrerId", typeof(Person), Anna) },
            references.ToArray());
    }

    [TestMethod]
    public void Change_RaisesTheVersion_AndAnInvalidInputIsRefused()
    {
        var fahrt = Fahrt.Create(Guid.CreateVersion7(), MandantId, Frei(), DateTimeOffset.UnixEpoch);

        fahrt.Change(Frei() with { Zweck = "Kabelbinder gekauft", Mitfahrer = 1 });

        Assert.AreEqual(1, fahrt.Version);
        Assert.AreEqual(("Kabelbinder gekauft", 1), (fahrt.Zweck, fahrt.Mitfahrer));
        Assert.ThrowsExactly<ArgumentException>(() => fahrt.Change(Frei() with { Zweck = null }));
        Assert.ThrowsExactly<ArgumentException>(() => Fahrt.Create(Guid.Empty, MandantId, Frei(), DateTimeOffset.UnixEpoch));
    }

    [TestMethod]
    public void Route_IsMasterData_WithAUniqueName()
    {
        var invalid = Strecke.Validate(new StreckeData(null, null, null, 0.05m, false, null)).Select(error => (error.Field, error.Code)).ToArray();

        CollectionAssert.AreEquivalent(new[] { ("name", FieldErrorCode.Required), ("kmEinfach", FieldErrorCode.InvalidValue) }, invalid);
        Assert.AreEqual("name", GetUniqueField<Strecke, StreckeData>());
        Assert.AreEqual(new StreckeData("Wohnhaus – Musterwiese", "Musterweg 1", "Feldweg", 8.4m, true, null), Wiese().ToData());
    }

    [TestMethod]
    public void Transfer_KeepsTheFiguresAndRatesOfTheYear()
    {
        var auswertung = Fahrtenliste.Auswerten(2026, Regelwerke.ForJahr(2026).Kilometergeld, [new FahrtPosten(Guid.CreateVersion7(), new DateOnly(2026, 6, 12), 16.8m, 1)]);
        var confirmation = new Confirmation(Guid.CreateVersion7(), DateTimeOffset.UnixEpoch);

        var uebernahme = FahrtenJahresuebernahme.Create(Guid.CreateVersion7(), MandantId, auswertung, Guid.CreateVersion7(), confirmation);

        Assert.AreEqual(auswertung.Summe, uebernahme.Summe);
        Assert.AreEqual((0.50m, 0.15m, 30_000), (uebernahme.RatePerKm, uebernahme.MitfahrerSurchargePerKm, uebernahme.MaxKmPerJahr));
        Assert.AreEqual("Fahrtenliste 2026", uebernahme.DisplayLabel);
        Assert.AreEqual(confirmation.UserId, uebernahme.UebernommenVon);
        Assert.ThrowsExactly<ArgumentException>(() => FahrtenJahresuebernahme.Create(
            Guid.CreateVersion7(), MandantId, Fahrtenliste.Auswerten(2026, Regelwerke.ForJahr(2026).Kilometergeld, []), Guid.CreateVersion7(), confirmation));
    }

    [TestMethod]
    public void TravelKategorie_IsAnAusgabeInUse_FeedingReiseUndFahrtspesenInThatYear()
    {
        static Kategorie Neu(bool aktiv, int jahr, string zeile) =>
            Kategorie.Create(Guid.CreateVersion7(), MandantId, new KategorieData("Fahrtkosten", KategorieKind.Ausgabe, aktiv, 1, [], null, Auswertungszeilen: [new(jahr, zeile)]));

        Assert.IsTrue(Fahrtenliste.IstReisekategorie(Neu(true, 2026, "ReiseUndFahrtspesen"), 2026));
        Assert.IsFalse(Fahrtenliste.IstReisekategorie(Neu(true, 2026, "ReiseUndFahrtspesen"), 2025), "Assigned for 2026 only.");
        Assert.IsFalse(Fahrtenliste.IstReisekategorie(Neu(false, 2026, "ReiseUndFahrtspesen"), 2026), "Not in use.");
        Assert.IsFalse(Fahrtenliste.IstReisekategorie(Neu(true, 2026, "UebrigeAufwendungen"), 2026));
    }

    private static string? GetUniqueField<TEntity, TData>()
        where TEntity : class, IStammdaten<TEntity, TData> => TEntity.UniqueField;
}
