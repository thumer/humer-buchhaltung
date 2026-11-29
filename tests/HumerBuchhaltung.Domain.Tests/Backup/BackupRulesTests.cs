using HumerBuchhaltung.Domain.Backup;

namespace HumerBuchhaltung.Domain.Tests.Backup;

[TestClass]
public sealed class BackupRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 29, 8, 0, 0, TimeSpan.Zero);

    [TestMethod]
    public void StateOf_WithoutKeyOrActiveToken_IsNotSetUp()
    {
        Assert.AreEqual(BackupState.NotSetUp, BackupRules.StateOf(hasKey: false, hasActiveToken: true, Now.AddHours(-1), Now));
        Assert.AreEqual(BackupState.NotSetUp, BackupRules.StateOf(hasKey: true, hasActiveToken: false, Now.AddHours(-1), Now));
        Assert.AreEqual(BackupState.NotSetUp, BackupRules.StateOf(hasKey: false, hasActiveToken: false, null, Now));
    }

    [TestMethod]
    public void StateOf_SetUpWithoutAnyReport_IsWaiting()
    {
        Assert.AreEqual(BackupState.Waiting, BackupRules.StateOf(hasKey: true, hasActiveToken: true, null, Now));
    }

    [TestMethod]
    public void StateOf_LastReportLastNight_IsCurrent()
    {
        var lastNight = new DateTimeOffset(2026, 11, 29, 2, 30, 0, TimeSpan.Zero);

        Assert.AreEqual(BackupState.Current, BackupRules.StateOf(hasKey: true, hasActiveToken: true, lastNight, Now));
    }

    [TestMethod]
    public void StateOf_IsOverdue_OnlyAfterMoreThanTheLimit()
    {
        var atLimit = Now.AddHours(-BackupRules.OverdueAfterHours);

        Assert.AreEqual(BackupState.Current, BackupRules.StateOf(hasKey: true, hasActiveToken: true, atLimit, Now));
        Assert.AreEqual(BackupState.Overdue, BackupRules.StateOf(hasKey: true, hasActiveToken: true, atLimit.AddSeconds(-1), Now));
    }
}
