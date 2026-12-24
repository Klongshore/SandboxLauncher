using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using SandboxLauncher.Core.Agent;

namespace SandboxLauncher.Core.Reports;

/// <summary>
/// Reads and writes report.json. Reading treats the file as hostile: it's capped in size and depth, and every
/// list and string is trimmed to sane limits before anything shows it.
/// </summary>
public static class ReportJson
{
    public const string FileName = "report.json";
    public const long MaxBytes = 32L * 1024 * 1024;
    public const int MaxText = 2048;
    public const int MaxChanges = 20000;
    public const int MaxProcesses = 5000;
    public const int MaxNetwork = 5000;
    public const int MaxFiles = 50000;
    public const int MaxNotes = 200;
    public const int MaxDetails = 40;

    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        MaxDepth = 16,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string Write(SandboxReport report) => JsonSerializer.Serialize(report, Options);

    /// <summary>Parses report text from the sandbox and makes it safe to show. Throws InvalidDataException when it isn't a report.</summary>
    public static SandboxReport ReadUntrusted(string json)
    {
        if (Encoding.UTF8.GetByteCount(json) > MaxBytes)
        {
            throw new InvalidDataException("The report from the sandbox is too large to be real.");
        }

        SandboxReport? report;
        try
        {
            report = JsonSerializer.Deserialize<SandboxReport>(json, Options);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"The report from the sandbox couldn't be read: {ex.Message}", ex);
        }

        if (report is null)
        {
            throw new InvalidDataException("The report from the sandbox is empty.");
        }

        return Sanitize(report);
    }

    public static SandboxReport Sanitize(SandboxReport r) => new()
    {
        FormatVersion = r.FormatVersion,
        RunId = Text(r.RunId, 64),
        FileName = Text(r.FileName, 260),
        StartedAt = r.StartedAt,
        FinishedAt = r.FinishedAt,
        HowItFinished = Enum.IsDefined(r.HowItFinished) ? r.HowItFinished : FinishReason.UserPressedDone,
        StartError = NullableText(r.StartError),
        HelperWasAdministrator = r.HelperWasAdministrator,
        NetworkingEnabled = r.NetworkingEnabled,
        Changes = (r.Changes ?? []).Where(c => c is not null && Enum.IsDefined(c.Category) && Enum.IsDefined(c.Kind)).Take(MaxChanges)
            .Select(c => new ReportChange
            {
                Category = c.Category,
                Kind = c.Kind,
                Name = Text(c.Name),
                Key = Text(c.Key),
                Details = (c.Details ?? []).Where(d => d is not null).Take(MaxDetails).Select(d => new ReportDetail(Text(d.Name, 100), Text(d.Value))).ToList(),
            }).ToList(),
        NotCompared = (r.NotCompared ?? []).Where(Enum.IsDefined).Distinct().ToList(),
        Warnings = Notes(r.Warnings),
        Processes = (r.Processes ?? []).Where(p => p is not null).Take(MaxProcesses).Select(p => new ProcessRecord
        {
            Pid = p.Pid,
            ParentPid = p.ParentPid,
            Name = Text(p.Name, 260),
            Path = NullableText(p.Path),
            CommandLine = NullableText(p.CommandLine),
            FirstSeen = p.FirstSeen,
            Ended = p.Ended,
            StartedByFile = p.StartedByFile,
            ParentName = NullableText(p.ParentName, 260),
        }).ToList(),
        ProcessesTruncated = r.ProcessesTruncated || (r.Processes?.Count ?? 0) > MaxProcesses,
        Network = (r.Network ?? []).Where(n => n is not null && Enum.IsDefined(n.Kind)).Take(MaxNetwork).Select(n => new NetworkRecord
        {
            Kind = n.Kind,
            Target = Text(n.Target, 260),
            Port = Math.Clamp(n.Port, 0, 65535),
            Pid = n.Pid,
            ProcessName = Text(n.ProcessName, 260),
            FirstSeen = n.FirstSeen,
            Count = Math.Max(1, n.Count),
            Succeeded = n.Succeeded,
        }).ToList(),
        NetworkTruncated = r.NetworkTruncated || (r.Network?.Count ?? 0) > MaxNetwork,
        NetworkNotes = Notes(r.NetworkNotes),
        Files = (r.Files ?? []).Where(f => f is not null && Enum.IsDefined(f.Outcome)).Take(MaxFiles).Select(f => new FileRecord
        {
            Path = Text(f.Path, 1024),
            Outcome = f.Outcome,
            FirstSeen = f.FirstSeen,
            LastSeen = f.LastSeen,
            RenamedFrom = NullableText(f.RenamedFrom, 1024),
        }).ToList(),
        FilesTruncated = r.FilesTruncated || (r.Files?.Count ?? 0) > MaxFiles,
        FileBatchesMissed = Math.Max(0, r.FileBatchesMissed),
        Problems = Notes(r.Problems),
    };

    private static List<string> Notes(List<string>? notes) =>
        (notes ?? []).Where(n => !string.IsNullOrWhiteSpace(n)).Take(MaxNotes).Select(n => Text(n)).ToList();

    private static string? NullableText(string? text, int max = MaxText) => text is null ? null : Text(text, max);

    /// <summary>Removes control characters (except none) and cuts long text, marking the cut.</summary>
    public static string Text(string? text, int max = MaxText)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "";
        }

        var clean = new StringBuilder(Math.Min(text.Length, max + 1));
        foreach (var ch in text)
        {
            if (clean.Length > max)
            {
                break;
            }

            // Drop control and bidirectional-override characters, which can make text read differently from what it is.
            if (char.IsControl(ch) || ch is >= '‪' and <= '‮' or >= '⁦' and <= '⁩' or '‎' or '‏')
            {
                clean.Append(ch is '\t' or '\n' or '\r' ? ' ' : '�');
                continue;
            }

            clean.Append(ch);
        }

        return clean.Length > max ? clean.ToString(0, max) + "…" : clean.ToString();
    }
}
