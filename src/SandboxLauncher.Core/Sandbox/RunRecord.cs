namespace SandboxLauncher.Core.Sandbox;

/// <summary>
/// What the host knows for certain about one run. Kept apart from the sandbox's report, because the report
/// comes from inside the sandbox and can't be fully trusted.
/// </summary>
public sealed class RunRecord
{
    public required string RunId { get; init; }
    public required string FilePath { get; init; }
    public required string FileName { get; init; }
    public long FileSize { get; init; }

    /// <summary>SHA-256 of the file, worked out on your PC before the sandbox started.</summary>
    public string Sha256 { get; init; } = "";

    public required DateTimeOffset StartedAt { get; init; }
    public WsbOptions Options { get; init; } = WsbOptions.Cautious;
    public bool SharedWholeFolder { get; init; }
    public string Arguments { get; init; } = "";

    /// <summary>When the report arrived from the sandbox, if it did.</summary>
    public DateTimeOffset? ReportReceivedAt { get; set; }

    /// <summary>Why there's no report, when there isn't one.</summary>
    public string? Outcome { get; set; }
}
