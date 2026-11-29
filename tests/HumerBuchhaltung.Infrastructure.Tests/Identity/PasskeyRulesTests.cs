using HumerBuchhaltung.Application.Identity;

namespace HumerBuchhaltung.Infrastructure.Tests.Identity;

[TestClass]
public sealed class PasskeyRulesTests
{
    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("   ")]
    public void NormalizeName_WithoutName_IsTheDefaultName(string? name)
    {
        Assert.AreEqual(PasskeyRules.DefaultName, PasskeyRules.NormalizeName(name));
    }

    [TestMethod]
    public void NormalizeName_IsTrimmed()
    {
        Assert.AreEqual("Handy", PasskeyRules.NormalizeName("  Handy "));
    }

    [TestMethod]
    public void NormalizeName_IsCutToTheMaximumLength()
    {
        var name = new string('x', PasskeyRules.NameMaxLength + 5);

        Assert.AreEqual(new string('x', PasskeyRules.NameMaxLength), PasskeyRules.NormalizeName(name));
    }
}
