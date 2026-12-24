namespace SandboxLauncher.Core.Tracking;

/// <summary>
/// One registry area the sandbox helper records. Programs use these to start themselves, load into other
/// programs, or change how Windows behaves.
/// </summary>
/// <param name="Name">Plain-English name shown in the report.</param>
/// <param name="Hive">HKLM or HKCU.</param>
/// <param name="Path">Key path under the hive.</param>
/// <param name="Depth">How many levels of subkeys to look into (0 = only the key's own values).</param>
/// <param name="KeysOnly">Record subkey names only, not values (for big trees where a new key is what matters).</param>
/// <param name="Sensitive">A change here is worth a warning at the top of the report.</param>
/// <param name="Skip">Subkey names not looked into (already covered elsewhere, or huge).</param>
public sealed record RegistryArea(string Name, RegHive Hive, string Path, int Depth, bool KeysOnly, bool Sensitive, string[]? Skip = null)
{
    public string FullPath => (Hive == RegHive.LocalMachine ? "HKLM" : "HKCU") + "\\" + Path;
}

public static class RegistryAreas
{
    /// <summary>Property holding the area's name on each recorded item.</summary>
    public const string AreaProperty = "Area";

    private const string Nt = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";

    public static IReadOnlyList<RegistryArea> All { get; } =
    [
        new("Debugger hijacks (Image File Execution Options)", RegHive.LocalMachine, Nt + @"\Image File Execution Options", 1, false, true),
        new("Programs run when another exits (SilentProcessExit)", RegHive.LocalMachine, Nt + @"\SilentProcessExit", 1, false, true),
        new("DLLs loaded into every program (AppInit_DLLs)", RegHive.LocalMachine, Nt + @"\Windows", 0, false, true),
        new("DLLs loaded into every 32-bit program (AppInit_DLLs)", RegHive.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows NT\CurrentVersion\Windows", 0, false, true),
        new("Sign-in programs (Winlogon)", RegHive.LocalMachine, Nt + @"\Winlogon", 1, false, true),
        new("Sign-in programs for you (Winlogon)", RegHive.CurrentUser, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon", 0, false, true),
        new("Programs run at boot (Session Manager)", RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager", 0, false, true),
        new("DLLs loaded by process creation (AppCertDlls)", RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\AppCertDlls", 0, false, true),
        new("System DLL list (KnownDLLs)", RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\KnownDLLs", 0, false, true),
        new("Sign-in security packages (LSA)", RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Lsa", 0, false, true),
        new("Printer monitors", RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Print\Monitors", 1, false, true),
        new("Per-user setup on sign-in (Active Setup)", RegHive.LocalMachine, @"SOFTWARE\Microsoft\Active Setup\Installed Components", 1, false, true),
        new("Internet Explorer add-ons (Browser Helper Objects)", RegHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Browser Helper Objects", 1, false, true),
        new("Command Prompt start-up command (all users)", RegHive.LocalMachine, @"SOFTWARE\Microsoft\Command Processor", 0, false, true),
        new("Command Prompt start-up command (you)", RegHive.CurrentUser, @"Software\Microsoft\Command Processor", 0, false, true),
        new("Microsoft Defender exclusions", RegHive.LocalMachine, @"SOFTWARE\Microsoft\Windows Defender\Exclusions", 1, false, true),
        new("Microsoft Defender settings", RegHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows Defender", 2, false, true),
        new("Trusted root certificates (all users)", RegHive.LocalMachine, @"SOFTWARE\Microsoft\SystemCertificates\ROOT\Certificates", 1, true, true),
        new("Trusted root certificates (you)", RegHive.CurrentUser, @"Software\Microsoft\SystemCertificates\Root\Certificates", 1, true, true),
        new("Proxy and internet settings", RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Internet Settings", 0, false, true),
        new("DNS servers", RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters", 0, false, true),
        new("Firewall on/off", RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy", 1, false, true,
            ["FirewallRules", "RestrictedServices", "RestrictedInterfaces", "Mdm", "Configurable"]),
        new("Windows policies (all users)", RegHive.LocalMachine, @"SOFTWARE\Policies", 3, false, false, ["Microsoft\\Windows Defender"]),
        new("Windows policies (you)", RegHive.CurrentUser, @"Software\Policies", 3, false, false),
        new("Explorer and system policies (all users)", RegHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies", 2, false, false),
        new("Explorer and system policies (you)", RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Policies", 2, false, false),
        new("Program shortcuts in Run (App Paths)", RegHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths", 1, false, false),
        new("Software settings (all users)", RegHive.LocalMachine, "SOFTWARE", 1, true, false),
        new("Software settings, 32-bit (all users)", RegHive.LocalMachine, @"SOFTWARE\WOW6432Node", 1, true, false),
        new("Software settings (you)", RegHive.CurrentUser, "Software", 1, true, false),
    ];

    private static readonly HashSet<string> SensitiveNames =
        new(All.Where(a => a.Sensitive).Select(a => a.Name), StringComparer.OrdinalIgnoreCase);

    public static bool IsSensitive(string areaName) => SensitiveNames.Contains(areaName);

    /// <summary>The item key for a value: the key's full path, a bar, then the value name ("" for the default value).</summary>
    public static string ValueKey(string fullKeyPath, string valueName) => fullKeyPath + "|" + valueName;

    /// <summary>The item key for a subkey: its full path with a trailing backslash.</summary>
    public static string SubkeyKey(string fullKeyPath) => fullKeyPath.TrimEnd('\\') + "\\";
}
