using SandboxLauncher.Core.Agent;
using static SandboxLauncher.Core.Tests.Build;

namespace SandboxLauncher.Core.Tests;

[TestClass]
public sealed class FileActivityLogTests
{
    private const string Downloads = @"C:\Users\WDAGUtilityAccount\Downloads\";

    private static DateTimeOffset At(int seconds) => Morning.AddSeconds(seconds);

    private static FileActivityLog Log(params (FileEventKind Kind, string Path)[] events)
    {
        var log = new FileActivityLog();
        var second = 0;
        foreach (var (kind, path) in events)
        {
            log.Add(kind, path, At(second++));
        }

        return log;
    }

    private static FileOutcome Outcome(FileActivityLog log) => log.Records().Single().Outcome;

    [TestMethod]
    [DataRow(@"C:\Windows\Prefetch\SETUP.EXE-1234.pf")]
    [DataRow(@"C:\SandboxLauncher\out\report.json")]
    [DataRow(@"c:\sandboxlauncher\out\status.txt")]
    [DataRow(@"C:\Users\WDAGUtilityAccount\AppData\Local\Temp\trace.ETL")]
    [DataRow(@"C:\Windows\System32\winevt\Logs\System.evtx")]
    public void WindowsBackgroundPath_Added_Dropped(string path)
    {
        var log = Log((FileEventKind.Created, path));

        Assert.IsEmpty(log.Records());
    }

    [TestMethod]
    public void ExtraIgnoredPrefix_Added_Dropped()
    {
        var log = new FileActivityLog([@"D:\Ignore\"]);

        log.Add(FileEventKind.Created, @"D:\Ignore\x.txt", At(0));

        Assert.IsEmpty(log.Records());
    }

    [TestMethod]
    public void CreatedThenChanged_Added_StaysCreated()
    {
        var log = Log((FileEventKind.Created, Downloads + "a.txt"), (FileEventKind.Changed, Downloads + "a.txt"));

        Assert.AreEqual(FileOutcome.Created, Outcome(log));
    }

    [TestMethod]
    public void CreatedThenDeleted_Added_CreatedThenDeleted()
    {
        var log = Log((FileEventKind.Created, Downloads + "a.tmp"), (FileEventKind.Deleted, Downloads + "a.tmp"));

        Assert.AreEqual(FileOutcome.CreatedThenDeleted, Outcome(log));
    }

    [TestMethod]
    public void CreatedDeletedThenCreatedAgain_Added_Created()
    {
        var log = Log((FileEventKind.Created, Downloads + "a.tmp"), (FileEventKind.Deleted, Downloads + "a.tmp"), (FileEventKind.Created, Downloads + "a.tmp"));

        Assert.AreEqual(FileOutcome.Created, Outcome(log));
    }

    [TestMethod]
    public void ChangedThenDeleted_Added_Deleted()
    {
        var log = Log((FileEventKind.Changed, @"C:\Users\Public\a.txt"), (FileEventKind.Deleted, @"C:\Users\Public\a.txt"));

        Assert.AreEqual(FileOutcome.Deleted, Outcome(log));
    }

    [TestMethod]
    public void DeletedThenCreated_Added_Changed()
    {
        var log = Log((FileEventKind.Deleted, @"C:\Windows\System32\drivers\etc\hosts"), (FileEventKind.Created, @"C:\Windows\System32\drivers\etc\hosts"));

        Assert.AreEqual(FileOutcome.Changed, Outcome(log));
    }

    [TestMethod]
    public void SamePathInDifferentCase_Added_OneRecordKeepingFirstTimes()
    {
        var log = Log((FileEventKind.Created, Downloads + "a.txt"), (FileEventKind.Changed, Downloads.ToUpperInvariant() + "A.TXT"));

        var record = log.Records().Single();
        Assert.AreEqual((At(0), At(1)), (record.FirstSeen, record.LastSeen));
    }

    [TestMethod]
    public void FileCreatedInRunThenRenamed_Added_CreatedAtNewPathWithRenamedFrom()
    {
        var log = new FileActivityLog();
        log.Add(FileEventKind.Created, Downloads + "a.tmp", At(0));

        log.Add(FileEventKind.Renamed, Downloads + "a.exe", At(1), Downloads + "a.tmp");

        var record = log.Records().Single();
        Assert.AreEqual((Downloads + "a.exe", FileOutcome.Created, Downloads + "a.tmp"), (record.Path, record.Outcome, record.RenamedFrom));
    }

    [TestMethod]
    public void FileCreatedInRunRenamedTwice_Added_RenamedFromKeepsOriginalPath()
    {
        var log = new FileActivityLog();
        log.Add(FileEventKind.Created, Downloads + "a.tmp", At(0));
        log.Add(FileEventKind.Renamed, Downloads + "b.tmp", At(1), Downloads + "a.tmp");

        log.Add(FileEventKind.Renamed, Downloads + "c.exe", At(2), Downloads + "b.tmp");

        var record = log.Records().Single();
        Assert.AreEqual((Downloads + "c.exe", Downloads + "a.tmp"), (record.Path, record.RenamedFrom));
    }

    [TestMethod]
    public void PreExistingFileRenamed_Added_OldDeletedAndNewCreated()
    {
        var log = new FileActivityLog();

        log.Add(FileEventKind.Renamed, @"C:\Users\Public\b.txt", At(0), @"C:\Users\Public\a.txt");

        var records = log.Records().Select(r => (r.Path, r.Outcome, r.RenamedFrom)).ToArray();
        CollectionAssert.AreEqual(
            new[] { (@"C:\Users\Public\a.txt", FileOutcome.Deleted, (string?)null), (@"C:\Users\Public\b.txt", FileOutcome.Created, @"C:\Users\Public\a.txt") },
            records);
    }

    [TestMethod]
    public void FileMovedOutOfNoiseFolder_Added_CreatedWithoutRenamedFrom()
    {
        var log = new FileActivityLog();

        log.Add(FileEventKind.Renamed, Downloads + "setup.exe", At(0), @"C:\SandboxLauncher\input\setup.exe");

        var record = log.Records().Single();
        Assert.AreEqual((FileOutcome.Created, (string?)null), (record.Outcome, record.RenamedFrom));
    }

    [TestMethod]
    public void MixedFiles_Listed_RunnableFirstThenByPath()
    {
        var log = Log(
            (FileEventKind.Created, @"C:\b.txt"),
            (FileEventKind.Created, @"C:\z.dll"),
            (FileEventKind.Created, @"C:\A.txt"),
            (FileEventKind.Created, @"C:\c.EXE"));

        CollectionAssert.AreEqual(new[] { @"C:\c.EXE", @"C:\z.dll", @"C:\A.txt", @"C:\b.txt" }, log.Records().Select(r => r.Path).ToArray());
    }

    [TestMethod]
    [DataRow(@"C:\x\a.exe", true)]
    [DataRow(@"C:\x\a.PS1", true)]
    [DataRow(@"C:\x\a.lnk", true)]
    [DataRow(@"C:\x\a.txt", false)]
    [DataRow(@"C:\x.dll\readme", false)]
    public void Path_CheckedForRunnable_FollowsExtension(string path, bool expected)
    {
        Assert.AreEqual(expected, FileActivityLog.IsRunnable(path));
    }

    [TestMethod]
    public void MorePathsThanLimit_Added_ExtraDroppedAndFlagged()
    {
        var log = new FileActivityLog(maxRecords: 2);

        log.Add(FileEventKind.Created, @"C:\a.txt", At(0));
        log.Add(FileEventKind.Created, @"C:\b.txt", At(1));
        log.Add(FileEventKind.Created, @"C:\c.txt", At(2));
        log.Add(FileEventKind.Changed, @"C:\a.txt", At(3));

        Assert.HasCount(2, log.Records());
        Assert.IsTrue(log.Truncated);
    }

    [TestMethod]
    public void WatcherOverflowedTwice_Counted_MissedBatchesIsTwo()
    {
        var log = new FileActivityLog();

        log.Overflowed();
        log.Overflowed();

        Assert.AreEqual(2, log.MissedBatches);
    }
}
