namespace SandboxLauncher.Core.Sandbox;

/// <summary>
/// What the helper inside the sandbox should do. The host writes it as job.json into a folder the sandbox
/// can only read.
/// </summary>
public sealed class SandboxJob
{
    public int FormatVersion { get; init; } = 1;
    public required string RunId { get; init; }

    /// <summary>The file's name, as it was on your PC.</summary>
    public required string FileName { get; init; }

    /// <summary>Where the file is inside the sandbox (in a read-only folder).</summary>
    public required string SandboxFilePath { get; init; }

    /// <summary>Copy the file to the sandbox's Downloads folder and run it from there, like a fresh download.</summary>
    public bool CopyToDownloads { get; init; } = true;

    /// <summary>Optional command-line arguments for the file.</summary>
    public string Arguments { get; init; } = "";

    /// <summary>Finish on its own once everything the file started has closed.</summary>
    public bool AutoFinish { get; init; } = true;

    public int QuietSecondsBeforeFinish { get; init; } = 15;

    /// <summary>Where the helper writes its report (the only folder the sandbox can write to on your PC).</summary>
    public required string SandboxOutputFolder { get; init; }

    public bool NetworkingEnabled { get; init; }
}
