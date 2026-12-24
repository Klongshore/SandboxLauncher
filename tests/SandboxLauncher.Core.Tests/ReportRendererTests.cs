using System.Globalization;
using SandboxLauncher.Core.Agent;
using SandboxLauncher.Core.Reports;
using SandboxLauncher.Core.Sandbox;
using SandboxLauncher.Core.Tracking;
using static SandboxLauncher.Core.Tests.Build;

namespace SandboxLauncher.Core.Tests;

[TestClass]
public sealed class ReportRendererTests
{
    private const string Hostile = "<script>alert(1)</script>";
    private static readonly TimeZoneInfo Eastern = TimeZoneInfo.CreateCustomTimeZone("Test-05", TimeSpan.FromHours(-5), "Test -05:00", "Test -05:00");

    private static RunRecord Run(string fileName = "setup.exe") => new()
    {
        RunId = "20261214-090000-abcde",
        FilePath = @"C:\Downloads\" + fileName,
        FileName = fileName,
        FileSize = 2048,
        Sha256 = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
        StartedAt = Morning,
    };

    private static SandboxReport HostileReport() => new()
    {
        StartedAt = Morning,
        FinishedAt = Morning.AddMinutes(1),
        Processes = [new ProcessRecord { Pid = 1, ParentPid = 0, Name = Hostile, CommandLine = Hostile, ParentName = Hostile, FirstSeen = Morning }],
        Network = [new NetworkRecord { Kind = NetworkKind.NameLookup, Target = Hostile, ProcessName = Hostile, FirstSeen = Morning }],
        Changes = [new ReportChange { Category = ItemCategory.Service, Kind = ChangeKind.Added, Name = Hostile, Details = [new ReportDetail(Hostile, Hostile)] }],
        Files = [new FileRecord { Path = @"C:\" + Hostile, Outcome = FileOutcome.Created, FirstSeen = Morning, RenamedFrom = Hostile }],
        Warnings = [Hostile],
        NetworkNotes = [Hostile],
        Problems = [Hostile],
    };

    [TestMethod]
    public void HostileTextEverywhere_RenderedAsHtml_NeverAppearsRaw()
    {
        var html = ReportRenderer.ToHtml(Run(), HostileReport(), Eastern);

        Assert.DoesNotContain("<script>", html);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", html);
    }

    [TestMethod]
    public void HostileFileName_RenderedAsHtml_TitleEncoded()
    {
        var html = ReportRenderer.ToHtml(Run(Hostile + ".exe"), null, Eastern);

        Assert.DoesNotContain("<script>", html);
    }

    [TestMethod]
    public void Run_RenderedAsHtml_IncludesHashFileNameAndSize()
    {
        var html = ReportRenderer.ToHtml(Run(), new SandboxReport(), Eastern);

        Assert.Contains(Run().Sha256, html);
        Assert.Contains("What &quot;setup.exe&quot; did in Windows Sandbox", html);
        Assert.Contains("2 KB", html);
    }

    [TestMethod]
    public void NoReport_RenderedAsHtml_SaysNoReportAndGivesOutcome()
    {
        var run = Run();
        run.Outcome = "The sandbox was closed early.";

        var html = ReportRenderer.ToHtml(run, null, Eastern);

        Assert.Contains("No report came back from the sandbox. The sandbox was closed early.", html);
        Assert.DoesNotContain("Worth knowing first", html);
    }

    [TestMethod]
    public void NoReport_RenderedAsMarkdown_SaysNoReport()
    {
        var md = ReportRenderer.ToMarkdown(Run(), null, Eastern);

        Assert.Contains("No report came back from the sandbox.", md);
    }

    [TestMethod]
    public void MoreFilesThanShown_RenderedAsHtml_CappedWithMoreLine()
    {
        var report = new SandboxReport
        {
            Files = Enumerable.Range(0, ReportRenderer.MaxFileRows + 3)
                .Select(i => new FileRecord { Path = $@"C:\f{i}.txt", Outcome = FileOutcome.Created, FirstSeen = Morning }).ToList(),
        };

        var html = ReportRenderer.ToHtml(Run(), report, Eastern);

        Assert.AreEqual(ReportRenderer.MaxFileRows, html.Split(".txt</td>").Length - 1);
        Assert.Contains("3 more files aren't shown here", html);
    }

    [TestMethod]
    public void MoreFilesThanShown_RenderedAsMarkdown_AllListed()
    {
        var report = new SandboxReport
        {
            Files = Enumerable.Range(0, ReportRenderer.MaxFileRows + 3)
                .Select(i => new FileRecord { Path = $@"C:\f{i}.txt", Outcome = FileOutcome.Created, FirstSeen = Morning }).ToList(),
        };

        var md = ReportRenderer.ToMarkdown(Run(), report, Eastern);

        Assert.AreEqual(ReportRenderer.MaxFileRows + 3, md.Split(".txt |").Length - 1);
    }

    [TestMethod]
    public void HostileText_RenderedAsMarkdown_NoRawHtmlOrLinks()
    {
        var report = HostileReport();
        report.Problems.Add("[click](http://evil.example) ![img](x)");

        var md = ReportRenderer.ToMarkdown(Run(), report, Eastern);

        Assert.DoesNotContain("<script>", md);
        Assert.Contains(@"\[click\](http://evil.example) \!\[img\](x)", md);
    }

    [TestMethod]
    public void SpecialCharacters_EscapedForMarkdown_EachEscaped()
    {
        Assert.AreEqual(@"a\|b\[c\]\`d\!e&lt;f&gt; g\*h\_i\\j", ReportRenderer.M("a|b[c]`d!e<f>\r\ng*h_i\\j"));
    }

    [TestMethod]
    public void UtcTime_Formatted_ConvertedToZoneIn24Hours()
    {
        var at = new DateTimeOffset(2026, 12, 14, 19, 5, 9, TimeSpan.Zero);

        Assert.AreEqual("2026-12-14 14:05:09", ReportRenderer.Time(at, Eastern));
    }

    [TestMethod]
    public void TimeJustAfterMidnightUtc_Formatted_PreviousDayInZone()
    {
        var at = new DateTimeOffset(2026, 12, 15, 2, 0, 0, TimeSpan.Zero);

        Assert.AreEqual("2026-12-14 21:00:00", ReportRenderer.Time(at, Eastern));
    }

    [TestMethod]
    [DataRow(0L, "0 bytes")]
    [DataRow(1023L, "1023 bytes")]
    [DataRow(1024L, "1 KB")]
    [DataRow(1536L, "1.5 KB")]
    [DataRow(1048576L, "1 MB")]
    [DataRow(5L * 1024 * 1024 * 1024, "5 GB")]
    [DataRow(1288490189L, "1.2 GB")]
    public void ByteCount_Formatted_ReadableSize(long bytes, string expected)
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            Assert.AreEqual(expected, ReportRenderer.Size(bytes));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [TestMethod]
    public void CautiousOptions_Described_ProtectedModeOnRestOff()
    {
        Assert.AreEqual(
            "Networking off, graphics card off, clipboard off, microphone off, camera off, printers off, protected mode on",
            ReportRenderer.OptionsLine(WsbOptions.Cautious));
    }

    [TestMethod]
    public void Report_RenderedAsHtml_TimesShownInZone()
    {
        var report = new SandboxReport { StartedAt = Morning, FinishedAt = Morning.AddMinutes(1) };

        var html = ReportRenderer.ToHtml(Run(), report, TimeZoneInfo.Utc);

        Assert.Contains("2026-12-14 14:00:00 to 2026-12-14 14:01:00", html);
    }
}
