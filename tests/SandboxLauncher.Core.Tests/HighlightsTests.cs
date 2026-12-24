using SandboxLauncher.Core.Agent;
using SandboxLauncher.Core.Reports;
using SandboxLauncher.Core.Tracking;
using static SandboxLauncher.Core.Tests.Build;

namespace SandboxLauncher.Core.Tests;

[TestClass]
public sealed class HighlightsTests
{
    private static ReportChange Change(ItemCategory category, ChangeKind kind = ChangeKind.Added, params ReportDetail[] details) =>
        new() { Category = category, Kind = kind, Name = "x", Details = [.. details] };

    private static FileRecord FileAt(string path, FileOutcome outcome = FileOutcome.Created) =>
        new() { Path = path, Outcome = outcome, FirstSeen = Morning };

    private static NetworkRecord Net(NetworkKind kind, string target, int port = 0) =>
        new() { Kind = kind, Target = target, Port = port, ProcessName = "setup.exe", FirstSeen = Morning };

    private static ProcessRecord Process(string name) => new() { Pid = 1, ParentPid = 0, Name = name, FirstSeen = Morning };

    private static string Texts(IEnumerable<Highlight> highlights) => string.Join("\n", highlights.Select(h => h.Text));

    [TestMethod]
    public void EmptyReport_Highlighted_OneGoodLine()
    {
        var highlights = Highlights.For(new SandboxReport());

        Assert.AreEqual(HighlightLevel.Good, highlights.Single().Level);
    }

    [TestMethod]
    [DataRow(ItemCategory.StartupEntry, "1 startup entry")]
    [DataRow(ItemCategory.Service, "1 service")]
    [DataRow(ItemCategory.Driver, "1 driver")]
    [DataRow(ItemCategory.ScheduledTask, "1 scheduled task")]
    [DataRow(ItemCategory.BrowserExtension, "1 browser extension")]
    public void AddedAutoStartItem_Highlighted_WarningAndNoGoodLine(ItemCategory category, string expected)
    {
        var highlights = Highlights.For(new SandboxReport { Changes = [Change(category)] });

        var warning = highlights.Single();
        Assert.AreEqual(HighlightLevel.Warning, warning.Level);
        Assert.Contains("Added " + expected + ",", warning.Text);
    }

    [TestMethod]
    public void TwoServicesAdded_Highlighted_PluralWording()
    {
        var highlights = Highlights.For(new SandboxReport { Changes = [Change(ItemCategory.Service), Change(ItemCategory.Service)] });

        Assert.Contains("Added 2 services", highlights.Single().Text);
    }

    [TestMethod]
    public void StartupEntryRemovedOrModified_Highlighted_NoWarning()
    {
        var report = new SandboxReport { Changes = [Change(ItemCategory.StartupEntry, ChangeKind.Removed), Change(ItemCategory.StartupEntry, ChangeKind.Modified)] };

        Assert.AreEqual(HighlightLevel.Good, Highlights.For(report).Single().Level);
    }

    [TestMethod]
    public void InstalledProgramAdded_Highlighted_NotableAndStillGood()
    {
        var highlights = Highlights.For(new SandboxReport { Changes = [Change(ItemCategory.InstalledProgram)] });

        CollectionAssert.AreEqual(new[] { HighlightLevel.Good, HighlightLevel.Notable }, highlights.Select(h => h.Level).ToArray());
    }

    [TestMethod]
    public void SensitiveRegistryAreaChanged_Highlighted_WarningNamesArea()
    {
        var area = RegistryAreas.All.First(a => a.Sensitive).Name;
        var report = new SandboxReport
        {
            Changes = [Change(ItemCategory.RegistryArea, ChangeKind.Modified, new ReportDetail(RegistryAreas.AreaProperty, area))],
        };

        var warning = Highlights.For(report).Single();

        Assert.AreEqual(HighlightLevel.Warning, warning.Level);
        Assert.Contains(area, warning.Text);
    }

    [TestMethod]
    public void NonSensitiveRegistryAreaChanged_Highlighted_NoRegistryWarning()
    {
        var area = RegistryAreas.All.First(a => !a.Sensitive).Name;
        var report = new SandboxReport
        {
            Changes = [Change(ItemCategory.RegistryArea, ChangeKind.Added, new ReportDetail(RegistryAreas.AreaProperty, area))],
        };

        Assert.AreEqual(HighlightLevel.Good, Highlights.For(report).Single().Level);
    }

    [TestMethod]
    public void HostsFileChanged_Highlighted_Warning()
    {
        var report = new SandboxReport { Files = [FileAt(@"C:\Windows\System32\drivers\etc\hosts", FileOutcome.Changed)] };

        var warning = Highlights.For(report).Single(h => h.Level == HighlightLevel.Warning);

        Assert.Contains("hosts file", warning.Text);
    }

    [TestMethod]
    public void HostsFileDeleted_Highlighted_NoWarning()
    {
        var report = new SandboxReport { Files = [FileAt(@"C:\Windows\System32\drivers\etc\hosts", FileOutcome.Deleted)] };

        Assert.AreEqual(HighlightLevel.Good, Highlights.For(report).Single().Level);
    }

    [TestMethod]
    public void RunnableFileWrittenToAppData_Highlighted_NotableWithFileName()
    {
        var report = new SandboxReport { Files = [FileAt(@"C:\Users\WDAGUtilityAccount\AppData\Roaming\Foo\update.exe")] };

        var notable = Highlights.For(report).Single(h => h.Level == HighlightLevel.Notable);

        Assert.Contains("1 program or script file", notable.Text);
        Assert.Contains("update.exe", notable.Text);
    }

    [TestMethod]
    [DataRow(@"C:\Users\WDAGUtilityAccount\AppData\Roaming\Foo\notes.txt", FileOutcome.Created)]
    [DataRow(@"C:\Users\WDAGUtilityAccount\AppData\Roaming\Foo\update.exe", FileOutcome.Deleted)]
    [DataRow(@"C:\Program Files\Foo\foo.exe", FileOutcome.Created)]
    public void FileNotWorthMentioning_Highlighted_NoNotableLine(string path, FileOutcome outcome)
    {
        var report = new SandboxReport { Files = [FileAt(path, outcome)] };

        Assert.AreEqual(HighlightLevel.Good, Highlights.For(report).Single().Level);
    }

    [TestMethod]
    public void ScriptToolsRan_Highlighted_ListedOnceInLowerCase()
    {
        var report = new SandboxReport { Processes = [Process("PowerShell.exe"), Process("powershell.exe"), Process("cmd.exe"), Process("notepad.exe")] };

        var notable = Highlights.For(report).Single(h => h.Level == HighlightLevel.Notable);

        Assert.Contains("cmd.exe, powershell.exe.", notable.Text);
        Assert.DoesNotContain("notepad", notable.Text);
    }

    [TestMethod]
    public void NetworkOnAndTargetsReached_Highlighted_SaysReachedOut()
    {
        var report = new SandboxReport { NetworkingEnabled = true, Network = [Net(NetworkKind.NameLookup, "example.com"), Net(NetworkKind.Connection, "EXAMPLE.com", 443)] };

        var notable = Highlights.For(report).Single(h => h.Level == HighlightLevel.Notable);

        Assert.AreEqual("Reached out to 1 place: example.com.", notable.Text);
    }

    [TestMethod]
    public void NetworkOffAndTargetsTried_Highlighted_SaysItCouldNot()
    {
        var report = new SandboxReport { Network = [Net(NetworkKind.UdpSend, "1.2.3.4", 53)] };

        var notable = Highlights.For(report).Single(h => h.Level == HighlightLevel.Notable);

        Assert.StartsWith("Tried to reach (networking was off, so it couldn't) 1 place", notable.Text);
    }

    [TestMethod]
    public void SevenTargets_Highlighted_FirstFiveAndCountOfRest()
    {
        var report = new SandboxReport { NetworkingEnabled = true, Network = Enumerable.Range(1, 7).Select(i => Net(NetworkKind.NameLookup, $"h{i}.com")).ToList() };

        var notable = Highlights.For(report).Single(h => h.Level == HighlightLevel.Notable);

        Assert.AreEqual("Reached out to 7 places: h1.com, h2.com, h3.com, h4.com, h5.com and 2 more.", notable.Text);
    }

    [TestMethod]
    public void ListeningPorts_Highlighted_SortedDistinctPorts()
    {
        var report = new SandboxReport { Network = [Net(NetworkKind.Listening, "", 8080), Net(NetworkKind.Listening, "", 80), Net(NetworkKind.Listening, "", 8080)] };

        var notable = Highlights.For(report).Single(h => h.Level == HighlightLevel.Notable);

        Assert.AreEqual("Opened 2 ports for incoming connections: 80, 8080.", notable.Text);
    }

    [TestMethod]
    public void DidNotStart_Highlighted_GivesErrorAndNoGoodLine()
    {
        var report = new SandboxReport { HowItFinished = FinishReason.DidNotStart, StartError = "Access is denied" };

        var highlights = Highlights.For(report);

        Assert.AreEqual("Windows couldn't open the file in the sandbox: Access is denied.", highlights.Single().Text);
        Assert.AreEqual(HighlightLevel.Notable, highlights.Single().Level);
    }

    [TestMethod]
    public void EnvironmentVariableChanged_Highlighted_Notable()
    {
        var report = new SandboxReport { Changes = [Change(ItemCategory.EnvironmentVariable, ChangeKind.Modified)] };

        Assert.Contains("Changed 1 environment variable or PATH entry.", Texts(Highlights.For(report)));
    }
}
