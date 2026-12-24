using SandboxLauncher.Core.Agent;
using static SandboxLauncher.Core.Tests.Build;

namespace SandboxLauncher.Core.Tests;

[TestClass]
public sealed class NetworkLogTests
{
    [TestMethod]
    public void SameLookupTwiceInDifferentCase_Added_OneRecordCountedTwice()
    {
        var log = new NetworkLog();

        log.Add(NetworkKind.NameLookup, "Example.com", 0, 100, "setup.exe", Morning);
        log.Add(NetworkKind.NameLookup, "example.COM.", 0, 101, "SETUP.EXE", Morning.AddSeconds(1));

        var record = log.Records().Single();
        Assert.AreEqual(("Example.com", 2, 100), (record.Target, record.Count, record.Pid));
    }

    [TestMethod]
    public void SameTargetOnTwoPorts_Added_TwoRecords()
    {
        var log = new NetworkLog();

        log.Add(NetworkKind.Connection, "93.184.216.34", 80, 100, "setup.exe", Morning);
        log.Add(NetworkKind.Connection, "93.184.216.34", 443, 100, "setup.exe", Morning.AddSeconds(1));

        CollectionAssert.AreEqual(new[] { 80, 443 }, log.Records().Select(r => r.Port).ToArray());
    }

    [TestMethod]
    [DataRow("127.0.0.1")]
    [DataRow("::1")]
    [DataRow("localhost")]
    [DataRow("LOCALHOST")]
    [DataRow("169.254.10.20")]
    [DataRow("224.0.0.251")]
    [DataRow("255.255.255.255")]
    [DataRow("0.0.0.0")]
    [DataRow("::")]
    [DataRow("fe80::1")]
    [DataRow("ff02::1")]
    [DataRow("::ffff:127.0.0.1")]
    [DataRow("wpad")]
    [DataRow("printer.local")]
    [DataRow("  ")]
    public void LocalOrEmptyTarget_Added_Dropped(string target)
    {
        var log = new NetworkLog();

        log.Add(NetworkKind.Connection, target, 80, 100, "setup.exe", Morning);

        Assert.IsEmpty(log.Records());
    }

    [TestMethod]
    [DataRow("8.8.8.8")]
    [DataRow("2606:4700::1111")]
    [DataRow("example.com")]
    [DataRow("10.0.0.5")]
    public void InternetOrPrivateTarget_CheckedForLocal_IsNotLocal(string target)
    {
        Assert.IsFalse(NetworkLog.IsLocal(target));
    }

    [TestMethod]
    public void ListeningWithoutTarget_Added_Kept()
    {
        var log = new NetworkLog();

        log.Add(NetworkKind.Listening, "", 4444, 100, "backdoor.exe", Morning);

        var record = log.Records().Single();
        Assert.AreEqual(("", 4444), (record.Target, record.Port));
    }

    [TestMethod]
    public void FailedThenSucceeded_Added_Succeeded()
    {
        var log = new NetworkLog();

        log.Add(NetworkKind.Connection, "example.com", 443, 100, "a.exe", Morning, succeeded: false);
        log.Add(NetworkKind.Connection, "example.com", 443, 100, "a.exe", Morning, succeeded: true);
        log.Add(NetworkKind.Connection, "example.com", 443, 100, "a.exe", Morning, succeeded: false);

        Assert.IsTrue(log.Records().Single().Succeeded);
    }

    [TestMethod]
    public void UnknownThenFailed_Added_Failed()
    {
        var log = new NetworkLog();

        log.Add(NetworkKind.Connection, "example.com", 443, 100, "a.exe", Morning);
        log.Add(NetworkKind.Connection, "example.com", 443, 100, "a.exe", Morning, succeeded: false);
        log.Add(NetworkKind.Connection, "example.com", 443, 100, "a.exe", Morning);

        Assert.IsFalse(log.Records().Single().Succeeded);
    }

    [TestMethod]
    public void MoreRecordsThanLimit_Added_ExtraDroppedAndFlagged()
    {
        var log = new NetworkLog(maxRecords: 1);

        log.Add(NetworkKind.NameLookup, "a.com", 0, 1, "a.exe", Morning);
        log.Add(NetworkKind.NameLookup, "b.com", 0, 1, "a.exe", Morning);
        log.Add(NetworkKind.NameLookup, "a.com", 0, 1, "a.exe", Morning);

        var record = log.Records().Single();
        Assert.AreEqual(("a.com", 2), (record.Target, record.Count));
        Assert.IsTrue(log.Truncated);
    }

    [TestMethod]
    public void RecordsAddedOutOfOrder_Listed_ByFirstSeen()
    {
        var log = new NetworkLog();

        log.Add(NetworkKind.NameLookup, "late.com", 0, 1, "a.exe", Morning.AddSeconds(5));
        log.Add(NetworkKind.NameLookup, "early.com", 0, 1, "a.exe", Morning);

        CollectionAssert.AreEqual(new[] { "early.com", "late.com" }, log.Records().Select(r => r.Target).ToArray());
    }
}
