using System.Text.Json;
using System.Text.Json.Serialization;
using SandboxLauncher.Core.Reports;
using SandboxLauncher.Core.Sandbox;

namespace SandboxLauncher.Core.Storage;

public sealed class LauncherSettings
{
    public WsbOptions Options { get; set; } = WsbOptions.Cautious;
    public bool ShareWholeFolder { get; set; }
    public bool CopyToDownloads { get; set; } = true;
    public bool AutoFinish { get; set; } = true;
    public int QuietSecondsBeforeFinish { get; set; } = 15;

    /// <summary>When the user last asked the app to turn on Windows Sandbox.</summary>
    public DateTimeOffset? EnableRequestedAt { get; set; }
}

/// <summary>A run with its report, if one came back.</summary>
public sealed record StoredRun(RunRecord Run, SandboxReport? Report);

/// <summary>
/// Keeps settings, run records and reports as JSON under one folder (on Windows:
/// %LOCALAPPDATA%\SandboxLauncher). Reports are kept only after <see cref="ReportJson.ReadUntrusted"/> has
/// cleaned them.
/// </summary>
public sealed class LauncherStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public LauncherStore(string root)
    {
        Root = root;
        Directory.CreateDirectory(ReportsFolder);
        Directory.CreateDirectory(RunsFolder);
    }

    public string Root { get; }
    public string ReportsFolder => Path.Combine(Root, "reports");
    public string RunsFolder => Path.Combine(Root, "runs");
    public string AgentFolder => Path.Combine(Root, "app");
    private string SettingsFile => Path.Combine(Root, "settings.json");

    public LauncherSettings LoadSettings()
    {
        try
        {
            return File.Exists(SettingsFile)
                ? JsonSerializer.Deserialize<LauncherSettings>(File.ReadAllText(SettingsFile), Json) ?? new()
                : new();
        }
        catch (JsonException)
        {
            return new();
        }
    }

    public void SaveSettings(LauncherSettings settings) => WriteAtomic(SettingsFile, JsonSerializer.Serialize(settings, Json));

    public void SaveRun(RunRecord run) => WriteAtomic(RunFile(run.RunId), JsonSerializer.Serialize(run, Json));

    public void SaveReport(string runId, SandboxReport report) =>
        WriteAtomic(ReportFile(runId), ReportJson.Write(report));

    public StoredRun? Load(string runId)
    {
        if (!IsSafeId(runId) || !File.Exists(RunFile(runId)))
        {
            return null;
        }

        RunRecord? run;
        try
        {
            run = JsonSerializer.Deserialize<RunRecord>(File.ReadAllText(RunFile(runId)), Json);
        }
        catch (JsonException)
        {
            return null;
        }

        if (run is null)
        {
            return null;
        }

        SandboxReport? report = null;
        if (File.Exists(ReportFile(runId)))
        {
            try
            {
                report = ReportJson.ReadUntrusted(File.ReadAllText(ReportFile(runId)));
            }
            catch (InvalidDataException)
            {
                report = null;
            }
        }

        return new StoredRun(run, report);
    }

    /// <summary>Every run, newest first.</summary>
    public IReadOnlyList<RunRecord> ListRuns()
    {
        var runs = new List<RunRecord>();
        foreach (var file in Directory.EnumerateFiles(ReportsFolder, "*.run.json"))
        {
            try
            {
                if (JsonSerializer.Deserialize<RunRecord>(File.ReadAllText(file), Json) is { } run)
                {
                    runs.Add(run);
                }
            }
            catch (Exception ex) when (ex is JsonException or IOException)
            {
                // A damaged record is skipped rather than breaking the list.
            }
        }

        return runs.OrderByDescending(r => r.StartedAt).ToList();
    }

    public bool HasReport(string runId) => IsSafeId(runId) && File.Exists(ReportFile(runId));

    public void Delete(string runId)
    {
        if (!IsSafeId(runId))
        {
            return;
        }

        File.Delete(RunFile(runId));
        File.Delete(ReportFile(runId));
    }

    private string RunFile(string runId) => Path.Combine(ReportsFolder, runId + ".run.json");
    private string ReportFile(string runId) => Path.Combine(ReportsFolder, runId + ".report.json");

    /// <summary>Run ids are made by the app; anything else (like "..\x") is refused.</summary>
    public static bool IsSafeId(string runId) =>
        runId.Length is > 0 and <= 64 && runId.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    private static void WriteAtomic(string path, string text)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, text);
        File.Move(temp, path, overwrite: true);
    }
}
