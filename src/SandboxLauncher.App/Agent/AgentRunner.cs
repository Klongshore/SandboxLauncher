using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using SandboxLauncher.App.Windows;
using SandboxLauncher.Core.Agent;
using SandboxLauncher.Core.Reports;
using SandboxLauncher.Core.Sandbox;
using SandboxLauncher.Core.Tracking;

namespace SandboxLauncher.App.Agent;

/// <summary>
/// The helper that runs inside the sandbox: records the sandbox, opens the file, watches what it does, records
/// again, and writes the report to the one folder the host can read.
/// </summary>
internal sealed class AgentRunner : IDisposable
{
    private readonly SandboxJob _job;
    private readonly FileActivityLog _files = new();
    private readonly NetworkLog _network = new();
    private readonly List<string> _problems = [];
    private readonly List<string> _networkNotes = [];
    private readonly object _lock = new();
    private FileActivityWatcher? _fileWatcher;
    private EtwNetworkWatcher? _etw;
    private ProcessTracker? _tracker;
    private System.Threading.Timer? _sampler;
    private Snapshot? _before;
    private DateTimeOffset _startedAt;
    private string? _startError;
    private int _sampling;

    private AgentRunner(SandboxJob job) => _job = job;

    public SandboxJob Job => _job;

    public event Action<AgentPhase>? PhaseChanged;

    public static AgentRunner Load(string jobPath)
    {
        var job = JsonSerializer.Deserialize<SandboxJob>(File.ReadAllText(jobPath), ReportJson.Options)
                  ?? throw new InvalidDataException("The job file is empty.");
        return new AgentRunner(job);
    }

    public ProcessTracker? Tracker => _tracker;

    /// <summary>Takes the "before" snapshot, starts the watchers and opens the file. Runs on a worker thread.</summary>
    public void Start()
    {
        SetPhase(AgentPhase.TakingBeforeSnapshot);
        _before = NewTaker().Take("Before opening the file");

        var target = _job.SandboxFilePath;
        if (_job.CopyToDownloads && File.Exists(target))
        {
            var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            Directory.CreateDirectory(downloads);
            var copy = Path.Combine(downloads, _job.FileName);
            File.Copy(target, copy, overwrite: true);
            target = copy;
        }

        // Start following files after the copy, so the copy itself isn't listed as something the file did.
        _fileWatcher = new FileActivityWatcher(_files);
        _fileWatcher.Start();
        _problems.AddRange(_fileWatcher.Problems);

        _etw = new EtwNetworkWatcher(_network, NameOf);
        _etw.Start();
        if (_etw.Problem is { } p)
        {
            _networkNotes.Add(p);
        }

        _networkNotes.Add(_job.NetworkingEnabled
            ? "Networking was on, so the file could reach the internet."
            : "Networking was off, so nothing could leave the sandbox. Name lookups and connection attempts are still listed, because they show what the file wanted to reach.");

        _tracker = new ProcessTracker(NativeProcesses.Sample(), Environment.ProcessId);
        _startedAt = DateTimeOffset.UtcNow;
        try
        {
            var info = new ProcessStartInfo(target)
            {
                UseShellExecute = true,
                Arguments = _job.Arguments,
                WorkingDirectory = Path.GetDirectoryName(target) ?? "",
            };
            using var process = Process.Start(info);
            if (process is not null)
            {
                _tracker.SetRoot(process.Id);
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            _startError = ex.Message;
        }

        _sampler = new System.Threading.Timer(_ => Sample(), null, 0, 500);
        SetPhase(AgentPhase.Watching);
    }

    public bool StartFailed => _startError is not null;

    private void Sample()
    {
        if (Interlocked.Exchange(ref _sampling, 1) == 1)
        {
            return;
        }

        try
        {
            var now = DateTimeOffset.UtcNow;
            var sample = NativeProcesses.Sample();
            lock (_lock)
            {
                _tracker?.Observe(sample, now);
            }

            // Connections and listening ports from the table, for when tracing isn't available or misses one.
            foreach (var row in TcpTable.Read())
            {
                if (row.Pid == Environment.ProcessId || row.Pid <= 4)
                {
                    continue;
                }

                if (row.Listening)
                {
                    if (IsNewProcess(row.Pid))
                    {
                        _network.Add(NetworkKind.Listening, "", row.LocalPort, row.Pid, NameOf(row.Pid), now);
                    }
                }
                else
                {
                    _network.Add(NetworkKind.Connection, row.Remote.ToString(), row.RemotePort, row.Pid, NameOf(row.Pid), now, row.Established ? true : null);
                }
            }
        }
        catch (Exception ex)
        {
            lock (_lock)
            {
                if (_problems.Count < 20)
                {
                    _problems.Add($"Watching programs: {ex.Message}");
                }
            }
        }
        finally
        {
            Volatile.Write(ref _sampling, 0);
        }
    }

    private bool IsNewProcess(int pid)
    {
        lock (_lock)
        {
            return _tracker?.Records.Any(r => r.Pid == pid && r.Ended is null) == true;
        }
    }

    private string NameOf(int pid)
    {
        lock (_lock)
        {
            var record = _tracker?.Records.LastOrDefault(r => r.Pid == pid);
            if (record is not null)
            {
                return record.Name;
            }
        }

        try
        {
            using var p = Process.GetProcessById(pid);
            return p.ProcessName + ".exe";
        }
        catch
        {
            return pid == 4 ? "System" : $"process {pid}";
        }
    }

    public bool ShouldFinishByItself()
    {
        lock (_lock)
        {
            return _job.AutoFinish && _tracker is not null && FinishPolicy.ShouldFinish(_tracker, DateTimeOffset.UtcNow, _job.QuietSecondsBeforeFinish);
        }
    }

    public int? SecondsUntilFinish()
    {
        lock (_lock)
        {
            return _job.AutoFinish && _tracker is not null ? FinishPolicy.SecondsLeft(_tracker, DateTimeOffset.UtcNow, _job.QuietSecondsBeforeFinish) : null;
        }
    }

    /// <summary>Stops watching, takes the "after" snapshot and writes the report. Runs on a worker thread.</summary>
    public void Finish(FinishReason reason)
    {
        SetPhase(AgentPhase.TakingAfterSnapshot);
        Thread.Sleep(1500); // Let the last file and network events arrive.
        _sampler?.Dispose();
        Sample();
        _fileWatcher?.Dispose();
        _etw?.Dispose();

        var after = NewTaker().Take("After");
        var diff = SnapshotDiffer.Compare(_before!, after, NoiseRules);
        if (_etw?.Problem is { } late && !_networkNotes.Contains(late))
        {
            _networkNotes.Add(late);
        }

        List<ProcessRecord> processes;
        bool processesTruncated;
        lock (_lock)
        {
            processes = _tracker?.Records.ToList() ?? [];
            processesTruncated = _tracker?.Truncated == true;
        }

        var report = new SandboxReport
        {
            RunId = _job.RunId,
            FileName = _job.FileName,
            StartedAt = _startedAt,
            FinishedAt = DateTimeOffset.UtcNow,
            HowItFinished = _startError is not null ? FinishReason.DidNotStart : reason,
            StartError = _startError,
            HelperWasAdministrator = new WindowsSystemInfo().IsElevated,
            NetworkingEnabled = _job.NetworkingEnabled,
            Changes = ReportBuilder.FromDiff(diff),
            NotCompared = diff.NotCompared.ToList(),
            Warnings = diff.Warnings.ToList(),
            Processes = processes,
            ProcessesTruncated = processesTruncated,
            Network = _network.Records().ToList(),
            NetworkTruncated = _network.Truncated,
            NetworkNotes = _networkNotes,
            Files = _files.Records().ToList(),
            FilesTruncated = _files.Truncated,
            FileBatchesMissed = _files.MissedBatches,
            Problems = [.. _problems, .. ReportBuilder.Problems(_before!, after)],
        };

        var output = _job.SandboxOutputFolder;
        var partial = Path.Combine(output, ReportJson.FileName + ".partial");
        File.WriteAllText(partial, ReportJson.Write(report));
        File.Move(partial, Path.Combine(output, ReportJson.FileName), overwrite: true);
        SetPhase(AgentPhase.ReportWritten);
    }

    /// <summary>Changes the sandbox makes to itself while it settles in, which have nothing to do with the file.</summary>
    private static readonly IgnoreRule[] NoiseRules =
    [
        new(ItemCategory.ScheduledTask, @"\Microsoft\Windows\*"),
        new(ItemCategory.FileSystem, @"%LocalAppData%\Microsoft*"),
        new(ItemCategory.FileSystem, @"%LocalAppData%\Temp*"),
        new(ItemCategory.RegistryArea, @"HKLM\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters|Hostname"),
    ];

    private static SnapshotTaker NewTaker() => new(Collectors.All(), new WindowsSystemInfo(), TimeProvider.System);

    public void SetPhase(AgentPhase phase)
    {
        try
        {
            File.WriteAllText(Path.Combine(_job.SandboxOutputFolder, AgentStatus.FileName), AgentStatus.Write(phase));
        }
        catch (IOException)
        {
            // Progress is a nicety; the report is what matters.
        }

        PhaseChanged?.Invoke(phase);
    }

    public void Dispose()
    {
        _sampler?.Dispose();
        _fileWatcher?.Dispose();
        _etw?.Dispose();
    }
}
