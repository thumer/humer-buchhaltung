using HumerBuchhaltung.Domain.Stammdaten;

namespace HumerBuchhaltung.Domain.Tests.Stammdaten;

[TestClass]
public sealed class StammdatenValidationTests
{
    private static readonly Guid FirstPerson = Guid.NewGuid();
    private static readonly Guid SecondPerson = Guid.NewGuid();
    private static readonly Guid ThirdPerson = Guid.NewGuid();
    private static readonly DateOnly Start = new(2026, 1, 1);

    private static BankkontoData Account(string? iban) => new("Hausbank", iban, null, null, null, true, null);

    private static FieldErrorCode[] Codes(IReadOnlyList<FieldError> errors, string field) =>
        [.. errors.Where(error => error.Field == field).Select(error => error.Code)];

    [TestMethod]
    // Example IBANs from the published documentation of the standard, not real accounts.
    [DataRow("AT61 1904 3002 3457 3201")]
    [DataRow("at611904300234573201")]
    [DataRow("DE89 3704 0044 0532 0130 00")]
    public void Iban_WithCorrectCheckDigits_IsAccepted(string iban)
    {
        var errors = Bankkonto.Validate(Account(iban));

        Assert.IsEmpty(errors);
    }

    [TestMethod]
    [DataRow("AT61 1904 3002 3457 3202", DisplayName = "one digit changed")]
    [DataRow("AT61 1904 3002 3457 32", DisplayName = "too short for Austria")]
    [DataRow("1904 3002 3457 3201", DisplayName = "country missing")]
    [DataRow("AT61 1904 3002 3457 320!", DisplayName = "invalid character")]
    public void Iban_WithAMistake_IsRejected(string iban)
    {
        var errors = Bankkonto.Validate(Account(iban));

        CollectionAssert.AreEqual(new[] { FieldErrorCode.InvalidIban }, Codes(errors, "iban"));
    }

    [TestMethod]
    public void Iban_IsStoredWithoutBlanks_InCapitals()
    {
        var account = Bankkonto.Create(Guid.NewGuid(), Guid.NewGuid(), Account(" at61 1904 3002 3457 3201 "));

        Assert.AreEqual("AT611904300234573201", account.Iban);
    }

    [TestMethod]
    [DataRow("ATU12345678", true)]
    [DataRow("atu 12345678", true)]
    [DataRow("DE123456789", true)]
    [DataRow("ATU1234567", false)]
    [DataRow("AT12345678", false)]
    [DataRow("12345678", false)]
    [DataRow("falsch", false)]
    public void Uid_IsCheckedByItsShape(string uid, bool valid)
    {
        var errors = MandantStammdaten.Validate(MandantStammdaten.Empty with { Uid = uid });

        Assert.AreEqual(valid, errors.Count == 0);
    }

    [TestMethod]
    public void Verteilung_OfHalfAndHalf_IsComplete()
    {
        var errors = Beteiligung.Validate(new VerteilungData(Start, [new Anteil(FirstPerson, 50m), new Anteil(SecondPerson, 50m)]));

        Assert.IsEmpty(errors);
    }

    [TestMethod]
    public void Verteilung_InThirds_MustStillAddUpToExactlyOneHundred()
    {
        var rounded = new VerteilungData(Start, [new Anteil(FirstPerson, 33.3333m), new Anteil(SecondPerson, 33.3333m), new Anteil(ThirdPerson, 33.3333m)]);
        var complete = rounded with { Anteile = [new Anteil(FirstPerson, 33.3334m), new Anteil(SecondPerson, 33.3333m), new Anteil(ThirdPerson, 33.3333m)] };

        CollectionAssert.AreEqual(new[] { FieldErrorCode.SharesNotComplete }, Codes(Beteiligung.Validate(rounded), "anteile"));
        Assert.IsEmpty(Beteiligung.Validate(complete));
    }

    [TestMethod]
    public void Verteilung_RejectsMissingSharesTheSamePersonTwiceAndImpossibleValues()
    {
        var empty = Beteiligung.Validate(new VerteilungData(Start, []));
        var twice = Beteiligung.Validate(new VerteilungData(Start, [new Anteil(FirstPerson, 50m), new Anteil(FirstPerson, 50m)]));
        var negative = Beteiligung.Validate(new VerteilungData(Start, [new Anteil(FirstPerson, 120m), new Anteil(SecondPerson, -20m)]));
        var noDate = Beteiligung.Validate(new VerteilungData(null, [new Anteil(FirstPerson, 100m)]));

        CollectionAssert.Contains(Codes(empty, "anteile"), FieldErrorCode.Required);
        CollectionAssert.Contains(Codes(twice, "anteile"), FieldErrorCode.Duplicate);
        CollectionAssert.Contains(Codes(negative, "anteile"), FieldErrorCode.OutOfRange);
        CollectionAssert.Contains(Codes(noDate, "validFrom"), FieldErrorCode.Required);
    }

    [TestMethod]
    public void Steuerprofil_WithWaivedKleinunternehmerbefreiung_MeansRegelbesteuerung()
    {
        var waived = new SteuerprofilData(Start, Gewinnermittlung.EinnahmenAusgabenRechnung, UmsatzsteuerStatus.Regelbesteuerung, true, UvaZeitraum.Quartal, null);
        var contradiction = waived with { Umsatzsteuer = UmsatzsteuerStatus.Kleinunternehmer, UvaZeitraum = UvaZeitraum.Keiner };

        Assert.IsEmpty(Steuerprofil.Validate(waived));
        CollectionAssert.Contains(Codes(Steuerprofil.Validate(contradiction), "verzichtAufKleinunternehmerbefreiung"), FieldErrorCode.Inconsistent);
    }

    [TestMethod]
    public void Steuerprofil_OfAKleinunternehmer_HasNoUva()
    {
        var profile = new SteuerprofilData(Start, Gewinnermittlung.EinnahmenAusgabenRechnung, UmsatzsteuerStatus.Kleinunternehmer, false, UvaZeitraum.Quartal, null);

        CollectionAssert.Contains(Codes(Steuerprofil.Validate(profile), "uvaZeitraum"), FieldErrorCode.Inconsistent);
        Assert.IsEmpty(Steuerprofil.Validate(profile with { UvaZeitraum = UvaZeitraum.Keiner }));
    }

    [TestMethod]
    public void Steuerprofil_NeedsItsStartDateAndEveryChoice()
    {
        var errors = Steuerprofil.Validate(new SteuerprofilData(null, null, null, false, null, null));

        CollectionAssert.AreEquivalent(
            new[] { "validFrom", "gewinnermittlung", "umsatzsteuer", "uvaZeitraum" },
            errors.Select(error => error.Field).ToArray());
    }

    [TestMethod]
    public void Kategorie_GoesIntoOneKennzahlPerFormAndYear()
    {
        var category = new KategorieData("Einspeisung", KategorieKind.Einnahme, true, 10, [new KennzahlZuordnung(2026, "E 6a", "9040")], null);
        var twice = category with { Kennzahlen = [new KennzahlZuordnung(2026, "E 6a", "9040"), new KennzahlZuordnung(2026, "E 6a", "9050")] };
        var otherYear = category with { Kennzahlen = [new KennzahlZuordnung(2026, "E 6a", "9040"), new KennzahlZuordnung(2027, "E 6a", "9040")] };

        Assert.IsEmpty(Kategorie.Validate(category));
        CollectionAssert.Contains(Codes(Kategorie.Validate(twice), "kennzahlen"), FieldErrorCode.Duplicate);
        Assert.IsEmpty(Kategorie.Validate(otherYear));
    }

    [TestMethod]
    public void Geschaeftspartner_ChecksEveryRecognitionEntry_AndStoresThemNormalized()
    {
        var data = new GeschaeftspartnerData(
            " Abnehmer Muster ", "atu 12345678", null, null, null, "de", true, false, null,
            ["AT61 1904 3002 3457 3201", "at611904300234573201"], [" Rechnung@Example.Invalid "], null, null);

        var partner = Geschaeftspartner.Create(Guid.NewGuid(), Guid.NewGuid(), data);
        var wrongIban = Geschaeftspartner.Validate(data with { Ibans = ["AT00 falsch"] });
        var wrongSender = Geschaeftspartner.Validate(data with { SenderAddresses = ["keine adresse"] });

        Assert.IsEmpty(Geschaeftspartner.Validate(data));
        Assert.AreEqual("Abnehmer Muster", partner.Name);
        Assert.AreEqual("ATU12345678", partner.Uid);
        Assert.AreEqual("DE", partner.Country);
        CollectionAssert.AreEqual(new[] { "AT611904300234573201" }, partner.Ibans.ToArray(), "The same IBAN written twice is one IBAN.");
        CollectionAssert.AreEqual(new[] { "rechnung@example.invalid" }, partner.SenderAddresses.ToArray());
        CollectionAssert.Contains(Codes(wrongIban, "ibans"), FieldErrorCode.InvalidIban);
        CollectionAssert.Contains(Codes(wrongSender, "senderAddresses"), FieldErrorCode.InvalidEmail);
    }

    [TestMethod]
    public void Person_NeedsALastName_AndKeepsTheSozialversicherungsnummerAsDigits()
    {
        var data = new PersonData("Anna", "Muster", new DateOnly(1980, 1, 2), "1234 020180", null, null, null, null, null, null);

        var person = Person.Create(Guid.NewGuid(), Guid.NewGuid(), data);
        var noName = Person.Validate(data with { LastName = "  " });
        var wrongNumber = Person.Validate(data with { Sozialversicherungsnummer = "1234" });

        Assert.IsEmpty(Person.Validate(data));
        Assert.AreEqual("1234020180", person.Sozialversicherungsnummer);
        Assert.AreEqual("Anna Muster", person.DisplayLabel);
        CollectionAssert.Contains(Codes(noName, "lastName"), FieldErrorCode.Required);
        CollectionAssert.Contains(Codes(wrongNumber, "sozialversicherungsnummer"), FieldErrorCode.InvalidSozialversicherungsnummer);
    }

    [TestMethod]
    public void Zaehlpunkt_NumberMayBeMissing_ButNotMalformed()
    {
        var data = new ZaehlpunktData(Guid.NewGuid(), "Garage", null, ZaehlpunktDirection.Einspeisung, null, null, null);

        Assert.IsEmpty(Zaehlpunkt.Validate(data));
        Assert.IsEmpty(Zaehlpunkt.Validate(data with { Number = "AT 003000 00000 00000000000 1234567 89" }));
        CollectionAssert.Contains(Codes(Zaehlpunkt.Validate(data with { Number = "AT123" }), "number"), FieldErrorCode.InvalidZaehlpunkt);
    }

    [TestMethod]
    public void Kategorie_ThatIsNotEntered_KeepsItsNote()
    {
        var data = new KategorieData("Eigene Arbeitszeit", KategorieKind.Ausgabe, true, 90, [], null, NichtAnsetzbar: true, Hinweis: " Wird nicht angesetzt. ");

        var category = Kategorie.Create(Guid.NewGuid(), Guid.NewGuid(), data);

        Assert.IsTrue(category.NichtAnsetzbar);
        Assert.AreEqual("Wird nicht angesetzt.", category.Hinweis);
        Assert.AreEqual(data with { Hinweis = "Wird nicht angesetzt." }, category.ToData() with { Kennzahlen = data.Kennzahlen });
    }

    [TestMethod]
    public void Geschaeftspartner_DefaultSteuerschluessel_IsACodeOrNothing()
    {
        var data = new GeschaeftspartnerData("Abnehmer Muster", null, null, null, null, "AT", true, false, null, [], [], null, null, "RC");

        Assert.IsEmpty(Geschaeftspartner.Validate(data));
        Assert.IsEmpty(Geschaeftspartner.Validate(data with { DefaultSteuerschluessel = null }));
        Assert.AreEqual("RC", Geschaeftspartner.Create(Guid.NewGuid(), Guid.NewGuid(), data).DefaultSteuerschluessel);
        CollectionAssert.AreEqual(new[] { FieldErrorCode.InvalidValue }, Codes(Geschaeftspartner.Validate(data with { DefaultSteuerschluessel = "20 %" }), "defaultSteuerschluessel"));
    }
}
