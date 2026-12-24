using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using Microsoft.Win32;
using SandboxLauncher.Core.Setup;

namespace SandboxLauncher.App.Host;

/// <summary>Reads the facts <see cref="SandboxAvailability"/> needs, and turns the feature on when asked.</summary>
internal static class WindowsSetup
{
    private const int PF_VIRT_FIRMWARE_ENABLED = 21;

    public static string SandboxExe => Path.Combine(Environment.SystemDirectory, "WindowsSandbox.exe");

    public static SandboxFacts ReadFacts(DateTimeOffset? enableRequestedAt)
    {
        using var nt = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        var edition = nt?.GetValue("EditionID") as string ?? "";
        _ = int.TryParse(nt?.GetValue("CurrentBuildNumber") as string, out var build);
        var bootTime = DateTimeOffset.Now - TimeSpan.FromMilliseconds(Environment.TickCount64);
        return new SandboxFacts
        {
            SandboxInstalled = File.Exists(SandboxExe),
            EditionId = edition,
            Build = build,
            VirtualizationInFirmware = VirtualizationInFirmware(),
            HypervisorRunning = HypervisorRunning(),
            EnableRequestedBeforeRestart = enableRequestedAt is { } at && at > bootTime,
            Is64Bit = Environment.Is64BitOperatingSystem,
        };
    }

    private static bool? VirtualizationInFirmware()
    {
        try
        {
            return IsProcessorFeaturePresent(PF_VIRT_FIRMWARE_ENABLED);
        }
        catch (EntryPointNotFoundException)
        {
            return null;
        }
    }

    /// <summary>CPUID leaf 1, ECX bit 31: Windows is running on a hypervisor (so virtualization is on).</summary>
    private static bool HypervisorRunning()
    {
        if (!X86Base.IsSupported)
        {
            return false;
        }

        var (_, _, ecx, _) = X86Base.CpuId(1, 0);
        return (ecx & (1 << 31)) != 0;
    }

    /// <summary>
    /// Runs DISM as administrator to turn on Windows Sandbox. Returns null on success (a restart is needed), or
    /// what went wrong.
    /// </summary>
    public static async Task<string?> TurnOnSandboxAsync()
    {
        var (program, arguments) = SandboxAvailability.EnableCommand();
        try
        {
            using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, program), arguments)
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            });
            if (process is null)
            {
                return "Windows didn't start DISM.";
            }

            await process.WaitForExitAsync();
            return process.ExitCode is 0 or 3010 ? null : $"DISM stopped with code {process.ExitCode}.";
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return "You chose No on the administrator prompt, so nothing changed.";
        }
        catch (Win32Exception ex)
        {
            return ex.Message;
        }
    }

    public static void OpenWindowsFeatures() => Open(Path.Combine(Environment.SystemDirectory, "OptionalFeatures.exe"));

    public static void Open(string target, string? arguments = null)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target, arguments ?? "") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or FileNotFoundException)
        {
            MessageBox.Show(ex.Message, "Sandbox Launcher", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsProcessorFeaturePresent(int feature);
}

/// <summary>HKEY_CURRENT_USER for the right-click entry.</summary>
internal sealed class UserRegistry : IUserRegistry
{
    public string? GetString(string keyPath, string valueName)
    {
        using var key = Registry.CurrentUser.OpenSubKey(keyPath);
        return key?.GetValue(valueName) as string;
    }

    public void SetString(string keyPath, string valueName, string value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(keyPath, writable: true);
        key.SetValue(valueName, value, RegistryValueKind.String);
    }

    public void DeleteTree(string keyPath) => Registry.CurrentUser.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
}
