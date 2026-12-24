using System.Globalization;
using System.Net;
using System.Text;
using SandboxLauncher.Core.Agent;
using SandboxLauncher.Core.Sandbox;
using SandboxLauncher.Core.Tracking;

namespace SandboxLauncher.Core.Reports;

/// <summary>Turns a run and its report into a web page or Markdown. Everything from the sandbox is encoded.</summary>
public static class ReportRenderer
{
    /// <summary>Most file rows shown; the rest are counted.</summary>
    public const int MaxFileRows = 500;

    public static string Time(DateTimeOffset at, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(at, zone).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    public static string Size(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} bytes",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} KB",
        < 1024L * 1024 * 1024 => $"{bytes / (1024.0 * 1024):0.#} MB",
        _ => $"{bytes / (1024.0 * 1024 * 1024):0.##} GB",
    };

    public static string OptionsLine(WsbOptions o)
    {
        string OnOff(bool b) => b ? "on" : "off";
        return $"Networking {OnOff(o.Networking)}, graphics card {OnOff(o.VirtualGpu)}, clipboard {OnOff(o.Clipboard)}, " +
               $"microphone {OnOff(o.Microphone)}, camera {OnOff(o.Camera)}, printers {OnOff(o.Printers)}, protected mode {OnOff(o.ProtectedClient)}";
    }

    public static string FinishText(SandboxReport report) => report.HowItFinished switch
    {
        FinishReason.EverythingClosed => "Finished by itself after everything the file started had closed.",
        FinishReason.DidNotStart => "Windows couldn't open the file.",
        _ => "You pressed Done in the sandbox.",
    };

    public static string OutcomeText(FileOutcome outcome) => outcome switch
    {
        FileOutcome.Created => "Created",
        FileOutcome.Changed => "Changed",
        FileOutcome.Deleted => "Deleted",
        _ => "Created, then deleted",
    };

    public static string NetworkKindText(NetworkKind kind) => kind switch
    {
        NetworkKind.NameLookup => "Looked up",
        NetworkKind.Connection => "Connected to",
        NetworkKind.UdpSend => "Sent data to",
        _ => "Listened on",
    };

    public static string ResultText(NetworkRecord n) => n.Succeeded switch
    {
        true => n.Kind == NetworkKind.NameLookup ? "Answered" : "Connected",
        false => "Failed",
        _ => "",
    };

    private static string Target(NetworkRecord n) =>
        n.Kind == NetworkKind.Listening ? $"port {n.Port}" : n.Port > 0 ? $"{n.Target} port {n.Port}" : n.Target;

    // ---------------------------------------------------------------- HTML

    public static string ToHtml(RunRecord run, SandboxReport? report, TimeZoneInfo zone)
    {
        var h = new StringBuilder();
        var title = $"What \"{run.FileName}\" did in Windows Sandbox";
        h.AppendLine("<!DOCTYPE html>");
        h.AppendLine("<html lang=\"en\"><head><meta charset=\"utf-8\"><meta http-equiv=\"X-UA-Compatible\" content=\"IE=edge\">");
        h.AppendLine($"<title>{E(title)}</title>");
        h.AppendLine("""
            <style>
            body{font-family:"Segoe UI",Arial,sans-serif;margin:1.5rem auto;max-width:72rem;padding:0 1rem;color:#1f2328;background:#fff;font-size:14px}
            h1{font-size:1.5rem;margin-bottom:.25rem}h2{font-size:1.15rem;margin-top:1.75rem;border-bottom:1px solid #d0d7de;padding-bottom:.3rem}
            table{border-collapse:collapse;width:100%;font-size:13px}th,td{text-align:left;vertical-align:top;padding:4px 8px;border-bottom:1px solid #eaeef2}
            th{background:#f6f8fa}td.k{white-space:nowrap;font-weight:600}.Added,.Created{color:#1a7f37}.Removed,.Deleted{color:#cf222e}.Changed{color:#9a6700}
            .meta{color:#59636e}.mono{font-family:Consolas,monospace;word-break:break-all}
            ul.hl{list-style:none;padding:0}ul.hl li{padding:6px 10px;margin:4px 0;border-radius:6px;border:1px solid #d0d7de}
            li.Warning{background:#ffebe9;border-color:#ff8182}li.Notable{background:#fff8c5;border-color:#d4a72c}li.Good{background:#dafbe1;border-color:#4ac26b}
            .note{background:#f6f8fa;border:1px solid #d0d7de;padding:6px 10px;border-radius:6px}
            .tag{font-size:11px;padding:1px 6px;border-radius:10px;background:#ddf4ff;color:#0550ae;white-space:nowrap}
            </style></head><body>
            """);
        h.AppendLine($"<h1>{E(title)}</h1>");
        h.AppendLine("<table class=\"meta\" style=\"width:auto\">");
        Row(h, "File", E(run.FilePath));
        Row(h, "Size", E(Size(run.FileSize)));
        Row(h, "SHA-256", $"<span class=\"mono\">{E(run.Sha256)}</span>");
        Row(h, "Opened", E(Time(run.StartedAt, zone)));
        Row(h, "Sandbox", E(OptionsLine(run.Options)));
        if (run.SharedWholeFolder)
        {
            Row(h, "Shared", "The file's whole folder was shown to the sandbox, read-only.");
        }

        if (run.Arguments.Length > 0)
        {
            Row(h, "Arguments", $"<span class=\"mono\">{E(run.Arguments)}</span>");
        }

        if (report is not null)
        {
            Row(h, "Watched", E($"{Time(report.StartedAt, zone)} to {Time(report.FinishedAt, zone)}. {FinishText(report)}"));
        }

        h.AppendLine("</table>");

        if (report is null)
        {
            h.AppendLine($"<p class=\"note\">No report came back from the sandbox. {E(run.Outcome ?? "")}</p>");
            h.AppendLine(Footer);
            return h.ToString();
        }

        h.AppendLine("<h2>Worth knowing first</h2><ul class=\"hl\">");
        foreach (var item in Highlights.For(report))
        {
            h.AppendLine($"<li class=\"{item.Level}\">{E(item.Text)}</li>");
        }

        h.AppendLine("</ul>");
        h.AppendLine("<p class=\"meta\">This describes what the file did. It isn't a virus scan: a harmless installer and harmful software can do the same things, and some software behaves differently when it notices a sandbox.</p>");

        // Programs
        h.AppendLine($"<h2>Programs that ran ({report.Processes.Count})</h2>");
        if (report.Processes.Count == 0)
        {
            h.AppendLine("<p>No new programs were seen.</p>");
        }
        else
        {
            h.AppendLine("<table><tr><th>Program</th><th>Started by</th><th>Command line</th><th>Seen</th></tr>");
            foreach (var p in report.Processes.OrderByDescending(p => p.StartedByFile).ThenBy(p => p.FirstSeen))
            {
                var tag = p.StartedByFile ? " <span class=\"tag\">from the file</span>" : "";
                var seen = Time(p.FirstSeen, zone) + (p.Ended is { } end ? $" to {Time(end, zone)}" : ", still running");
                h.AppendLine($"<tr><td><b>{E(p.Name)}</b>{tag}<br><span class=\"meta mono\">{E(p.Path ?? "")}</span></td><td>{E(p.ParentName ?? "")}</td><td class=\"mono\">{E(p.CommandLine ?? "")}</td><td>{E(seen)}</td></tr>");
            }

            h.AppendLine("</table>");
            if (report.ProcessesTruncated)
            {
                h.AppendLine("<p class=\"meta\">More programs ran than the report keeps; the list stops early.</p>");
            }
        }

        // Network
        h.AppendLine($"<h2>Network ({report.Network.Count})</h2>");
        foreach (var note in report.NetworkNotes)
        {
            h.AppendLine($"<p class=\"meta\">{E(note)}</p>");
        }

        if (report.Network.Count == 0)
        {
            h.AppendLine("<p>No network activity was seen.</p>");
        }
        else
        {
            h.AppendLine("<table><tr><th>What</th><th>Where</th><th>Program</th><th>Times</th><th>Result</th><th>First seen</th></tr>");
            foreach (var n in report.Network)
            {
                h.AppendLine($"<tr><td class=\"k\">{E(NetworkKindText(n.Kind))}</td><td class=\"mono\">{E(Target(n))}</td><td>{E(n.ProcessName)}</td><td>{n.Count}</td><td>{E(ResultText(n))}</td><td>{E(Time(n.FirstSeen, zone))}</td></tr>");
            }

            h.AppendLine("</table>");
        }

        // System changes
        h.AppendLine($"<h2>System changes ({report.Changes.Count})</h2>");
        foreach (var warning in report.Warnings)
        {
            h.AppendLine($"<p class=\"note\">{E(warning)}</p>");
        }

        if (report.Changes.Count == 0)
        {
            h.AppendLine("<p>No changes were found in the places checked.</p>");
        }

        foreach (var group in report.Changes.GroupBy(c => c.Category).OrderBy(g => g.Key))
        {
            h.AppendLine($"<h3>{E(ItemCategoryNames.Plural(group.Key))} ({group.Count()})</h3>");
            h.AppendLine("<table><tr><th>Change</th><th>Name</th><th>Details</th></tr>");
            foreach (var c in group)
            {
                var kind = ChangeText.Kind(c.Kind);
                var details = string.Join("<br>", c.Details.Select(d => $"<span class=\"meta\">{E(d.Name)}:</span> {E(d.Value)}"));
                h.AppendLine($"<tr><td class=\"k {kind}\">{kind}</td><td>{E(c.Name)}</td><td class=\"mono\">{details}</td></tr>");
            }

            h.AppendLine("</table>");
        }

        // Files
        h.AppendLine($"<h2>Files ({report.Files.Count})</h2>");
        h.AppendLine("<p class=\"meta\">Programs and scripts are listed first. Windows' own background files are left out.</p>");
        if (report.FileBatchesMissed > 0)
        {
            h.AppendLine($"<p class=\"note\">Windows reported more file changes than could be followed {report.FileBatchesMissed} time(s), so some files may be missing.</p>");
        }

        if (report.Files.Count > 0)
        {
            h.AppendLine("<table><tr><th>What</th><th>Path</th><th>When</th></tr>");
            foreach (var f in report.Files.Take(MaxFileRows))
            {
                var outcome = OutcomeText(f.Outcome);
                var cls = f.Outcome == FileOutcome.CreatedThenDeleted ? "Changed" : outcome;
                var moved = f.RenamedFrom is { } from ? $"<br><span class=\"meta\">moved from {E(from)}</span>" : "";
                var runnable = FileActivityLog.IsRunnable(f.Path) ? " <span class=\"tag\">program or script</span>" : "";
                h.AppendLine($"<tr><td class=\"k {cls}\">{E(outcome)}</td><td class=\"mono\">{E(f.Path)}{runnable}{moved}</td><td>{E(Time(f.FirstSeen, zone))}</td></tr>");
            }

            h.AppendLine("</table>");
            if (report.Files.Count > MaxFileRows)
            {
                h.AppendLine($"<p class=\"meta\">{report.Files.Count - MaxFileRows} more files aren't shown here. Export as Markdown to see them all.</p>");
            }
        }

        if (report.FilesTruncated)
        {
            h.AppendLine("<p class=\"meta\">More files changed than the report keeps; the list stops early.</p>");
        }

        if (report.Problems.Count > 0 || report.NotCompared.Count > 0)
        {
            h.AppendLine("<h2>What couldn't be checked</h2><ul>");
            foreach (var c in report.NotCompared)
            {
                h.AppendLine($"<li>{E(ItemCategoryNames.Plural(c))} weren't compared.</li>");
            }

            foreach (var p in report.Problems)
            {
                h.AppendLine($"<li>{E(p)}</li>");
            }

            h.AppendLine("</ul>");
        }

        h.AppendLine(Footer);
        return h.ToString();
    }

    private const string Footer = "<p class=\"meta\">Made by Sandbox Launcher. Times are 24-hour, in your PC's time zone. Nothing from inside the sandbox was copied to your PC except this report.</p></body></html>";

    private static void Row(StringBuilder h, string name, string valueHtml) =>
        h.AppendLine($"<tr><td style=\"padding-right:1rem\"><b>{E(name)}</b></td><td>{valueHtml}</td></tr>");

    private static string E(string text) => WebUtility.HtmlEncode(text);

    // ---------------------------------------------------------------- Markdown

    public static string ToMarkdown(RunRecord run, SandboxReport? report, TimeZoneInfo zone)
    {
        var md = new StringBuilder();
        md.AppendLine($"# What \"{M(run.FileName)}\" did in Windows Sandbox");
        md.AppendLine();
        md.AppendLine($"- **File:** {M(run.FilePath)}");
        md.AppendLine($"- **Size:** {Size(run.FileSize)}");
        md.AppendLine($"- **SHA-256:** `{run.Sha256}`");
        md.AppendLine($"- **Opened:** {Time(run.StartedAt, zone)}");
        md.AppendLine($"- **Sandbox:** {OptionsLine(run.Options)}");
        if (run.SharedWholeFolder)
        {
            md.AppendLine("- **Shared:** the file's whole folder, read-only");
        }

        if (run.Arguments.Length > 0)
        {
            md.AppendLine($"- **Arguments:** {M(run.Arguments)}");
        }

        if (report is null)
        {
            md.AppendLine();
            md.AppendLine($"No report came back from the sandbox. {M(run.Outcome ?? "")}");
            return md.ToString();
        }

        md.AppendLine($"- **Watched:** {Time(report.StartedAt, zone)} to {Time(report.FinishedAt, zone)}. {FinishText(report)}");
        md.AppendLine();
        md.AppendLine("## Worth knowing first");
        md.AppendLine();
        foreach (var item in Highlights.For(report))
        {
            var mark = item.Level switch { HighlightLevel.Warning => "**Warning:** ", HighlightLevel.Good => "", _ => "" };
            md.AppendLine($"- {mark}{M(item.Text)}");
        }

        md.AppendLine();
        md.AppendLine("This describes what the file did. It isn't a virus scan.");
        md.AppendLine();

        md.AppendLine($"## Programs that ran ({report.Processes.Count})");
        md.AppendLine();
        if (report.Processes.Count > 0)
        {
            md.AppendLine("| Program | From the file | Started by | Command line | Seen |");
            md.AppendLine("| --- | --- | --- | --- | --- |");
            foreach (var p in report.Processes.OrderByDescending(p => p.StartedByFile).ThenBy(p => p.FirstSeen))
            {
                md.AppendLine($"| {M(p.Name)} | {(p.StartedByFile ? "Yes" : "No")} | {M(p.ParentName ?? "")} | {M(p.CommandLine ?? p.Path ?? "")} | {Time(p.FirstSeen, zone)} |");
            }

            md.AppendLine();
        }

        md.AppendLine($"## Network ({report.Network.Count})");
        md.AppendLine();
        foreach (var note in report.NetworkNotes)
        {
            md.AppendLine($"> {M(note)}");
            md.AppendLine();
        }

        if (report.Network.Count > 0)
        {
            md.AppendLine("| What | Where | Program | Times | Result | First seen |");
            md.AppendLine("| --- | --- | --- | --- | --- | --- |");
            foreach (var n in report.Network)
            {
                md.AppendLine($"| {NetworkKindText(n.Kind)} | {M(Target(n))} | {M(n.ProcessName)} | {n.Count} | {ResultText(n)} | {Time(n.FirstSeen, zone)} |");
            }

            md.AppendLine();
        }

        md.AppendLine($"## System changes ({report.Changes.Count})");
        md.AppendLine();
        foreach (var w in report.Warnings)
        {
            md.AppendLine($"> {M(w)}");
            md.AppendLine();
        }

        foreach (var group in report.Changes.GroupBy(c => c.Category).OrderBy(g => g.Key))
        {
            md.AppendLine($"### {ItemCategoryNames.Plural(group.Key)} ({group.Count()})");
            md.AppendLine();
            md.AppendLine("| Change | Name | Details |");
            md.AppendLine("| --- | --- | --- |");
            foreach (var c in group)
            {
                md.AppendLine($"| {ChangeText.Kind(c.Kind)} | {M(c.Name)} | {M(string.Join("; ", c.Details.Select(d => $"{d.Name}: {d.Value}")))} |");
            }

            md.AppendLine();
        }

        md.AppendLine($"## Files ({report.Files.Count})");
        md.AppendLine();
        if (report.Files.Count > 0)
        {
            md.AppendLine("| What | Path | When |");
            md.AppendLine("| --- | --- | --- |");
            foreach (var f in report.Files)
            {
                var moved = f.RenamedFrom is { } from ? $" (moved from {M(from)})" : "";
                md.AppendLine($"| {OutcomeText(f.Outcome)} | {M(f.Path)}{moved} | {Time(f.FirstSeen, zone)} |");
            }

            md.AppendLine();
        }

        if (report.Problems.Count > 0)
        {
            md.AppendLine("## What couldn't be checked");
            md.AppendLine();
            foreach (var p in report.Problems)
            {
                md.AppendLine($"- {M(p)}");
            }

            md.AppendLine();
        }

        md.AppendLine("Made by Sandbox Launcher. Times are 24-hour, in your PC's time zone.");
        return md.ToString();
    }

    /// <summary>Escapes text for a Markdown table cell or line, so sandbox text can't add links, images or HTML.</summary>
    public static string M(string text) =>
        text.Replace("\\", "\\\\").Replace("|", "\\|").Replace("\r", "").Replace("\n", " ")
            .Replace("<", "&lt;").Replace(">", "&gt;").Replace("*", "\\*").Replace("_", "\\_")
            .Replace("[", "\\[").Replace("]", "\\]").Replace("`", "\\`").Replace("!", "\\!");
}
