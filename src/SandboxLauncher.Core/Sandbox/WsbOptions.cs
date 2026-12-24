namespace SandboxLauncher.Core.Sandbox;

/// <summary>
/// The Windows Sandbox switches the user can pick. The defaults are the cautious ones for an unknown file:
/// no network, no graphics card, no clipboard, microphone, camera or printers, and protected mode on.
/// </summary>
public sealed record WsbOptions
{
    /// <summary>Lets the sandbox reach the network and the internet.</summary>
    public bool Networking { get; init; }

    /// <summary>Shares the graphics card with the sandbox (faster video and games, larger attack surface).</summary>
    public bool VirtualGpu { get; init; }

    /// <summary>Lets copy and paste work between your PC and the sandbox.</summary>
    public bool Clipboard { get; init; }

    public bool Microphone { get; init; }
    public bool Camera { get; init; }
    public bool Printers { get; init; }

    /// <summary>Runs the sandbox with extra isolation (AppContainer). Slightly slower to start.</summary>
    public bool ProtectedClient { get; init; } = true;

    /// <summary>Memory for the sandbox in MB, or null for Windows' choice. Windows uses at least 2048.</summary>
    public int? MemoryInMB { get; init; }

    public static WsbOptions Cautious { get; } = new();
}
