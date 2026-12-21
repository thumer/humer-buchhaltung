using HumerBuchhaltung.Domain.Buchhaltung;

namespace HumerBuchhaltung.Domain.Tests.Buchhaltung;

[TestClass]
public sealed class BelegnummernTests
{
    [TestMethod]
    [DataRow("0000482915", "482915")]
    [DataRow("RE-2026/0042", "RE202642")]
    [DataRow(" re 2026 0042 ", "RE202642")]
    [DataRow("000", "0")]
    [DataRow("A-100", "A100")]
    [DataRow(null, "")]
    [DataRow("   ", "")]
    public void Vergleichsform_DropsSeparatorsCaseAndLeadingZeros(string? belegnummer, string expected)
    {
        Assert.AreEqual(expected, Belegnummern.Vergleichsform(belegnummer));
    }

    [TestMethod]
    [DataRow("0000482915", "482915", true)]
    [DataRow("RE-2026/0042", "re 2026-42", true)]
    [DataRow("482915", "482916", false)]
    [DataRow("4829150", "482915", false)]
    [DataRow(null, null, false)]
    [DataRow("", "", false)]
    public void Gleich_ComparesAsAPersonReads(string? eine, string? andere, bool expected)
    {
        Assert.AreEqual(expected, Belegnummern.Gleich(eine, andere));
    }

    [TestMethod]
    public void ImText_NumberWithLeadingZerosOnTheDocument_IsFoundWithoutThemInTheBankText()
    {
        Assert.IsTrue(Belegnummern.ImText("0000482915", "GUTSCHRIFT VT-77: 482915 30.10.2026/ MUSTER ENERGIE"));
    }

    [TestMethod]
    public void ImText_SeveralNumbersInOneLine_FindsEach()
    {
        const string text = "VT-77: 482915 30.10.2026/ VT-77: 482916 30.10.2026/";

        Assert.IsTrue(Belegnummern.ImText("0000482915", text));
        Assert.IsTrue(Belegnummern.ImText("0000482916", text));
        Assert.IsFalse(Belegnummern.ImText("0000482917", text));
    }

    [TestMethod]
    public void ImText_LeadingZerosInTheText_AreIgnoredToo()
    {
        Assert.IsTrue(Belegnummern.ImText("482915", "Rechnung 000482915"));
    }

    [TestMethod]
    public void ImText_BlankInsideTheNumber_IsFound()
    {
        Assert.IsTrue(Belegnummern.ImText("0000482915", "VT-77: 482 915 30.10.2026/"));
    }

    [TestMethod]
    public void ImText_NumberFollowedByADateWithoutBlank_IsFoundAtTheStartOfTheDigits()
    {
        Assert.IsTrue(Belegnummern.ImText("0000482915", "VT-77:48291530.10.2026"));
    }

    [TestMethod]
    public void ImText_PartOfALongerNumber_IsNotFound()
    {
        Assert.IsFalse(Belegnummern.ImText("82915", "Rechnung 482915"));
        Assert.IsFalse(Belegnummern.ImText("4829", "Rechnung 482915"));
        Assert.IsFalse(Belegnummern.ImText("482915", "Rechnung 1482915"));
    }

    [TestMethod]
    public void ImText_ShortNumberAtTheStartOfLongerDigits_IsNotFound()
    {
        // Five digits could be the start of anything; only a whole group of digits counts for them.
        Assert.IsFalse(Belegnummern.ImText("48291", "VT-77:4829130.10.2026"));
        Assert.IsTrue(Belegnummern.ImText("48291", "VT-77: 48291 vom 30.10.2026"));
    }

    [TestMethod]
    public void ImText_NumberWithLetters_IsFoundWithoutSeparators()
    {
        Assert.IsTrue(Belegnummern.ImText("RE-2026/0042", "Zahlung re 2026 42 danke"));
        Assert.IsFalse(Belegnummern.ImText("RE-2026/0042", "Zahlung RE 2026 43"));
    }

    [TestMethod]
    [DataRow("1")]
    [DataRow("123")]
    [DataRow("Juni")]
    [DataRow("")]
    [DataRow(null)]
    public void ImText_TooShortOrWithoutDigit_NeverMatches(string? belegnummer)
    {
        Assert.IsFalse(Belegnummern.Suchbar(belegnummer));
        Assert.IsFalse(Belegnummern.ImText(belegnummer, "Juni 1 123 Rechnung"));
    }

    [TestMethod]
    public void ImText_EmptyText_NeverMatches()
    {
        Assert.IsFalse(Belegnummern.ImText("482915", null));
        Assert.IsFalse(Belegnummern.ImText("482915", "  "));
    }

    [TestMethod]
    public void BankPlaceholder_SaysThereIsNoNumber_AndIsNeverComparedOrLookedFor()
    {
        var ohne = Belegnummern.BankPlaceholder(new DateOnly(2026, 10, 1));

        Assert.AreEqual("Bank 01.10.2026", ohne);
        Assert.IsTrue(Belegnummern.IsBankPlaceholder(ohne));
        Assert.IsFalse(Belegnummern.Gleich(ohne, ohne), "Two Buchungen without a number are not one document.");
        Assert.IsFalse(Belegnummern.Suchbar(ohne));
        Assert.IsFalse(Belegnummern.ImText(ohne, "Auftraggeber: Beispielbank 01.10.2026"));
    }

    [TestMethod]
    [DataRow("Bank 2026")]
    [DataRow("Bankomat 01.10.2026")]
    [DataRow("RE-2026-0042")]
    [DataRow(null)]
    public void IsBankPlaceholder_AnythingElse_IsANumber(string? belegnummer) => Assert.IsFalse(Belegnummern.IsBankPlaceholder(belegnummer));
}
