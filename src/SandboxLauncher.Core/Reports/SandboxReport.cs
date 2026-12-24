using SandboxLauncher.Core.Agent;
using SandboxLauncher.Core.Tracking;

namespace SandboxLauncher.Core.Reports;

public enum FinishReason
{
    /// <summary>The user pressed Done in the sandbox.</summary>
    UserPressedDone,

    /// <summary>Everything the file started closed and stayed quiet.</summary>
    EverythingClosed,

    /// <summary>Windows couldn't open the file.</summary>
    DidNotStart,
}

/// <summary>One system change, ready to show.</summary>
public sealed class ReportChange
{
    public required ItemCategory Category { get; init; }
    public required ChangeKind Kind { get; init; }
    public required string Name { get; init; }
    public string Key { get; init; } = "";
    public List<ReportDetail> Details { get; init; } = [];
}

public sealed record ReportDetail(string Name, string Value);

/// <summary>
/// What the helper saw inside the sandbox. Written there as report.json; the host reads it with
/// <see cref="ReportJson.ReadUntrusted"/>, because anything inside the sandbox could have changed it.
/// </summary>
public sealed class SandboxReport
{
    public int FormatVersion { get; init; } = 1;
    public string RunId { get; init; } = "";
    public string FileName { get; init; } = "";
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset FinishedAt { get; init; }
    public FinishReason HowItFinished { get; init; }

    /// <summary>Why Windows couldn't open the file, when it couldn't.</summary>
    public string? StartError { get; init; }

    public bool HelperWasAdministrator { get; init; }
    public bool NetworkingEnabled { get; init; }

    public List<ReportChange> Changes { get; init; } = [];
    public List<ItemCategory> NotCompared { get; init; } = [];
    public List<string> Warnings { get; init; } = [];
    public List<ProcessRecord> Processes { get; init; } = [];
    public bool ProcessesTruncated { get; init; }
    public List<NetworkRecord> Network { get; init; } = [];
    public bool NetworkTruncated { get; init; }

    /// <summary>How network activity was watched, in plain words, so the report can say what might be missing.</summary>
    public List<string> NetworkNotes { get; init; } = [];
    public List<FileRecord> Files { get; init; } = [];
    public bool FilesTruncated { get; init; }
    public int FileBatchesMissed { get; init; }

    /// <summary>Things the helper couldn't read or do.</summary>
    public List<string> Problems { get; init; } = [];
}

/// <summary>Builds the report from the helper's logs and the before/after comparison.</summary>
public static class ReportBuilder
{
    public static List<ReportChange> FromDiff(SnapshotDiff diff) =>
        diff.Changes.Select(c => new ReportChange
        {
            Category = c.Category,
            Kind = c.Kind,
            Name = c.DisplayName,
            Key = c.Key,
            Details = ChangeText.Details(c).Select(d => new ReportDetail(d.Name, d.Value)).ToList(),
        }).ToList();

    /// <summary>Plain-English problems from both snapshots, without repeats.</summary>
    public static List<string> Problems(Snapshot before, Snapshot after) =>
        before.Problems.Concat(after.Problems)
            .Select(p => $"{ItemCategoryNames.Plural(p.Category)}: {p.Message}")
            .Distinct(StringComparer.Ordinal)
            .ToList();
}
