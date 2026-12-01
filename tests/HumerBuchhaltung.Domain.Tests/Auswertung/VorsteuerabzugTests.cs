using HumerBuchhaltung.Domain.Auswertung;
using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Tests.Auswertung;

/// <summary>How the Einnahmen-Ausgaben-Rechnung of a year says its Ausgaben count: by the Steuerprofile in force in the year.</summary>
[TestClass]
public sealed class VorsteuerabzugTests
{
    private static readonly Guid Mandant = Guid.Parse("00000000-0000-7000-8000-0000000000a7");

    private static Steuerprofil Profil(int jahr, int monat, UmsatzsteuerStatus status) =>
        Steuerprofil.Create(
            Guid.NewGuid(),
            Mandant,
            new SteuerprofilData(
                new DateOnly(jahr, monat, 1),
                Gewinnermittlung.EinnahmenAusgabenRechnung,
                status,
                status == UmsatzsteuerStatus.Regelbesteuerung,
                status == UmsatzsteuerStatus.Regelbesteuerung ? UvaZeitraum.Quartal : UvaZeitraum.Keiner,
                null));

    [TestMethod]
    public void ImJahr_AKleinunternehmerStartingInSeptember_CountsGross_TheYearsBefore_AsBefore()
    {
        IReadOnlyList<Steuerprofil> profile = [Profil(2026, 9, UmsatzsteuerStatus.Kleinunternehmer)];

        Assert.AreEqual(Vorsteuerabzug.Nein, VorsteuerabzugRegel.ImJahr(profile, 2026), "Before September there was no business yet.");
        Assert.AreEqual(Vorsteuerabzug.Nein, VorsteuerabzugRegel.ImJahr(profile, 2027));
        Assert.AreEqual(Vorsteuerabzug.Ja, VorsteuerabzugRegel.ImJahr(profile, 2025), "Without a profile the Vorsteuer counts as deductible, as for each Position.");
    }

    [TestMethod]
    public void ImJahr_ChangingToRegelbesteuerung_IsPartly_AndAfterwardsNet()
    {
        IReadOnlyList<Steuerprofil> profile = [Profil(2025, 1, UmsatzsteuerStatus.Kleinunternehmer), Profil(2026, 7, UmsatzsteuerStatus.Regelbesteuerung)];

        Assert.AreEqual(Vorsteuerabzug.Nein, VorsteuerabzugRegel.ImJahr(profile, 2025));
        Assert.AreEqual(Vorsteuerabzug.Teilweise, VorsteuerabzugRegel.ImJahr(profile, 2026));
        Assert.AreEqual(Vorsteuerabzug.Ja, VorsteuerabzugRegel.ImJahr(profile, 2027));
    }

    [TestMethod]
    public void ImJahr_NoUnternehmer_CountsGross_LikeAKleinunternehmer()
    {
        Assert.AreEqual(Vorsteuerabzug.Nein, VorsteuerabzugRegel.ImJahr([Profil(2026, 1, UmsatzsteuerStatus.KeinUnternehmer)], 2026));
        Assert.AreEqual(Vorsteuerabzug.Ja, VorsteuerabzugRegel.ImJahr([Profil(2026, 1, UmsatzsteuerStatus.Regelbesteuerung)], 2026));
    }
}
