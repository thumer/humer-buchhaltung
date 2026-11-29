using HumerBuchhaltung.Application.Identity;

namespace HumerBuchhaltung.Infrastructure.Tests.Identity;

[TestClass]
public sealed class UserRulesTests
{
    private const string Account = "person@example.org";
    private const string Second = "privat@example.net";

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("   ")]
    public void PasswordLinkRecipient_WithNothingTyped_IsTheAccountAddress(string? sendTo)
    {
        Assert.AreEqual(Account, UserRules.PasswordLinkRecipient(sendTo, Account, Second));
    }

    [TestMethod]
    public void PasswordLinkRecipient_ChoosesTheStoredAddress_IgnoringCaseAndBlanks()
    {
        Assert.AreEqual(Account, UserRules.PasswordLinkRecipient(" Person@Example.org ", Account, Second));
        Assert.AreEqual(Second, UserRules.PasswordLinkRecipient("PRIVAT@example.net", Account, Second));
    }

    [TestMethod]
    public void PasswordLinkRecipient_ForAnyOtherAddress_IsNobody()
    {
        Assert.IsNull(UserRules.PasswordLinkRecipient("fremd@example.org", Account, Second));
        Assert.IsNull(UserRules.PasswordLinkRecipient("p*****@example.net", Account, Second), "A shortened address is not typed out in full.");
    }

    [TestMethod]
    public void PasswordLinkRecipient_WithoutSecondAddress_OnlyAcceptsTheAccountAddress()
    {
        Assert.AreEqual(Account, UserRules.PasswordLinkRecipient(Account, Account, null));
        Assert.IsNull(UserRules.PasswordLinkRecipient(Second, Account, null));
    }
}
