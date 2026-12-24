using SandboxLauncher.Core.Agent;
using static SandboxLauncher.Core.Tests.Build;

namespace SandboxLauncher.Core.Tests;

[TestClass]
public sealed class ProcessTrackerTests
{
    private const int Launcher = 50;
    private static readonly ProcessSample Explorer = new(10, 4, "explorer.exe", Morning.AddHours(-1));
    private static readonly ProcessSample LauncherProcess = new(Launcher, 10, "SandboxLauncher.exe", Morning.AddMinutes(-1));

    private static DateTimeOffset At(double seconds) => Morning.AddSeconds(seconds);

    private static ProcessSample P(int pid, int parent, string name, double createdAtSecond) => new(pid, parent, name, At(createdAtSecond));

    private static ProcessTracker Tracker(int maxRecords = 5000) => new([Explorer, LauncherProcess], Launcher, maxRecords);

    private static void Observe(ProcessTracker tracker, double atSecond, params ProcessSample[] newOnes) =>
        tracker.Observe([Explorer, LauncherProcess, .. newOnes], At(atSecond));

    private static ProcessRecord Record(ProcessTracker tracker, int pid) => tracker.Records.Single(r => r.Pid == pid);

    [TestMethod]
    public void OnlyBaselineRunning_Observed_NothingRecorded()
    {
        var tracker = Tracker();

        Observe(tracker, 1);

        Assert.IsEmpty(tracker.Records);
        Assert.IsFalse(tracker.AnyTreeProcessSeen);
    }

    [TestMethod]
    public void RootProcess_Observed_StartedByFile()
    {
        var tracker = Tracker();
        tracker.SetRoot(100);

        Observe(tracker, 2, P(100, 10, "setup.exe", 1));

        Assert.IsTrue(Record(tracker, 100).StartedByFile);
        Assert.AreEqual(100, tracker.RootPid);
    }

    [TestMethod]
    public void ChildOfRootInLaterSample_Observed_StartedByFile()
    {
        var tracker = Tracker();
        tracker.SetRoot(100);
        var root = P(100, 10, "setup.exe", 1);
        Observe(tracker, 2, root);

        Observe(tracker, 4, root, P(101, 100, "msiexec.exe", 3));

        Assert.IsTrue(Record(tracker, 101).StartedByFile);
    }

    [TestMethod]
    public void GrandchildOfRoot_Observed_StartedByFile()
    {
        var tracker = Tracker();
        tracker.SetRoot(100);
        var root = P(100, 10, "setup.exe", 1);
        var child = P(101, 100, "msiexec.exe", 3);
        Observe(tracker, 2, root);
        Observe(tracker, 4, root, child);

        Observe(tracker, 6, root, child, P(102, 101, "cmd.exe", 5));

        Assert.IsTrue(Record(tracker, 102).StartedByFile);
    }

    [TestMethod]
    public void RootAndChildAppearInSameSample_Observed_ChildStartedByFile()
    {
        var tracker = Tracker();
        tracker.SetRoot(100);

        Observe(tracker, 5, P(100, 10, "setup.exe", 1), P(101, 100, "msiexec.exe", 2));

        Assert.IsTrue(Record(tracker, 101).StartedByFile);
    }

    [TestMethod]
    public void ChildOfLauncher_Observed_StartedByFileWithoutRoot()
    {
        var tracker = Tracker();

        Observe(tracker, 2, P(200, Launcher, "notepad.exe", 1));

        Assert.IsTrue(Record(tracker, 200).StartedByFile);
        Assert.AreEqual("SandboxLauncher.exe", Record(tracker, 200).ParentName);
    }

    [TestMethod]
    public void LaunchersConsoleHost_Observed_Ignored()
    {
        var tracker = Tracker();

        Observe(tracker, 2, P(201, Launcher, "ConHost.exe", 1));

        Assert.IsEmpty(tracker.Records);
    }

    [TestMethod]
    public void LauncherNotInBaseline_Observed_NotRecorded()
    {
        var tracker = new ProcessTracker([Explorer], Launcher);

        tracker.Observe([Explorer, LauncherProcess], At(1));

        Assert.IsEmpty(tracker.Records);
    }

    [TestMethod]
    public void UnrelatedNewProcess_Observed_RecordedButNotFromFile()
    {
        var tracker = Tracker();
        tracker.SetRoot(100);

        Observe(tracker, 2, P(300, 4, "svchost.exe", 1));

        var record = Record(tracker, 300);
        Assert.IsFalse(record.StartedByFile);
        Assert.AreEqual(At(2), record.FirstSeen);
        Assert.IsFalse(tracker.AnyTreeProcessSeen);
    }

    [TestMethod]
    public void BaselinePidReusedByNewProcess_Observed_TreatedAsNew()
    {
        var tracker = Tracker();

        tracker.Observe([Explorer with { CreatedAt = At(1), Name = "evil.exe" }, LauncherProcess], At(2));

        Assert.AreEqual("evil.exe", Record(tracker, Explorer.Pid).Name);
    }

    [TestMethod]
    public void TrackedPidReusedLater_Observed_TwoRecordsFirstEnded()
    {
        var tracker = Tracker();
        Observe(tracker, 2, P(400, 4, "a.exe", 1));

        Observe(tracker, 6, P(400, 4, "b.exe", 5));

        var records = tracker.Records.Where(r => r.Pid == 400).ToList();
        Assert.AreEqual(("a.exe", (DateTimeOffset?)At(6)), (records[0].Name, records[0].Ended));
        Assert.AreEqual(("b.exe", (DateTimeOffset?)null), (records[1].Name, records[1].Ended));
    }

    [TestMethod]
    public void ChildOfEndedTreeProcessWhosePidWasReused_Observed_NotFromFile()
    {
        var tracker = Tracker();
        Observe(tracker, 2, P(200, Launcher, "notepad.exe", 1));
        Observe(tracker, 3);

        Observe(tracker, 11, P(200, 4, "other.exe", 9), P(500, 200, "child.exe", 10));

        Assert.IsFalse(Record(tracker, 500).StartedByFile);
        Assert.IsFalse(tracker.Records.Single(r => r.Name == "other.exe").StartedByFile);
    }

    [TestMethod]
    public void RootPidReusedAfterRootEnded_Observed_NewProcessNotFromFile()
    {
        var tracker = Tracker();
        tracker.SetRoot(100);
        Observe(tracker, 2, P(100, 10, "setup.exe", 1));
        Observe(tracker, 3);

        Observe(tracker, 11, P(100, 4, "other.exe", 9));

        Assert.IsFalse(tracker.Records.Single(r => r.Name == "other.exe").StartedByFile);
        Assert.IsFalse(tracker.TreeAlive);
    }

    [TestMethod]
    public void TreeProcessDisappears_Observed_EndedSetAndTreeNotAlive()
    {
        var tracker = Tracker();
        tracker.SetRoot(100);
        Observe(tracker, 2, P(100, 10, "setup.exe", 1));
        Assert.IsTrue(tracker.TreeAlive);

        Observe(tracker, 7);

        Assert.AreEqual(At(7), Record(tracker, 100).Ended);
        Assert.IsFalse(tracker.TreeAlive);
        Assert.IsTrue(tracker.AnyTreeProcessSeen);
        Assert.AreEqual(At(7), tracker.LastTreeActivity);
    }

    [TestMethod]
    public void OnlyUnrelatedProcesses_Observed_NoTreeActivity()
    {
        var tracker = Tracker();
        Observe(tracker, 2, P(300, 4, "svchost.exe", 1));

        Observe(tracker, 5);

        Assert.IsNull(tracker.LastTreeActivity);
    }

    [TestMethod]
    public void TreeProcessStillRunning_Observed_LastTreeActivityIsLatestSample()
    {
        var tracker = Tracker();
        tracker.SetRoot(100);
        var root = P(100, 10, "setup.exe", 1);
        Observe(tracker, 2, root);

        Observe(tracker, 9, root);

        Assert.AreEqual(At(9), tracker.LastTreeActivity);
    }

    [TestMethod]
    public void ParentIsBaselineProcess_Observed_ParentNameRecorded()
    {
        var tracker = Tracker();

        Observe(tracker, 2, P(300, Explorer.Pid, "notepad.exe", 1));

        Assert.AreEqual("explorer.exe", Record(tracker, 300).ParentName);
    }

    [TestMethod]
    public void ParentPidBelongsToYoungerProcess_Observed_NoParentName()
    {
        var tracker = Tracker();

        Observe(tracker, 6, P(600, 4, "young.exe", 5), P(601, 600, "old.exe", 1));

        Assert.IsNull(Record(tracker, 601).ParentName);
    }

    [TestMethod]
    public void PathKnownOnlyInLaterSample_Observed_Filled()
    {
        var tracker = Tracker();
        var first = P(300, 4, "a.exe", 1);
        Observe(tracker, 2, first);

        Observe(tracker, 3, first with { Path = @"C:\a.exe", CommandLine = "a.exe /x" });

        Assert.AreEqual((@"C:\a.exe", "a.exe /x"), (Record(tracker, 300).Path, Record(tracker, 300).CommandLine));
    }

    [TestMethod]
    public void MoreProcessesThanLimit_Observed_StopsRecordingAndFlagsTruncated()
    {
        var tracker = Tracker(maxRecords: 2);

        Observe(tracker, 5, P(1, 4, "a.exe", 1), P(2, 4, "b.exe", 2), P(3, 4, "c.exe", 3));

        CollectionAssert.AreEqual(new[] { "a.exe", "b.exe" }, tracker.Records.Select(r => r.Name).ToArray());
        Assert.IsTrue(tracker.Truncated);
    }
}

[TestClass]
public sealed class FinishPolicyTests
{
    private static readonly ProcessSample Root = new(100, 10, "setup.exe", Morning.AddSeconds(1));

    private static ProcessTracker TrackerWithRootEndedAt(double? endedAtSecond)
    {
        var tracker = new ProcessTracker([]);
        tracker.SetRoot(100);
        tracker.Observe([Root], Morning.AddSeconds(2));
        if (endedAtSecond is { } ended)
        {
            tracker.Observe([], Morning.AddSeconds(ended));
        }

        return tracker;
    }

    [TestMethod]
    public void NoTreeProcessYet_Asked_DoesNotFinish()
    {
        var tracker = new ProcessTracker([]);

        Assert.IsFalse(FinishPolicy.ShouldFinish(tracker, Morning.AddMinutes(5), 15));
        Assert.IsNull(FinishPolicy.SecondsLeft(tracker, Morning.AddMinutes(5), 15));
    }

    [TestMethod]
    public void TreeStillAlive_Asked_DoesNotFinish()
    {
        var tracker = TrackerWithRootEndedAt(null);

        Assert.IsFalse(FinishPolicy.ShouldFinish(tracker, Morning.AddMinutes(5), 15));
        Assert.IsNull(FinishPolicy.SecondsLeft(tracker, Morning.AddMinutes(5), 15));
    }

    [TestMethod]
    public void TreeEndedButNotQuietLongEnough_Asked_DoesNotFinishYet()
    {
        var tracker = TrackerWithRootEndedAt(5);

        Assert.IsFalse(FinishPolicy.ShouldFinish(tracker, Morning.AddSeconds(10), 15));
        Assert.AreEqual(10, FinishPolicy.SecondsLeft(tracker, Morning.AddSeconds(10), 15));
    }

    [TestMethod]
    public void TreeEndedAndQuietLongEnough_Asked_Finishes()
    {
        var tracker = TrackerWithRootEndedAt(5);

        Assert.IsTrue(FinishPolicy.ShouldFinish(tracker, Morning.AddSeconds(20), 15));
        Assert.AreEqual(0, FinishPolicy.SecondsLeft(tracker, Morning.AddSeconds(30), 15));
    }

    [TestMethod]
    public void PartSecondLeft_Asked_RoundsUp()
    {
        var tracker = TrackerWithRootEndedAt(5);

        Assert.AreEqual(15, FinishPolicy.SecondsLeft(tracker, Morning.AddSeconds(5.5), 15));
    }
}
