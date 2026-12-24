namespace SandboxLauncher.Core.Sandbox;

/// <summary>Folders on your PC that one sandbox run uses.</summary>
public sealed record RunFolders(string Run, string Job, string Input, string Output)
{
    public static RunFolders For(string runsRoot, string runId)
    {
        var run = WindowsPaths.Combine(runsRoot, runId);
        return new RunFolders(run, WindowsPaths.Combine(run, "job"), WindowsPaths.Combine(run, "input"), WindowsPaths.Combine(run, "out"));
    }
}

/// <summary>What the user asked for when launching one file.</summary>
public sealed record LaunchRequest
{
    public required string FilePath { get; init; }
    public WsbOptions Options { get; init; } = WsbOptions.Cautious;

    /// <summary>
    /// Show the file's whole folder to the sandbox (read-only) instead of a copy of just the file. Needed by
    /// installers that come with files next to them; it also lets the sandbox read everything else in that folder.
    /// </summary>
    public bool ShareWholeFolder { get; init; }

    public bool CopyToDownloads { get; init; } = true;
    public string Arguments { get; init; } = "";
    public bool AutoFinish { get; init; } = true;
    public int QuietSecondsBeforeFinish { get; init; } = 15;
}

/// <summary>Where the helper is and how to start it.</summary>
/// <param name="AgentFolder">Host folder holding the helper exe (the app copies itself there).</param>
/// <param name="AgentExeName">The exe's file name.</param>
/// <param name="DotnetRoot">
/// The host's .NET install folder when the app needs a .NET runtime (the small build), or null when the app
/// carries its own (the standalone build). The sandbox has no .NET, so the host's is shown read-only.
/// </param>
public sealed record AgentLocation(string AgentFolder, string AgentExeName, string? DotnetRoot);

/// <summary>A fully worked-out sandbox run: the .wsb contents and the job for the helper.</summary>
public sealed record SandboxPlan(string RunId, RunFolders Folders, WsbConfig Config, SandboxJob Job, string HostFileToCopy, string? CopyAs);

/// <summary>Turns a launch request into the .wsb file and job. Pure, so it's tested without Windows.</summary>
public static class SandboxPlanner
{
    public const string SandboxRoot = @"C:\SandboxLauncher";
    public const string SandboxAgent = SandboxRoot + @"\app";
    public const string SandboxJobFolder = SandboxRoot + @"\job";
    public const string SandboxInput = SandboxRoot + @"\input";
    public const string SandboxOutput = SandboxRoot + @"\out";
    public const string SandboxDotnet = SandboxRoot + @"\dotnet";
    public const string JobFileName = "job.json";
    public const string AgentSwitch = "--agent";

    public static SandboxPlan Plan(string runId, string runsRoot, LaunchRequest request, AgentLocation agent)
    {
        if (!WindowsPaths.IsFullyQualified(request.FilePath))
        {
            throw new ArgumentException("Pick a file by its full path.", nameof(request));
        }

        var fileName = WindowsPaths.FileName(request.FilePath);
        if (!WindowsPaths.IsPlainFileName(fileName))
        {
            throw new ArgumentException($"'{fileName}' isn't a file name Windows Sandbox can use.", nameof(request));
        }

        if (request.Arguments.IndexOfAny(['\r', '\n']) >= 0)
        {
            throw new ArgumentException("Arguments must be on one line.", nameof(request));
        }

        var folders = RunFolders.For(runsRoot, runId);
        var mapped = new List<MappedFolder>
        {
            new(agent.AgentFolder, SandboxAgent, ReadOnly: true),
            new(folders.Job, SandboxJobFolder, ReadOnly: true),
            new(request.ShareWholeFolder ? WindowsPaths.Folder(request.FilePath) : folders.Input, SandboxInput, ReadOnly: true),
            new(folders.Output, SandboxOutput, ReadOnly: false),
        };
        if (agent.DotnetRoot is not null)
        {
            mapped.Add(new MappedFolder(agent.DotnetRoot, SandboxDotnet, ReadOnly: true));
        }

        var job = new SandboxJob
        {
            RunId = runId,
            FileName = fileName,
            SandboxFilePath = WindowsPaths.Combine(SandboxInput, fileName),
            CopyToDownloads = request.CopyToDownloads,
            Arguments = request.Arguments.Trim(),
            AutoFinish = request.AutoFinish,
            QuietSecondsBeforeFinish = Math.Clamp(request.QuietSecondsBeforeFinish, 5, 600),
            SandboxOutputFolder = SandboxOutput,
            NetworkingEnabled = request.Options.Networking,
        };

        var config = new WsbConfig(request.Options, mapped, LogonCommand(agent));
        return new SandboxPlan(runId, folders, config, job, request.FilePath, request.ShareWholeFolder ? null : fileName);
    }

    /// <summary>The command the sandbox runs once it has signed in.</summary>
    public static string LogonCommand(AgentLocation agent)
    {
        var exe = WindowsPaths.Quote(WindowsPaths.Combine(SandboxAgent, agent.AgentExeName));
        var job = WindowsPaths.Quote(WindowsPaths.Combine(SandboxJobFolder, JobFileName));
        if (agent.DotnetRoot is null)
        {
            return $"{exe} {AgentSwitch} {job}";
        }

        // The small build looks for .NET through DOTNET_ROOT; point it at the read-only copy of the host's.
        return $"cmd.exe /c set \"DOTNET_ROOT={SandboxDotnet}\" && set \"DOTNET_ROOT_X64={SandboxDotnet}\" && start \"\" {exe} {AgentSwitch} {job}";
    }

    /// <summary>A run id that sorts by time: yyyyMMdd-HHmmss plus a short random part.</summary>
    public static string NewRunId(DateTimeOffset now, Random? random = null)
    {
        var r = random ?? Random.Shared;
        const string letters = "abcdefghijkmnpqrstuvwxyz23456789";
        var suffix = new string(Enumerable.Range(0, 5).Select(_ => letters[r.Next(letters.Length)]).ToArray());
        return now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + "-" + suffix;
    }

    /// <summary>
    /// The .NET install folder from the runtime folder this process uses, or null when the app carries its own
    /// runtime. A shared runtime lives at &lt;root&gt;\shared\Microsoft.NETCore.App\&lt;version&gt;\.
    /// </summary>
    public static string? DotnetRootFromRuntimeDirectory(string runtimeDirectory)
    {
        var parts = WindowsPaths.Normalize(runtimeDirectory).Split('\\');
        var n = parts.Length;
        if (n >= 4 && parts[n - 3].Equals("shared", StringComparison.OrdinalIgnoreCase)
            && parts[n - 2].Equals("Microsoft.NETCore.App", StringComparison.OrdinalIgnoreCase))
        {
            var root = string.Join('\\', parts[..(n - 3)]);
            return root.Length == 2 && root[1] == ':' ? root + "\\" : root;
        }

        return null;
    }
}
