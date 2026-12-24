namespace SandboxLauncher.Core.Sandbox;

/// <summary>
/// Windows path rules, written out so they behave the same when the tests run on Linux
/// (where System.IO.Path follows Linux rules).
/// </summary>
public static class WindowsPaths
{
    private static readonly char[] Invalid = ['"', '<', '>', '|', '*', '?', '\0'];

    /// <summary>True for "C:\..." and "\\server\share\..." paths.</summary>
    public static bool IsFullyQualified(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.IndexOfAny(Invalid) >= 0 || path.Any(char.IsControl))
        {
            return false;
        }

        var drive = path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '\\';
        var unc = path.StartsWith(@"\\", StringComparison.Ordinal) && path.Length > 2 && path[2] != '\\' && path[2] != '?' && path[2] != '.';
        return drive || unc;
    }

    public static string Normalize(string path) => path.Replace('/', '\\').TrimEnd('\\');

    public static string Combine(string folder, string name) => Normalize(folder) + "\\" + name.TrimStart('\\');

    /// <summary>The last part of a Windows path.</summary>
    public static string FileName(string path)
    {
        var normalized = Normalize(path);
        var slash = normalized.LastIndexOf('\\');
        return slash < 0 ? normalized : normalized[(slash + 1)..];
    }

    /// <summary>Everything before the last part of a Windows path.</summary>
    public static string Folder(string path)
    {
        var normalized = Normalize(path);
        var slash = normalized.LastIndexOf('\\');
        if (slash < 0)
        {
            return "";
        }

        // Keep "C:\" rather than "C:".
        return slash == 2 && normalized[1] == ':' ? normalized[..3] : normalized[..slash];
    }

    /// <summary>Quotes an argument for a Windows command line. Paths never contain quotes, so no escaping is needed.</summary>
    public static string Quote(string value)
    {
        if (value.Contains('"'))
        {
            throw new ArgumentException("Windows paths can't contain quotation marks.", nameof(value));
        }

        return "\"" + value + "\"";
    }

    /// <summary>
    /// True when the path is a single file name with no characters Windows refuses, so it's safe to use as a
    /// file name inside the sandbox.
    /// </summary>
    public static bool IsPlainFileName(string name) =>
        !string.IsNullOrWhiteSpace(name) && name.IndexOfAny(Invalid) < 0 && name.IndexOfAny(['\\', '/', ':']) < 0
        && !name.Any(char.IsControl) && name.Trim() != "." && name.Trim() != "..";
}
