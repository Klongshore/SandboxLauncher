namespace SandboxLauncher.Core.Sandbox;

/// <summary>How far the helper inside the sandbox has got.</summary>
public enum AgentPhase
{
    Unknown,
    Starting,
    TakingBeforeSnapshot,
    Watching,
    TakingAfterSnapshot,
    ReportWritten,
    Failed,
}

/// <summary>
/// The helper writes its phase as one word into status.txt in the output folder so the host can show progress.
/// The host reads at most a few bytes and accepts only known words, since the sandbox can write anything there.
/// </summary>
public static class AgentStatus
{
    public const string FileName = "status.txt";
    public const int MaxBytes = 64;

    public static string Write(AgentPhase phase) => phase.ToString();

    public static AgentPhase Parse(string? text)
    {
        var word = (text ?? "").Trim();
        return word.Length <= MaxBytes && word.All(char.IsAsciiLetter) && Enum.TryParse<AgentPhase>(word, ignoreCase: false, out var phase)
               && Enum.IsDefined(phase) && !int.TryParse(word, out _)
            ? phase
            : AgentPhase.Unknown;
    }

    public static string Describe(AgentPhase phase) => phase switch
    {
        AgentPhase.Starting => "The sandbox is starting.",
        AgentPhase.TakingBeforeSnapshot => "Recording the sandbox before opening the file…",
        AgentPhase.Watching => "The file is open in the sandbox. Use it there, then press Done in the sandbox's Sandbox Launcher window.",
        AgentPhase.TakingAfterSnapshot => "Recording what changed…",
        AgentPhase.ReportWritten => "The report is ready.",
        AgentPhase.Failed => "The helper in the sandbox ran into a problem.",
        _ => "Waiting for Windows Sandbox to start…",
    };
}
