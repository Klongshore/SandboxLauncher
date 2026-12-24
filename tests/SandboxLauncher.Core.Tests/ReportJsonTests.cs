using SandboxLauncher.Core.Agent;
using SandboxLauncher.Core.Reports;
using SandboxLauncher.Core.Tracking;
using static SandboxLauncher.Core.Tests.Build;

namespace SandboxLauncher.Core.Tests;

[TestClass]
public sealed class ReportJsonTests
{
    internal static SandboxReport FullReport() => new()
    {
        RunId = "20261214-090000-abcde",
        FileName = "setup.exe",
        StartedAt = Morning,
        FinishedAt = Morning.AddMinutes(2),
        HowItFinished = FinishReason.EverythingClosed,
        HelperWasAdministrator = true,
        NetworkingEnabled = true,
        Changes =
        [
            new ReportChange
            {
                Category = ItemCategory.Service, Kind = ChangeKind.Added, Name = "FooUpdater", Key = "FooUpdater",
                Details = [new ReportDetail("Start type", "Automatic")],
            },
        ],
        NotCompared = [ItemCategory.BrowserExtension],
        Warnings = ["Some services couldn't be read."],
        Processes = [new ProcessRecord { Pid = 100, ParentPid = 50, Name = "setup.exe", FirstSeen = Morning, StartedByFile = true, ParentName = "SandboxLauncher.exe" }],
        Network = [new NetworkRecord { Kind = NetworkKind.Connection, Target = "example.com", Port = 443, ProcessName = "setup.exe", FirstSeen = Morning, Count = 3, Succeeded = false }],
        NetworkNotes = ["Watched with netstat."],
        Files = [new FileRecord { Path = @"C:\a.exe", Outcome = FileOutcome.Created, FirstSeen = Morning, LastSeen = Morning, RenamedFrom = @"C:\a.tmp" }],
        FileBatchesMissed = 1,
        Problems = ["Firewall rules: access denied"],
    };

    [TestMethod]
    public void FullReport_WrittenThenRead_RoundTrips()
    {
        var read = ReportJson.ReadUntrusted(ReportJson.Write(FullReport()));

        Assert.AreEqual(ReportJson.Write(FullReport()), ReportJson.Write(read));
    }

    [TestMethod]
    public void Report_Written_UsesEnumNames()
    {
        var json = ReportJson.Write(FullReport());

        Assert.Contains("\"EverythingClosed\"", json);
        Assert.Contains("\"Service\"", json);
    }

    [TestMethod]
    [DataRow("{ not json")]
    [DataRow("[]")]
    [DataRow("")]
    [DataRow("{\"Changes\":[{\"Category\":\"Bogus\",\"Kind\":\"Added\",\"Name\":\"x\"}]}")]
    [DataRow("{\"Processes\":[{\"Pid\":1}]}")]
    public void NotAReport_Read_InvalidDataException(string json)
    {
        Assert.ThrowsExactly<InvalidDataException>(() => ReportJson.ReadUntrusted(json));
    }

    [TestMethod]
    public void NullLiteral_Read_InvalidDataException()
    {
        Assert.ThrowsExactly<InvalidDataException>(() => ReportJson.ReadUntrusted("null"));
    }

    [TestMethod]
    public void NestedDeeperThanLimit_Read_InvalidDataException()
    {
        var json = "{\"SomethingNew\":" + new string('[', 40) + new string(']', 40) + "}";

        Assert.ThrowsExactly<InvalidDataException>(() => ReportJson.ReadUntrusted(json));
    }

    [TestMethod]
    public void EmptyObject_Read_EmptyReportWithEmptyLists()
    {
        var report = ReportJson.ReadUntrusted("{}");

        Assert.IsEmpty(report.Changes);
        Assert.IsEmpty(report.Files);
        Assert.AreEqual("", report.RunId);
    }

    [TestMethod]
    public void NullListsAndNullItems_Read_TreatedAsEmpty()
    {
        var report = ReportJson.ReadUntrusted("{\"Changes\":null,\"Files\":[null],\"Warnings\":[null,\"  \",\"real\"],\"Processes\":null}");

        Assert.IsEmpty(report.Changes);
        Assert.IsEmpty(report.Files);
        Assert.IsEmpty(report.Processes);
        CollectionAssert.AreEqual(new[] { "real" }, report.Warnings);
    }

    [TestMethod]
    public void UnknownNumericEnumValues_Read_Dropped()
    {
        const string json = """
            {
              "HowItFinished": 99,
              "NotCompared": [ 1, 77, 1 ],
              "Changes": [
                { "Category": 99, "Kind": "Added", "Name": "x" },
                { "Category": "Service", "Kind": 42, "Name": "y" },
                { "Category": "Service", "Kind": "Added", "Name": "z" }
              ],
              "Network": [ { "Kind": 9, "Target": "a", "ProcessName": "p", "FirstSeen": "2026-12-14T09:00:00-05:00" } ],
              "Files": [ { "Path": "C:\\a", "Outcome": 9, "FirstSeen": "2026-12-14T09:00:00-05:00" } ]
            }
            """;

        var report = ReportJson.ReadUntrusted(json);

        Assert.AreEqual(FinishReason.UserPressedDone, report.HowItFinished);
        CollectionAssert.AreEqual(new[] { ItemCategory.Service }, report.NotCompared);
        Assert.AreEqual("z", report.Changes.Single().Name);
        Assert.IsEmpty(report.Network);
        Assert.IsEmpty(report.Files);
    }

    [TestMethod]
    [DataRow(70000, 65535)]
    [DataRow(-5, 0)]
    [DataRow(443, 443)]
    public void PortOutOfRange_Sanitized_Clamped(int port, int expected)
    {
        var report = new SandboxReport { Network = [new NetworkRecord { Kind = NetworkKind.Connection, Target = "a", Port = port, ProcessName = "p", FirstSeen = Morning }] };

        Assert.AreEqual(expected, ReportJson.Sanitize(report).Network.Single().Port);
    }

    [TestMethod]
    public void CountAndMissedBatchesBelowZero_Sanitized_RaisedToMinimum()
    {
        var report = new SandboxReport
        {
            Network = [new NetworkRecord { Kind = NetworkKind.Connection, Target = "a", ProcessName = "p", FirstSeen = Morning, Count = -3 }],
            FileBatchesMissed = -7,
        };

        var clean = ReportJson.Sanitize(report);

        Assert.AreEqual((1, 0), (clean.Network.Single().Count, clean.FileBatchesMissed));
    }

    [TestMethod]
    public void TooManyNotes_Sanitized_CappedAtLimit()
    {
        var report = new SandboxReport { Warnings = Enumerable.Range(0, ReportJson.MaxNotes + 50).Select(i => $"w{i}").ToList() };

        Assert.HasCount(ReportJson.MaxNotes, ReportJson.Sanitize(report).Warnings);
    }

    [TestMethod]
    public void TooManyProcesses_Sanitized_CappedAndFlaggedTruncated()
    {
        var report = new SandboxReport
        {
            Processes = Enumerable.Range(0, ReportJson.MaxProcesses + 1)
                .Select(i => new ProcessRecord { Pid = i, ParentPid = 0, Name = "p.exe", FirstSeen = Morning }).ToList(),
        };

        var clean = ReportJson.Sanitize(report);

        Assert.HasCount(ReportJson.MaxProcesses, clean.Processes);
        Assert.IsTrue(clean.ProcessesTruncated);
    }

    [TestMethod]
    public void TooManyDetails_Sanitized_CappedAtLimit()
    {
        var report = new SandboxReport
        {
            Changes =
            [
                new ReportChange
                {
                    Category = ItemCategory.Service, Kind = ChangeKind.Added, Name = "x",
                    Details = Enumerable.Range(0, ReportJson.MaxDetails + 5).Select(i => new ReportDetail($"d{i}", "v")).ToList(),
                },
            ],
        };

        Assert.HasCount(ReportJson.MaxDetails, ReportJson.Sanitize(report).Changes.Single().Details);
    }

    [TestMethod]
    public void LongFileName_Sanitized_CutTo260WithEllipsis()
    {
        var clean = ReportJson.Sanitize(new SandboxReport { FileName = new string('a', 1000) });

        Assert.AreEqual(new string('a', 260) + "…", clean.FileName);
    }

    [TestMethod]
    public void HostileProcessText_Sanitized_ControlCharactersReplaced()
    {
        var report = new SandboxReport
        {
            Processes = [new ProcessRecord { Pid = 1, ParentPid = 0, Name = "evil\u202Etxt.exe", CommandLine = "a\u0007b", FirstSeen = Morning }],
        };

        var p = ReportJson.Sanitize(report).Processes.Single();

        Assert.AreEqual(("evil\uFFFDtxt.exe", "a\uFFFDb"), (p.Name, p.CommandLine));
    }

    [TestMethod]
    [DataRow("a\u0000b", "a\uFFFDb")]
    [DataRow("a\u001Bb", "a\uFFFDb")]
    [DataRow("a\u0085b", "a\uFFFDb")]
    [DataRow("photo\u202Egpj.exe", "photo\uFFFDgpj.exe")]
    [DataRow("a\u202Ab\u2066c\u2069d\u200Ee\u200Ff", "a\uFFFDb\uFFFDc\uFFFDd\uFFFDe\uFFFDf")]
    [DataRow("line1\r\nline2\tend", "line1  line2 end")]
    [DataRow("plain text", "plain text")]
    public void TextWithControlOrBidiCharacters_Cleaned_Replaced(string text, string expected)
    {
        Assert.AreEqual(expected, ReportJson.Text(text));
    }

    [TestMethod]
    public void NullText_Cleaned_Empty()
    {
        Assert.AreEqual("", ReportJson.Text(null));
    }

    [TestMethod]
    public void TextLongerThanMax_Cleaned_CutWithEllipsis()
    {
        Assert.AreEqual("abcde…", ReportJson.Text("abcdefghij", 5));
    }

    [TestMethod]
    public void TextExactlyMax_Cleaned_NotCut()
    {
        Assert.AreEqual("abcde", ReportJson.Text("abcde", 5));
    }
}
