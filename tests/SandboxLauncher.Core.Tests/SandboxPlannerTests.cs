using SandboxLauncher.Core.Sandbox;

namespace SandboxLauncher.Core.Tests;

[TestClass]
public sealed class SandboxPlannerTests
{
    private const string RunsRoot = @"C:\Users\me\AppData\Local\SandboxLauncher\runs";
    private const string RunId = "20261214-090000-abcde";
    private const string RunFolder = RunsRoot + @"\" + RunId;
    private static readonly AgentLocation Standalone = new(@"C:\Users\me\AppData\Local\SandboxLauncher\app", "SandboxLauncher.exe", null);
    private static readonly AgentLocation Small = Standalone with { DotnetRoot = @"C:\Program Files\dotnet" };

    private static LaunchRequest Request(string path = @"C:\Downloads\setup.exe") => new() { FilePath = path };

    private static SandboxPlan Plan(LaunchRequest request, AgentLocation? agent = null) =>
        SandboxPlanner.Plan(RunId, RunsRoot, request, agent ?? Standalone);

    [TestMethod]
    public void StandaloneAgent_Planned_MapsAgentJobInputAndOutOnlyOutWritable()
    {
        var plan = Plan(Request());

        CollectionAssert.AreEqual(
            new[]
            {
                new MappedFolder(Standalone.AgentFolder, SandboxPlanner.SandboxAgent, true),
                new MappedFolder(RunFolder + @"\job", SandboxPlanner.SandboxJobFolder, true),
                new MappedFolder(RunFolder + @"\input", SandboxPlanner.SandboxInput, true),
                new MappedFolder(RunFolder + @"\out", SandboxPlanner.SandboxOutput, false),
            },
            plan.Config.Folders.ToArray());
    }

    [TestMethod]
    public void AgentNeedsDotnet_Planned_DotnetFolderMappedReadOnly()
    {
        var plan = Plan(Request(), Small);

        Assert.AreEqual(new MappedFolder(@"C:\Program Files\dotnet", SandboxPlanner.SandboxDotnet, true), plan.Config.Folders[^1]);
        Assert.HasCount(5, plan.Config.Folders);
    }

    [TestMethod]
    public void NormalRequest_Planned_CopiesFileIntoInputUnderItsName()
    {
        var plan = Plan(Request());

        Assert.AreEqual((@"C:\Downloads\setup.exe", "setup.exe"), (plan.HostFileToCopy, plan.CopyAs));
        Assert.AreEqual(new RunFolders(RunFolder, RunFolder + @"\job", RunFolder + @"\input", RunFolder + @"\out"), plan.Folders);
    }

    [TestMethod]
    public void ShareWholeFolder_Planned_MapsFilesFolderAsInputAndCopiesNothing()
    {
        var plan = Plan(Request() with { ShareWholeFolder = true });

        var input = plan.Config.Folders.Single(f => f.SandboxFolder == SandboxPlanner.SandboxInput);
        Assert.AreEqual(new MappedFolder(@"C:\Downloads", SandboxPlanner.SandboxInput, true), input);
        Assert.IsNull(plan.CopyAs);
    }

    [TestMethod]
    public void FileInDriveRoot_PlannedWithWholeFolder_MapsDriveRoot()
    {
        var plan = Plan(Request(@"C:\setup.exe") with { ShareWholeFolder = true });

        Assert.AreEqual(@"C:\", plan.Config.Folders.Single(f => f.SandboxFolder == SandboxPlanner.SandboxInput).HostFolder);
    }

    [TestMethod]
    public void Request_Planned_JobFieldsFilledIn()
    {
        var request = Request() with
        {
            Options = new WsbOptions { Networking = true },
            CopyToDownloads = false,
            AutoFinish = false,
            Arguments = "  /S /D=C:\\x  ",
            QuietSecondsBeforeFinish = 30,
        };

        var job = Plan(request).Job;

        Assert.AreEqual(
            (RunId, "setup.exe", @"C:\SandboxLauncher\input\setup.exe", false, "/S /D=C:\\x", false, 30, @"C:\SandboxLauncher\out", true),
            (job.RunId, job.FileName, job.SandboxFilePath, job.CopyToDownloads, job.Arguments, job.AutoFinish, job.QuietSecondsBeforeFinish,
             job.SandboxOutputFolder, job.NetworkingEnabled));
    }

    [TestMethod]
    [DataRow(0, 5)]
    [DataRow(-10, 5)]
    [DataRow(5, 5)]
    [DataRow(600, 600)]
    [DataRow(100000, 600)]
    public void QuietSecondsOutOfRange_Planned_Clamped(int asked, int expected)
    {
        var job = Plan(Request() with { QuietSecondsBeforeFinish = asked }).Job;

        Assert.AreEqual(expected, job.QuietSecondsBeforeFinish);
    }

    [TestMethod]
    public void RequestedOptions_Planned_PassedToConfig()
    {
        var options = new WsbOptions { Networking = true, MemoryInMB = 4096 };

        var plan = Plan(Request() with { Options = options });

        Assert.AreEqual(options, plan.Config.Options);
    }

    [TestMethod]
    [DataRow(@"setup.exe")]
    [DataRow(@"Downloads\setup.exe")]
    public void RelativeFilePath_Planned_Throws(string path)
    {
        Assert.ThrowsExactly<ArgumentException>(() => Plan(Request(path)));
    }

    [TestMethod]
    [DataRow(@"C:\Downloads\a:b.exe")]
    [DataRow(@"C:\Downloads\..")]
    public void BadFileName_Planned_Throws(string path)
    {
        Assert.ThrowsExactly<ArgumentException>(() => Plan(Request(path)));
    }

    [TestMethod]
    [DataRow("/S\r\n/D")]
    [DataRow("/S\n")]
    public void MultiLineArguments_Planned_Throws(string arguments)
    {
        Assert.ThrowsExactly<ArgumentException>(() => Plan(Request() with { Arguments = arguments }));
    }

    [TestMethod]
    public void Plan_WrittenAsWsb_ProducesValidXml()
    {
        var plan = Plan(Request(), Small);

        var xml = WsbWriter.ToXml(plan.Config);

        Assert.Contains("<Command>cmd.exe /c set", xml);
    }

    [TestMethod]
    public void StandaloneAgent_LogonCommand_StartsAgentDirectly()
    {
        Assert.AreEqual(
            @"""C:\SandboxLauncher\app\SandboxLauncher.exe"" --agent ""C:\SandboxLauncher\job\job.json""",
            SandboxPlanner.LogonCommand(Standalone));
    }

    [TestMethod]
    public void SmallAgent_LogonCommand_SetsDotnetRootFirst()
    {
        Assert.AreEqual(
            @"cmd.exe /c set ""DOTNET_ROOT=C:\SandboxLauncher\dotnet"" && set ""DOTNET_ROOT_X64=C:\SandboxLauncher\dotnet"" && start """" ""C:\SandboxLauncher\app\SandboxLauncher.exe"" --agent ""C:\SandboxLauncher\job\job.json""",
            SandboxPlanner.LogonCommand(Small));
    }

    [TestMethod]
    public void SeededRandom_NewRunId_TimeStampThenFiveSafeLetters()
    {
        var at = new DateTimeOffset(2026, 12, 14, 9, 5, 7, TimeSpan.FromHours(-5));

        var id = SandboxPlanner.NewRunId(at, new Random(42));

        Assert.MatchesRegex("^20261214-090507-[a-km-z2-9]{5}$", id);
        Assert.AreEqual(id, SandboxPlanner.NewRunId(at, new Random(42)));
    }

    [TestMethod]
    [DataRow(@"C:\Program Files\dotnet\shared\Microsoft.NETCore.App\10.0.1\", @"C:\Program Files\dotnet")]
    [DataRow(@"C:\Program Files\dotnet\shared\Microsoft.NETCore.App\10.0.1", @"C:\Program Files\dotnet")]
    [DataRow(@"C:\Program Files\dotnet\SHARED\microsoft.netcore.app\10.0.1\", @"C:\Program Files\dotnet")]
    [DataRow(@"D:\shared\Microsoft.NETCore.App\10.0.1\", @"D:\")]
    public void SharedRuntimeFolder_DotnetRootWorkedOut_IsInstallFolder(string runtimeDirectory, string expected)
    {
        Assert.AreEqual(expected, SandboxPlanner.DotnetRootFromRuntimeDirectory(runtimeDirectory));
    }

    [TestMethod]
    [DataRow(@"C:\Tools\SandboxLauncher\")]
    [DataRow(@"C:\Tools\shared\Other.App\10.0.1\")]
    public void SelfContainedAppFolder_DotnetRootWorkedOut_IsNull(string runtimeDirectory)
    {
        Assert.IsNull(SandboxPlanner.DotnetRootFromRuntimeDirectory(runtimeDirectory));
    }
}
