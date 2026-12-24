namespace SandboxLauncher.Core.Agent;

public enum FileEventKind { Created, Changed, Deleted, Renamed }

/// <summary>What finally happened to one path during the run.</summary>
public enum FileOutcome
{
    Created,
    Changed,
    Deleted,

    /// <summary>Created and removed again during the run, like a temporary file.</summary>
    CreatedThenDeleted,
}

public sealed class FileRecord
{
    public required string Path { get; init; }
    public required FileOutcome Outcome { get; set; }
    public required DateTimeOffset FirstSeen { get; init; }
    public DateTimeOffset LastSeen { get; set; }

    /// <summary>The old path, when the file got here by being renamed or moved.</summary>
    public string? RenamedFrom { get; set; }
}

/// <summary>
/// Collects file events from a file system watcher, drops Windows' own background noise, and keeps one line per
/// path with what finally happened to it.
/// </summary>
public sealed class FileActivityLog(IEnumerable<string>? extraIgnoredPrefixes = null, int maxRecords = 20000)
{
    /// <summary>Folders Windows writes to on its own all the time.</summary>
    private static readonly string[] NoisePrefixes =
    [
        @"C:\SandboxLauncher\",
        @"C:\$Recycle.Bin\",
        @"C:\System Volume Information\",
        @"C:\$Extend\",
        @"C:\Windows\Prefetch\",
        @"C:\Windows\Logs\",
        @"C:\Windows\System32\LogFiles\",
        @"C:\Windows\System32\winevt\",
        @"C:\Windows\System32\config\",
        @"C:\Windows\System32\sru\",
        @"C:\Windows\System32\wdi\",
        @"C:\Windows\ServiceProfiles\",
        @"C:\Windows\SoftwareDistribution\",
        @"C:\Windows\Temp\MsEdgeCrashpad\",
        @"C:\Windows\bootstat.dat",
        @"C:\ProgramData\Microsoft\Windows Defender\",
        @"C:\ProgramData\Microsoft\Diagnosis\",
        @"C:\ProgramData\Microsoft\Windows\WER\",
        @"C:\ProgramData\Microsoft\Search\",
        @"C:\ProgramData\Microsoft\Windows\AppRepository\",
        @"C:\Users\WDAGUtilityAccount\AppData\Local\Microsoft\Windows\Explorer\",
        @"C:\Users\WDAGUtilityAccount\AppData\Local\Microsoft\Windows\Notifications\",
        @"C:\Users\WDAGUtilityAccount\AppData\Local\Microsoft\Windows\Caches\",
        @"C:\Users\WDAGUtilityAccount\AppData\Local\Packages\",
        @"C:\Users\WDAGUtilityAccount\AppData\Local\ConnectedDevicesPlatform\",
        @"C:\Users\WDAGUtilityAccount\NTUSER.DAT",
        @"C:\Users\WDAGUtilityAccount\ntuser.dat",
        @"C:\Users\WDAGUtilityAccount\AppData\Local\Microsoft\Windows\UsrClass.dat",
    ];

    private static readonly string[] NoiseSuffixes = [".etl", ".evtx", ".regtrans-ms", ".blf", ".LOG1", ".LOG2"];

    /// <summary>Kinds of file that can run code, shown first in the report.</summary>
    private static readonly HashSet<string> RunnableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".sys", ".scr", ".com", ".cpl", ".ocx", ".msi", ".msp", ".bat", ".cmd", ".ps1", ".psm1",
        ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".hta", ".lnk", ".pif", ".jar", ".py", ".reg", ".inf", ".appx", ".msix",
    };

    private readonly string[] _ignored = [.. NoisePrefixes, .. extraIgnoredPrefixes ?? []];
    private readonly Dictionary<string, FileRecord> _records = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();

    public bool Truncated { get; private set; }

    /// <summary>How many times Windows said it had more changes than the watcher could keep up with.</summary>
    public int MissedBatches { get; private set; }

    public static bool IsRunnable(string path) => RunnableExtensions.Contains(System.IO.Path.GetExtension(path.Replace('\\', '/')));

    public bool IsNoise(string path) =>
        _ignored.Any(p => path.StartsWith(p, StringComparison.OrdinalIgnoreCase))
        || NoiseSuffixes.Any(s => path.EndsWith(s, StringComparison.OrdinalIgnoreCase));

    public void Overflowed()
    {
        lock (_lock)
        {
            MissedBatches++;
        }
    }

    public void Add(FileEventKind kind, string path, DateTimeOffset at, string? oldPath = null)
    {
        lock (_lock)
        {
            if (kind == FileEventKind.Renamed)
            {
                Rename(oldPath, path, at);
                return;
            }

            if (IsNoise(path))
            {
                return;
            }

            if (!_records.TryGetValue(path, out var record))
            {
                if (_records.Count >= maxRecords)
                {
                    Truncated = true;
                    return;
                }

                _records[path] = new FileRecord
                {
                    Path = path,
                    FirstSeen = at,
                    LastSeen = at,
                    Outcome = kind switch
                    {
                        FileEventKind.Created => FileOutcome.Created,
                        FileEventKind.Deleted => FileOutcome.Deleted,
                        _ => FileOutcome.Changed,
                    },
                };
                return;
            }

            record.LastSeen = at;
            record.Outcome = (record.Outcome, kind) switch
            {
                (FileOutcome.Created, FileEventKind.Deleted) => FileOutcome.CreatedThenDeleted,
                (FileOutcome.CreatedThenDeleted, FileEventKind.Created) => FileOutcome.Created,
                (FileOutcome.CreatedThenDeleted, FileEventKind.Changed) => FileOutcome.Created,
                (FileOutcome.Deleted, FileEventKind.Created) => FileOutcome.Changed, // replaced
                (FileOutcome.Changed, FileEventKind.Deleted) => FileOutcome.Deleted,
                (var same, _) => same,
            };
        }
    }

    private void Rename(string? oldPath, string newPath, DateTimeOffset at)
    {
        FileRecord? old = null;
        if (oldPath is not null && _records.TryGetValue(oldPath, out old))
        {
            _records.Remove(oldPath);
        }

        var createdDuringRun = old is { Outcome: FileOutcome.Created };
        if (oldPath is not null && !createdDuringRun && !IsNoise(oldPath))
        {
            // Something that existed before the run moved away: from the old path's point of view it's gone.
            Add(FileEventKind.Deleted, oldPath, at);
        }

        if (IsNoise(newPath))
        {
            return;
        }

        Add(FileEventKind.Created, newPath, at);
        if (_records.TryGetValue(newPath, out var moved))
        {
            moved.RenamedFrom = oldPath is not null && !IsNoise(oldPath) ? old?.RenamedFrom ?? oldPath : null;
        }
    }

    /// <summary>Every path, runnable files first, then by path.</summary>
    public IReadOnlyList<FileRecord> Records()
    {
        lock (_lock)
        {
            return _records.Values
                .OrderBy(r => IsRunnable(r.Path) ? 0 : 1)
                .ThenBy(r => r.Path, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }
}
