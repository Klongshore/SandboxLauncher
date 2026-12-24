namespace SandboxLauncher.Core.Agent;

/// <summary>One running process as seen in a sample of the process list.</summary>
public sealed record ProcessSample(int Pid, int ParentPid, string Name, DateTimeOffset? CreatedAt, string? Path = null, string? CommandLine = null);

/// <summary>A program that started while the file was being watched.</summary>
public sealed class ProcessRecord
{
    public required int Pid { get; init; }
    public required int ParentPid { get; init; }
    public required string Name { get; init; }
    public string? Path { get; set; }
    public string? CommandLine { get; set; }
    public required DateTimeOffset FirstSeen { get; init; }

    /// <summary>When Windows says the process started, if it could tell.</summary>
    public DateTimeOffset? CreatedAt { get; init; }
    public DateTimeOffset? Ended { get; set; }

    /// <summary>True when the file itself, or something it started (and so on), started this program.</summary>
    public bool StartedByFile { get; set; }

    /// <summary>Name of the program that started this one, when it's known.</summary>
    public string? ParentName { get; set; }
}

/// <summary>
/// Follows the processes that appear after the baseline sample and works out which belong to the file's process
/// tree. Process ids get reused, so a child only counts when it was created after its parent.
/// </summary>
public sealed class ProcessTracker
{
    private readonly HashSet<(int Pid, DateTimeOffset? Created)> _baseline = [];
    private readonly Dictionary<(int Pid, DateTimeOffset? Created), ProcessRecord> _seen = [];
    private readonly int? _launcherPid;
    private readonly int _maxRecords;

    /// <param name="baseline">Everything running before the file was opened.</param>
    /// <param name="launcherPid">The helper's own process: what it starts is the file, so its children count as the file's.</param>
    /// <param name="maxRecords">Stop recording new processes after this many.</param>
    public ProcessTracker(IEnumerable<ProcessSample> baseline, int? launcherPid = null, int maxRecords = 5000)
    {
        foreach (var p in baseline)
        {
            _baseline.Add((p.Pid, p.CreatedAt));
        }

        _launcherPid = launcherPid;
        _maxRecords = maxRecords;
    }

    /// <summary>The process the launch returned, if any. Some files open in a program that was already running.</summary>
    public int? RootPid { get; private set; }

    public bool Truncated { get; private set; }

    /// <summary>When the last process in the file's tree appeared or was last seen running.</summary>
    public DateTimeOffset? LastTreeActivity { get; private set; }

    public IReadOnlyList<ProcessRecord> Records => _seen.Values.OrderBy(r => r.FirstSeen).ThenBy(r => r.Pid).ToList();

    public bool AnyTreeProcessSeen => _seen.Values.Any(r => r.StartedByFile);

    public bool TreeAlive => _seen.Values.Any(r => r.StartedByFile && r.Ended is null);

    public void SetRoot(int pid) => RootPid = pid;

    /// <summary>Feeds one sample of the whole process list.</summary>
    public void Observe(IReadOnlyCollection<ProcessSample> sample, DateTimeOffset now)
    {
        var current = new HashSet<(int, DateTimeOffset?)>();
        var byPid = sample.GroupBy(p => p.Pid).ToDictionary(g => g.Key, g => g.First());
        foreach (var p in sample.OrderBy(p => p.CreatedAt ?? now))
        {
            var key = (p.Pid, p.CreatedAt);
            current.Add(key);
            if (_baseline.Contains(key) || p.Pid == _launcherPid || IsLauncherConsole(p))
            {
                continue;
            }

            if (!_seen.TryGetValue(key, out var record))
            {
                if (_seen.Count >= _maxRecords)
                {
                    Truncated = true;
                    continue;
                }

                record = new ProcessRecord
                {
                    Pid = p.Pid,
                    ParentPid = p.ParentPid,
                    Name = p.Name,
                    Path = p.Path,
                    CommandLine = p.CommandLine,
                    FirstSeen = now,
                    CreatedAt = p.CreatedAt,
                };
                if (byPid.TryGetValue(p.ParentPid, out var parent) && Older(parent, p))
                {
                    record.ParentName = parent.Name;
                }

                record.StartedByFile = IsRoot(p) || p.ParentPid == _launcherPid || ParentInTree(p);
                _seen[key] = record;
            }
            else
            {
                record.Path ??= p.Path;
                record.CommandLine ??= p.CommandLine;
            }

            if (record.StartedByFile)
            {
                LastTreeActivity = now;
            }
        }

        foreach (var (key, record) in _seen)
        {
            if (record.Ended is null && !current.Contains(key))
            {
                record.Ended = now;
                if (record.StartedByFile)
                {
                    LastTreeActivity = now;
                }
            }
        }
    }

    // A console host (conhost.exe) that Windows attaches to the helper isn't something the file did.
    private bool IsLauncherConsole(ProcessSample p) =>
        p.ParentPid == _launcherPid && p.Pid != RootPid && p.Name.Equals("conhost.exe", StringComparison.OrdinalIgnoreCase);

    private bool _rootMatched;
    private DateTimeOffset? _rootCreated;

    /// <summary>The launched process, matched once by pid; a later process that reuses the pid isn't the root.</summary>
    private bool IsRoot(ProcessSample p)
    {
        if (RootPid != p.Pid)
        {
            return false;
        }

        if (_rootMatched)
        {
            return p.CreatedAt == _rootCreated;
        }

        _rootMatched = true;
        _rootCreated = p.CreatedAt;
        return true;
    }

    private bool ParentInTree(ProcessSample p) =>
        _seen.Values.Any(r => r.StartedByFile && r.Pid == p.ParentPid
            && (r.CreatedAt is null || p.CreatedAt is null || r.CreatedAt <= p.CreatedAt)
            && (r.Ended is null || p.CreatedAt is null || r.Ended >= p.CreatedAt));

    private static bool Older(ProcessSample parent, ProcessSample child) =>
        parent.CreatedAt is null || child.CreatedAt is null || parent.CreatedAt <= child.CreatedAt;
}
