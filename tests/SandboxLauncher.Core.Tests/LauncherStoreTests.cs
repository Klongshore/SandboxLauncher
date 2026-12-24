using SandboxLauncher.Core.Reports;
using SandboxLauncher.Core.Sandbox;
using SandboxLauncher.Core.Storage;
using static SandboxLauncher.Core.Tests.Build;

namespace SandboxLauncher.Core.Tests;

[TestClass]
public sealed class LauncherStoreTests
{
    private string _root = "";

    [TestInitialize]
    public void CreateFolder() => _root = Path.Combine(Path.GetTempPath(), "SandboxLauncherTests-" + Guid.NewGuid().ToString("N"));

    [TestCleanup]
    public void DeleteFolder()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private LauncherStore Store() => new(_root);

    private static RunRecord Run(string id, DateTimeOffset startedAt) => new()
    {
        RunId = id,
        FilePath = @"C:\Downloads\setup.exe",
        FileName = "setup.exe",
        FileSize = 1234,
        Sha256 = "abc",
        StartedAt = startedAt,
        Options = new WsbOptions { Networking = true },
        Arguments = "/S",
    };

    [TestMethod]
    public void NewFolder_StoreCreated_ReportsAndRunsFoldersExist()
    {
        var store = Store();

        Assert.IsTrue(Directory.Exists(store.ReportsFolder));
        Assert.IsTrue(Directory.Exists(store.RunsFolder));
    }

    [TestMethod]
    public void NoSettingsFile_Loaded_Defaults()
    {
        var settings = Store().LoadSettings();

        Assert.AreEqual((WsbOptions.Cautious, true, true, 15), (settings.Options, settings.CopyToDownloads, settings.AutoFinish, settings.QuietSecondsBeforeFinish));
    }

    [TestMethod]
    public void Settings_SavedThenLoaded_RoundTripIncludingOptions()
    {
        var store = Store();
        var options = new WsbOptions { Networking = true, Clipboard = true, ProtectedClient = false, MemoryInMB = 4096 };
        store.SaveSettings(new LauncherSettings
        {
            Options = options,
            ShareWholeFolder = true,
            CopyToDownloads = false,
            AutoFinish = false,
            QuietSecondsBeforeFinish = 42,
            EnableRequestedAt = Morning,
        });

        var loaded = Store().LoadSettings();

        Assert.AreEqual(options, loaded.Options);
        Assert.AreEqual((true, false, false, 42, (DateTimeOffset?)Morning),
            (loaded.ShareWholeFolder, loaded.CopyToDownloads, loaded.AutoFinish, loaded.QuietSecondsBeforeFinish, loaded.EnableRequestedAt));
    }

    [TestMethod]
    [DataRow("{ broken")]
    [DataRow("null")]
    [DataRow("")]
    public void DamagedSettingsFile_Loaded_Defaults(string text)
    {
        var store = Store();
        File.WriteAllText(Path.Combine(_root, "settings.json"), text);

        Assert.AreEqual(WsbOptions.Cautious, store.LoadSettings().Options);
    }

    [TestMethod]
    public void RunAndReport_SavedThenLoaded_BothComeBack()
    {
        var store = Store();
        store.SaveRun(Run("run-1", Morning));
        store.SaveReport("run-1", ReportJsonTests.FullReport());

        var loaded = Store().Load("run-1")!;

        Assert.AreEqual(("setup.exe", "/S", true, Morning), (loaded.Run.FileName, loaded.Run.Arguments, loaded.Run.Options.Networking, loaded.Run.StartedAt));
        Assert.AreEqual(ReportJson.Write(ReportJsonTests.FullReport()), ReportJson.Write(loaded.Report!));
        Assert.IsTrue(store.HasReport("run-1"));
    }

    [TestMethod]
    public void RunWithoutReport_Loaded_ReportIsNull()
    {
        var store = Store();
        store.SaveRun(Run("run-1", Morning));

        var loaded = store.Load("run-1")!;

        Assert.IsNull(loaded.Report);
        Assert.IsFalse(store.HasReport("run-1"));
    }

    [TestMethod]
    public void DamagedReportFile_Loaded_RunWithoutReport()
    {
        var store = Store();
        store.SaveRun(Run("run-1", Morning));
        File.WriteAllText(Path.Combine(store.ReportsFolder, "run-1.report.json"), "{ not json");

        var loaded = store.Load("run-1")!;

        Assert.AreEqual("run-1", loaded.Run.RunId);
        Assert.IsNull(loaded.Report);
    }

    [TestMethod]
    public void ReportWithHostileText_SavedThenLoaded_Cleaned()
    {
        var store = Store();
        store.SaveRun(Run("run-1", Morning));
        store.SaveReport("run-1", new SandboxReport { FileName = "photo‮gpj.exe" });

        Assert.AreEqual("photo�gpj.exe", store.Load("run-1")!.Report!.FileName);
    }

    [TestMethod]
    public void DamagedRunFile_Loaded_Null()
    {
        var store = Store();
        File.WriteAllText(Path.Combine(store.ReportsFolder, "run-1.run.json"), "{ not json");

        Assert.IsNull(store.Load("run-1"));
    }

    [TestMethod]
    [DataRow("no-such-run")]
    [DataRow(@"..\x")]
    [DataRow("../x")]
    [DataRow("")]
    public void UnknownOrUnsafeId_Loaded_Null(string id)
    {
        Assert.IsNull(Store().Load(id));
    }

    [TestMethod]
    public void FileOutsideReportsFolder_LoadedByTraversalId_Null()
    {
        var store = Store();
        store.SaveRun(Run("run-1", Morning));
        File.Copy(Path.Combine(store.ReportsFolder, "run-1.run.json"), Path.Combine(_root, "secret.run.json"));

        Assert.IsNull(store.Load("../secret"));
    }

    [TestMethod]
    public void SeveralRunsAndADamagedFile_Listed_NewestFirstDamagedSkipped()
    {
        var store = Store();
        store.SaveRun(Run("old", Morning));
        store.SaveRun(Run("newest", Morning.AddHours(2)));
        store.SaveRun(Run("middle", Morning.AddHours(1)));
        File.WriteAllText(Path.Combine(store.ReportsFolder, "broken.run.json"), "{ not json");

        CollectionAssert.AreEqual(new[] { "newest", "middle", "old" }, store.ListRuns().Select(r => r.RunId).ToArray());
    }

    [TestMethod]
    public void RunWithReport_Deleted_BothFilesGone()
    {
        var store = Store();
        store.SaveRun(Run("run-1", Morning));
        store.SaveReport("run-1", new SandboxReport());

        store.Delete("run-1");

        Assert.IsNull(store.Load("run-1"));
        Assert.IsFalse(store.HasReport("run-1"));
        Assert.IsEmpty(Directory.GetFiles(store.ReportsFolder));
    }

    [TestMethod]
    public void UnknownRun_Deleted_NothingHappens()
    {
        var store = Store();
        store.SaveRun(Run("run-1", Morning));

        store.Delete("other");
        store.Delete(@"..\run-1");

        Assert.IsNotNull(store.Load("run-1"));
    }

    [TestMethod]
    [DataRow("20261214-090000-abcde", true)]
    [DataRow("A1-b2", true)]
    [DataRow("", false)]
    [DataRow(@"..\x", false)]
    [DataRow("a/b", false)]
    [DataRow("a.b", false)]
    [DataRow("a b", false)]
    [DataRow("é", false)]
    public void RunId_CheckedForSafety_OnlyAsciiLettersDigitsAndDashes(string id, bool expected)
    {
        Assert.AreEqual(expected, LauncherStore.IsSafeId(id));
    }

    [TestMethod]
    public void IdLongerThan64_CheckedForSafety_Refused()
    {
        Assert.IsTrue(LauncherStore.IsSafeId(new string('a', 64)));
        Assert.IsFalse(LauncherStore.IsSafeId(new string('a', 65)));
    }
}
