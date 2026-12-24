namespace SandboxLauncher.Core.Setup;

/// <summary>Facts about this PC that decide whether Windows Sandbox can run.</summary>
public sealed record SandboxFacts
{
    /// <summary>True when WindowsSandbox.exe is in System32, which happens once the feature is on.</summary>
    public bool SandboxInstalled { get; init; }

    /// <summary>Windows' EditionID, such as "Professional", "Enterprise" or "Core" (Home).</summary>
    public string EditionId { get; init; } = "";

    /// <summary>The Windows build number, such as 26100.</summary>
    public int Build { get; init; }

    /// <summary>Whether virtualization is turned on in the PC's firmware (BIOS/UEFI), when Windows says.</summary>
    public bool? VirtualizationInFirmware { get; init; }

    /// <summary>True when Windows itself already runs on a hypervisor, which means virtualization is on.</summary>
    public bool HypervisorRunning { get; init; }

    /// <summary>The user asked the app to turn the feature on and Windows hasn't restarted since.</summary>
    public bool EnableRequestedBeforeRestart { get; init; }

    public bool Is64Bit { get; init; } = true;
}

public enum SandboxState
{
    Ready,
    RestartNeeded,
    CanBeTurnedOn,
    VirtualizationOff,
    HomeEdition,
    WindowsTooOld,
    Not64Bit,
}

public sealed record Availability(SandboxState State, string Title, string Explanation)
{
    public bool IsReady => State == SandboxState.Ready;

    /// <summary>Show the "Turn on Windows Sandbox" button.</summary>
    public bool CanOfferToTurnOn => State is SandboxState.CanBeTurnedOn or SandboxState.VirtualizationOff;
}

/// <summary>Works out whether Windows Sandbox is ready, and if not, what the user can do about it.</summary>
public static class SandboxAvailability
{
    /// <summary>Windows 10 version 1903, the first with Windows Sandbox.</summary>
    public const int FirstBuild = 18362;

    /// <summary>The Windows feature name, for DISM and PowerShell.</summary>
    public const string FeatureName = "Containers-DisposableClientVM";

    public static bool IsHomeEdition(string editionId) =>
        editionId.StartsWith("Core", StringComparison.OrdinalIgnoreCase);

    public static Availability Check(SandboxFacts facts)
    {
        if (facts.SandboxInstalled)
        {
            return new(SandboxState.Ready, "Windows Sandbox is ready", "You can open files in it.");
        }

        if (!facts.Is64Bit)
        {
            return new(SandboxState.Not64Bit, "Windows Sandbox needs 64-bit Windows",
                "This PC runs 32-bit Windows, which doesn't include Windows Sandbox.");
        }

        if (IsHomeEdition(facts.EditionId))
        {
            return new(SandboxState.HomeEdition, "Windows Sandbox isn't part of Windows Home",
                "It comes with Windows 11 (or 10) Pro, Enterprise and Education. Upgrading this PC to Pro in Settings > System > Activation adds it.");
        }

        if (facts.Build > 0 && facts.Build < FirstBuild)
        {
            return new(SandboxState.WindowsTooOld, "This version of Windows is too old",
                "Windows Sandbox needs Windows 10 version 1903 or later. Windows Update can bring this PC up to date.");
        }

        if (facts.EnableRequestedBeforeRestart)
        {
            return new(SandboxState.RestartNeeded, "Restart Windows to finish",
                "Windows Sandbox was turned on. It starts working after you restart the PC.");
        }

        if (facts.VirtualizationInFirmware == false && !facts.HypervisorRunning)
        {
            return new(SandboxState.VirtualizationOff, "Virtualization is off in this PC's firmware",
                "Windows Sandbox needs virtualization (Intel VT-x or AMD-V/SVM), which is switched off in the BIOS/UEFI settings. " +
                "Turn it on there first, then turn on Windows Sandbox.");
        }

        return new(SandboxState.CanBeTurnedOn, "Windows Sandbox is turned off",
            "It's included with your edition of Windows but isn't turned on. You can turn it on here (it asks for administrator permission and then a restart), " +
            "or in Control Panel > Programs > Turn Windows features on or off > Windows Sandbox.");
    }

    /// <summary>The command the "Turn on Windows Sandbox" button runs (elevated).</summary>
    public static (string Program, string Arguments) EnableCommand() =>
        ("dism.exe", $"/online /enable-feature /featurename:{FeatureName} /all /norestart");
}
