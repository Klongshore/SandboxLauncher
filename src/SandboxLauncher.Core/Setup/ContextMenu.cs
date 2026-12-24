using SandboxLauncher.Core.Sandbox;

namespace SandboxLauncher.Core.Setup;

/// <summary>Your own registry hive (HKEY_CURRENT_USER), as far as the right-click entry needs it.</summary>
public interface IUserRegistry
{
    string? GetString(string keyPath, string valueName);
    void SetString(string keyPath, string valueName, string value);

    /// <summary>Deletes a key and everything under it; does nothing when it isn't there.</summary>
    void DeleteTree(string keyPath);
}

public enum ContextMenuState { NotAdded, Added, AddedForAnotherCopy }

/// <summary>
/// The "Open in Windows Sandbox" right-click entry for files. It lives under your own HKEY_CURRENT_USER, so it
/// needs no administrator rights and affects only you. On Windows 11 it's under "Show more options".
/// </summary>
public sealed class ContextMenu(IUserRegistry registry)
{
    public const string KeyPath = @"Software\Classes\*\shell\SandboxLauncher.Open";
    public const string CommandKeyPath = KeyPath + @"\command";
    public const string MenuText = "Open in Windows Sandbox";
    public const string OpenSwitch = "--open";

    public static string Command(string exePath) => $"{WindowsPaths.Quote(exePath)} {OpenSwitch} \"%1\"";

    public ContextMenuState State(string exePath)
    {
        var command = registry.GetString(CommandKeyPath, "");
        if (command is null)
        {
            return ContextMenuState.NotAdded;
        }

        return string.Equals(command, Command(exePath), StringComparison.OrdinalIgnoreCase)
            ? ContextMenuState.Added
            : ContextMenuState.AddedForAnotherCopy;
    }

    public void Add(string exePath)
    {
        if (!WindowsPaths.IsFullyQualified(exePath))
        {
            throw new ArgumentException("The app's own path must be a full path.", nameof(exePath));
        }

        registry.SetString(KeyPath, "MUIVerb", MenuText);
        registry.SetString(KeyPath, "Icon", WindowsPaths.Quote(exePath) + ",0");
        registry.SetString(CommandKeyPath, "", Command(exePath));
    }

    public void Remove() => registry.DeleteTree(KeyPath);
}
