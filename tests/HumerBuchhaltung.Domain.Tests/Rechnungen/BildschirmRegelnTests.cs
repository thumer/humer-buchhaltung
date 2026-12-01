using HumerBuchhaltung.Domain.Auswertung;
using HumerBuchhaltung.Domain.Regelwerk;
using HumerBuchhaltung.Domain.Stammdaten;
using HumerBuchhaltung.Domain.Vermittlung;

namespace HumerBuchhaltung.Domain.Tests.Rechnungen;

/// <summary>Rules the screens asked the Fachkern to decide once: the commission equation, the Vorsteuer, settling a case. Fictitious values.</summary>
[TestClass]
public sealed class BildschirmRegelnTests
{
    private static readonly Guid Mandant = Guid.Parse("00000000-0000-7000-8000-0000000000a7");

    [TestMethod]
    public void Provision_VonHand_WhenTheAmountIsNotOrderSumTimesRate()
    {
        Assert.IsFalse(Provision.VonHand(20_000m, 3m, 600m), "20.000 × 3 % = 600: the equation is true.");
        Assert.IsFalse(Provision.VonHand(20_000m, 3m, -600m), "A Stornorechnung's line compared by its value.");
        Assert.IsTrue(Provision.VonHand(20_000m, 3m, 550m), "An amount agreed apart from the rate.");
        Assert.IsTrue(Provision.VonHand(null, 3m, 600m), "Without the order sum there is no equation.");
        Assert.IsTrue(Provision.VonHand(20_000m, null, 600m));
    }

    [TestMethod]
    public void Vorsteuer_TheDayOfPaymentDecides_ThenTheService_ThenTheBeleg()
    {
        List<Steuerprofil> profile =
        [
            Profil(new DateOnly(2026, 1, 1), UmsatzsteuerStatus.Kleinunternehmer),
            Profil(new DateOnly(2026, 12, 1), UmsatzsteuerStatus.Regelbesteuerung),
        ];
        var november = new DateOnly(2026, 11, 20);
        var dezember = new DateOnly(2026, 12, 3);

        Assert.IsTrue(VorsteuerabzugRegel.OhneAbzug(profile, november, null, null), "Unpaid, without Leistungsdatum: the Belegdatum.");
        Assert.IsFalse(VorsteuerabzugRegel.OhneAbzug(profile, november, null, dezember), "Paid as a regular taxpayer.");
        Assert.IsFalse(VorsteuerabzugRegel.OhneAbzug(profile, november, dezember, null), "Unpaid: the Leistungsdatum before the Belegdatum.");
        Assert.IsTrue(VorsteuerabzugRegel.OhneAbzug(profile, dezember, dezember, november), "Paid in advance as a Kleinunternehmer.");
        Assert.IsFalse(VorsteuerabzugRegel.OhneAbzug([], november, null, null), "Without a Steuerprofil the Vorsteuer counts as deductible.");
        Assert.AreEqual(dezember, VorsteuerabzugRegel.Tag(november, dezember, null));
    }

    [TestMethod]
    public void Fall_IsAbrechenbar_WithOrderCommissionAndAuftraggeber_AndAfterACancelledCreditNote()
    {
        var auftraggeber = Guid.CreateVersion7();
        var fall = Vermittlungsfall.Create(Guid.CreateVersion7(), Mandant, Daten(auftraggeber, VermittlungsfallStand.AuftragErteilt), DateTimeOffset.UnixEpoch);
        var beraten = Vermittlungsfall.Create(Guid.CreateVersion7(), Mandant, Daten(auftraggeber, VermittlungsfallStand.Beraten), DateTimeOffset.UnixEpoch);

        Assert.IsTrue(fall.IstAbrechenbar());
        Assert.IsFalse(beraten.IstAbrechenbar());
        fall.GutschriftZuordnen(Guid.CreateVersion7());
        Assert.IsFalse(fall.IstAbrechenbar(), "A credit note settles it.");
        Assert.IsTrue(fall.IstAbrechenbar(gutschriftStorniert: true), "A cancelled one settles nothing.");
    }

    private static VermittlungsfallData Daten(Guid auftraggeber, VermittlungsfallStand stand) =>
        new("PV-Dach Probe", "Erika Muster", "Musterhof", auftraggeber, stand == VermittlungsfallStand.AuftragErteilt ? "AB-7" : null, null, stand == VermittlungsfallStand.AuftragErteilt ? 10_000m : null, stand == VermittlungsfallStand.AuftragErteilt ? 2m : null, null, stand, null);

    private static Steuerprofil Profil(DateOnly ab, UmsatzsteuerStatus status) =>
        Steuerprofil.Create(Guid.CreateVersion7(), Mandant, new SteuerprofilData(ab, Gewinnermittlung.EinnahmenAusgabenRechnung, status, status == UmsatzsteuerStatus.Regelbesteuerung, status == UmsatzsteuerStatus.Regelbesteuerung ? UvaZeitraum.Monat : UvaZeitraum.Keiner, null));
}
