using SandboxLauncher.Core.Agent;
using SandboxLauncher.Core.Tracking;

namespace SandboxLauncher.Core.Reports;

public enum HighlightLevel { Good, Notable, Warning }

public sealed record Highlight(HighlightLevel Level, string Text);

/// <summary>
/// The few things worth reading first, worked out on your PC from the report. These describe behaviour; they
/// aren't a virus verdict either way.
/// </summary>
public static class Highlights
{
    /// <summary>Windows tools that scripts and droppers lean on.</summary>
    private static readonly HashSet<string> ScriptTools = new(StringComparer.OrdinalIgnoreCase)
    {
        "powershell.exe", "pwsh.exe", "cmd.exe", "wscript.exe", "cscript.exe", "mshta.exe", "rundll32.exe", "regsvr32.exe",
        "schtasks.exe", "reg.exe", "bitsadmin.exe", "certutil.exe", "wmic.exe", "sc.exe", "netsh.exe", "vssadmin.exe",
        "bcdedit.exe", "wevtutil.exe", "curl.exe", "msbuild.exe", "installutil.exe", "forfiles.exe", "attrib.exe", "icacls.exe",
        "takeown.exe", "net.exe", "net1.exe",
    };

    public static IReadOnlyList<Highlight> For(SandboxReport report)
    {
        var list = new List<Highlight>();

        if (report.HowItFinished == FinishReason.DidNotStart)
        {
            list.Add(new(HighlightLevel.Notable, $"Windows couldn't open the file in the sandbox{(report.StartError is { Length: > 0 } e ? $": {e}" : "")}."));
        }

        int Added(ItemCategory c) => report.Changes.Count(x => x.Category == c && x.Kind == ChangeKind.Added);
        int Any(ItemCategory c) => report.Changes.Count(x => x.Category == c);

        Add(list, HighlightLevel.Warning, Added(ItemCategory.StartupEntry), "startup entry", "startup entries", "so it would run every time you sign in");
        Add(list, HighlightLevel.Warning, Added(ItemCategory.Service), "service", "services", "which can run in the background without you signing in");
        Add(list, HighlightLevel.Warning, Added(ItemCategory.Driver), "driver", "drivers", "which run inside Windows itself");
        Add(list, HighlightLevel.Warning, Added(ItemCategory.ScheduledTask), "scheduled task", "scheduled tasks", "which can start it later on a timer or at sign-in");
        Add(list, HighlightLevel.Warning, Added(ItemCategory.BrowserExtension), "browser extension", "browser extensions", "which can see the pages you visit");
        Add(list, HighlightLevel.Notable, Added(ItemCategory.ShellExtension), "right-click or Explorer add-on", "right-click or Explorer add-ons", "which load into File Explorer");
        Add(list, HighlightLevel.Notable, Added(ItemCategory.FirewallRule), "firewall rule", "firewall rules", "which let programs through the firewall");
        Add(list, HighlightLevel.Notable, Added(ItemCategory.InstalledProgram), "installed program", "installed programs", "listed in Settings > Apps");

        var env = Any(ItemCategory.EnvironmentVariable);
        if (env > 0)
        {
            list.Add(new(HighlightLevel.Notable, $"Changed {env} environment {(env == 1 ? "variable or PATH entry" : "variables or PATH entries")}."));
        }

        var sensitive = report.Changes
            .Where(c => c.Category == ItemCategory.RegistryArea)
            .Select(c => c.Details.FirstOrDefault(d => d.Name == RegistryAreas.AreaProperty)?.Value)
            .OfType<string>()
            .Where(RegistryAreas.IsSensitive)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (sensitive.Count > 0)
        {
            list.Add(new(HighlightLevel.Warning, $"Changed registry areas that programs use to hook into Windows: {Join(sensitive, 5)}."));
        }

        var hosts = report.Files.FirstOrDefault(f => f.Path.EndsWith(@"\drivers\etc\hosts", StringComparison.OrdinalIgnoreCase) && f.Outcome != FileOutcome.Deleted);
        if (hosts is not null)
        {
            list.Add(new(HighlightLevel.Warning, "Changed the hosts file, which decides where some web addresses go."));
        }

        var runnable = report.Files.Where(f => f.Outcome is FileOutcome.Created or FileOutcome.Changed or FileOutcome.CreatedThenDeleted && FileActivityLog.IsRunnable(f.Path)).ToList();
        var droppedInTemp = runnable.Where(f => f.Path.Contains(@"\Temp\", StringComparison.OrdinalIgnoreCase)
            || f.Path.Contains(@"\AppData\", StringComparison.OrdinalIgnoreCase) || f.Path.Contains(@"\ProgramData\", StringComparison.OrdinalIgnoreCase)).ToList();
        if (droppedInTemp.Count > 0)
        {
            list.Add(new(HighlightLevel.Notable, $"Wrote {Count(droppedInTemp.Count, "program or script file", "program or script files")} into AppData, ProgramData or Temp folders, for example {WindowsName(droppedInTemp[0].Path)}."));
        }

        var tools = report.Processes.Where(p => ScriptTools.Contains(p.Name)).Select(p => p.Name.ToLowerInvariant()).Distinct().Order().ToList();
        if (tools.Count > 0)
        {
            list.Add(new(HighlightLevel.Notable, $"Ran Windows tools that scripts often use: {Join(tools, 6)}."));
        }

        var targets = report.Network.Where(n => n.Kind is NetworkKind.NameLookup or NetworkKind.Connection or NetworkKind.UdpSend)
            .Select(n => n.Target).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (targets.Count > 0)
        {
            var how = report.NetworkingEnabled ? "Reached out to" : "Tried to reach (networking was off, so it couldn't)";
            list.Add(new(HighlightLevel.Notable, $"{how} {Count(targets.Count, "place", "places")}: {Join(targets, 5)}."));
        }

        var listening = report.Network.Where(n => n.Kind == NetworkKind.Listening).Select(n => n.Port).Distinct().Order().ToList();
        if (listening.Count > 0)
        {
            list.Add(new(HighlightLevel.Notable, $"Opened {Count(listening.Count, "port", "ports")} for incoming connections: {Join(listening.Select(p => p.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList(), 5)}."));
        }

        if (!list.Any(h => h.Level == HighlightLevel.Warning) && report.HowItFinished != FinishReason.DidNotStart)
        {
            list.Insert(0, new(HighlightLevel.Good, "Nothing was added that would start by itself later (no startup entries, services, drivers or scheduled tasks)."));
        }

        return list;
    }

    private static void Add(List<Highlight> list, HighlightLevel level, int count, string one, string many, string why)
    {
        if (count > 0)
        {
            list.Add(new(level, $"Added {Count(count, one, many)}, {why}."));
        }
    }

    private static string Count(int n, string one, string many) => n == 1 ? $"1 {one}" : $"{n} {many}";

    private static string Join(IReadOnlyList<string> items, int max) =>
        items.Count <= max ? string.Join(", ", items) : string.Join(", ", items.Take(max)) + $" and {items.Count - max} more";

    private static string WindowsName(string path) => Sandbox.WindowsPaths.FileName(path);
}
