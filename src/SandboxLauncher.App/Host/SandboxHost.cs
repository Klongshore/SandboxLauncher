using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SandboxLauncher.Core.Reports;
using SandboxLauncher.Core.Sandbox;
using SandboxLauncher.Core.Storage;

namespace SandboxLauncher.App.Host;

/// <summary>Prepares a run's folders, starts Windows Sandbox and waits for the report.</summary>
internal sealed class SandboxHost(LauncherStore store)
{
    /// <summary>Process names Windows Sandbox uses while a sandbox is open (they differ between Windows versions).</summary>
    private static readonly string[] SandboxProcesses = ["WindowsSandbox", "WindowsSandboxClient", "WindowsSandboxRemoteSession"];

    public static bool SandboxIsOpen() =>
        SandboxProcesses.Any(n => Process.GetProcessesByName(n).Length > 0);

    /// <summary>Copies what the sandbox needs and writes the .wsb file. Slow for big files, so run it off the UI thread.</summary>
    public (RunRecord Run, SandboxPlan Plan, string WsbPath) Prepare(LaunchRequest request, IProgress<string>? progress = null)
    {
        var info = new FileInfo(request.FilePath);
        if (!info.Exists)
        {
            throw new FileNotFoundException("The file isn't there any more.", request.FilePath);
        }

        progress?.Report("Working out the file's fingerprint (SHA-256)…");
        string hash;
        using (var stream = info.OpenRead())
        {
            hash = Convert.ToHexStringLower(SHA256.HashData(stream));
        }

        var runId = SandboxPlanner.NewRunId(DateTimeOffset.Now);
        var agent = EnsureAgentCopy();
        var plan = SandboxPlanner.Plan(runId, store.RunsFolder, request, agent);

        Directory.CreateDirectory(plan.Folders.Job);
        Directory.CreateDirectory(plan.Folders.Input);
        Directory.CreateDirectory(plan.Folders.Output);
        if (plan.CopyAs is { } name)
        {
            progress?.Report("Copying the file for the sandbox…");
            File.Copy(request.FilePath, Path.Combine(plan.Folders.Input, name));
        }

        File.WriteAllText(Path.Combine(plan.Folders.Job, SandboxPlanner.JobFileName), JsonSerializer.Serialize(plan.Job, ReportJson.Options));
        var wsb = Path.Combine(plan.Folders.Run, "sandbox.wsb");
        File.WriteAllText(wsb, WsbWriter.ToXml(plan.Config), new UTF8Encoding(false));

        var run = new RunRecord
        {
            RunId = runId,
            FilePath = request.FilePath,
            FileName = info.Name,
            FileSize = info.Length,
            Sha256 = hash,
            StartedAt = DateTimeOffset.Now,
            Options = request.Options,
            SharedWholeFolder = request.ShareWholeFolder,
            Arguments = request.Arguments,
        };
        store.SaveRun(run);
        return (run, plan, wsb);
    }

    public static void Start(string wsbPath)
    {
        var exe = WindowsSetup.SandboxExe;
        Process.Start(File.Exists(exe)
            ? new ProcessStartInfo(exe, $"\"{wsbPath}\"") { UseShellExecute = false }
            : new ProcessStartInfo(wsbPath) { UseShellExecute = true });
    }

    /// <summary>
    /// Keeps a copy of this app where the sandbox can read it, so the sandbox never sees the folder you keep the
    /// app in (often Downloads). Recopied only when the app changed.
    /// </summary>
    private AgentLocation EnsureAgentCopy()
    {
        var self = Environment.ProcessPath ?? throw new InvalidOperationException("Can't find this app's own file.");
        var name = Path.GetFileName(self);
        Directory.CreateDirectory(store.AgentFolder);
        var target = Path.Combine(store.AgentFolder, name);
        var source = new FileInfo(self);
        var existing = new FileInfo(target);
        if (!existing.Exists || existing.Length != source.Length || existing.LastWriteTimeUtc != source.LastWriteTimeUtc)
        {
            try
            {
                File.Copy(self, target, overwrite: true);
                File.SetLastWriteTimeUtc(target, source.LastWriteTimeUtc);
            }
            catch (IOException) when (existing.Exists)
            {
                // An open sandbox may be using the old copy; it still works.
            }
        }

        var dotnetRoot = SandboxPlanner.DotnetRootFromRuntimeDirectory(RuntimeEnvironment.GetRuntimeDirectory());
        return new AgentLocation(store.AgentFolder, name, dotnetRoot);
    }

    /// <summary>Deletes a run's working folders (never the saved report). Links inside are removed, not followed.</summary>
    public static void CleanUp(RunFolders folders)
    {
        try
        {
            if (Directory.Exists(folders.Run))
            {
                Directory.Delete(folders.Run, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Tried again the next time the app starts.
        }
    }

    /// <summary>Removes working folders left from earlier runs, when no sandbox is open.</summary>
    public void CleanUpOldRuns()
    {
        if (SandboxIsOpen() || !Directory.Exists(store.RunsFolder))
        {
            return;
        }

        foreach (var dir in Directory.EnumerateDirectories(store.RunsFolder))
        {
            CleanUp(RunFolders.For(store.RunsFolder, Path.GetFileName(dir)));
        }
    }
}

/// <summary>
/// Watches one run's output folder. Only status.txt and report.json are ever read from it, with size limits,
/// and neither may be a link.
/// </summary>
internal sealed class RunMonitor : IDisposable
{
    private readonly LauncherStore _store;
    private readonly RunRecord _run;
    private readonly RunFolders _folders;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    private readonly DateTimeOffset _startedAt = DateTimeOffset.Now;
    private bool _sawSandbox;
    private bool _haveReport;
    private bool _done;

    public RunMonitor(LauncherStore store, RunRecord run, RunFolders folders)
    {
        _store = store;
        _run = run;
        _folders = folders;
        _timer.Tick += (_, _) => Tick();
    }

    public event Action<AgentPhase>? PhaseChanged;
    public event Action<SandboxReport>? ReportArrived;

    /// <summary>The sandbox closed; the text says what happened when no report came.</summary>
    public event Action<string?>? Ended;

    public AgentPhase Phase { get; private set; } = AgentPhase.Unknown;

    public void Start() => _timer.Start();

    private void Tick()
    {
        if (_done)
        {
            return;
        }

        var open = SandboxHost.SandboxIsOpen();
        _sawSandbox |= open;

        var status = ReadSmall(Path.Combine(_folders.Output, AgentStatus.FileName), AgentStatus.MaxBytes);
        var phase = AgentStatus.Parse(status);
        if (phase != AgentPhase.Unknown && phase != Phase)
        {
            Phase = phase;
            PhaseChanged?.Invoke(phase);
        }

        if (!_haveReport)
        {
            TryReadReport();
        }

        var gaveUpWaitingToStart = !_sawSandbox && DateTimeOffset.Now - _startedAt > TimeSpan.FromMinutes(3);
        if ((_sawSandbox && !open) || gaveUpWaitingToStart)
        {
            _done = true;
            _timer.Stop();
            if (!_haveReport)
            {
                TryReadReport();
            }

            string? why = null;
            if (!_haveReport)
            {
                why = gaveUpWaitingToStart
                    ? "Windows Sandbox didn't start. If another sandbox was already open, close it and try again."
                    : Phase == AgentPhase.Failed
                        ? "The helper in the sandbox ran into a problem, so no report was written."
                        : "Windows Sandbox was closed before the report was written.";
                _run.Outcome = why;
                _store.SaveRun(_run);
            }

            SandboxHost.CleanUp(_folders);
            Ended?.Invoke(why);
        }
    }

    private void TryReadReport()
    {
        var path = Path.Combine(_folders.Output, ReportJson.FileName);
        var text = ReadSmall(path, ReportJson.MaxBytes);
        if (text is null)
        {
            return;
        }

        try
        {
            var report = ReportJson.ReadUntrusted(text);
            if (report.RunId != _run.RunId)
            {
                return;
            }

            _haveReport = true;
            _store.SaveReport(_run.RunId, report);
            _run.ReportReceivedAt = DateTimeOffset.Now;
            _run.Outcome = null;
            _store.SaveRun(_run);
            ReportArrived?.Invoke(report);
        }
        catch (InvalidDataException)
        {
            // Half-written or not a report; the helper writes it in one move, so try again next second.
        }
    }

    /// <summary>Reads a file only when it's a plain file (not a link) and no bigger than the limit.</summary>
    private static string? ReadSmall(string path, long maxBytes)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Attributes.HasFlag(FileAttributes.ReparsePoint) || info.Length > maxBytes)
            {
                return null;
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > maxBytes)
            {
                return null;
            }

            using var reader = new StreamReader(stream, Encoding.UTF8);
            return reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void Dispose() => _timer.Dispose();
}
