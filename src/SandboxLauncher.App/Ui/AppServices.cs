using SandboxLauncher.App.Host;
using SandboxLauncher.Core.Sandbox;
using SandboxLauncher.Core.Setup;
using SandboxLauncher.Core.Storage;

using ContextMenu = SandboxLauncher.Core.Setup.ContextMenu;

namespace SandboxLauncher.App.Ui;

/// <summary>What the host windows share.</summary>
internal sealed class AppServices
{
    private AppServices(LauncherStore store)
    {
        Store = store;
        Settings = store.LoadSettings();
        Host = new SandboxHost(store);
    }

    public LauncherStore Store { get; }
    public LauncherSettings Settings { get; }
    public SandboxHost Host { get; }
    public ContextMenu ContextMenu { get; } = new(new UserRegistry());
    public TimeZoneInfo Zone => TimeZoneInfo.Local;
    public string ExePath => Environment.ProcessPath ?? "";

    public event Action? RunsChanged;

    public static AppServices Create() =>
        new(new LauncherStore(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SandboxLauncher")));

    public Availability Availability() => SandboxAvailability.Check(WindowsSetup.ReadFacts(Settings.EnableRequestedAt));

    public void SaveSettings() => Store.SaveSettings(Settings);

    public string Time(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, Zone).ToString("yyyy-MM-dd HH:mm");

    /// <summary>
    /// Asks how to open the file, prepares the sandbox and starts it. Returns the window following the run, or
    /// null when the user cancelled or something stopped it (already explained to them).
    /// </summary>
    public async Task<RunForm?> OpenInSandboxAsync(IWin32Window? owner, string filePath)
    {
        var availability = Availability();
        if (!availability.IsReady)
        {
            MessageBox.Show(owner, $"{availability.Title}.\n\n{availability.Explanation}", "Sandbox Launcher", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return null;
        }

        if (SandboxHost.SandboxIsOpen()
            && MessageBox.Show(owner, "Windows Sandbox is already open, and Windows usually runs only one at a time. Close it first, then press OK. Or press Cancel to stop.",
                "Sandbox Launcher", MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK)
        {
            return null;
        }

        using var form = new LaunchForm(filePath, Settings);
        if (form.ShowDialog(owner) != DialogResult.OK)
        {
            return null;
        }

        if (form.RememberChoices)
        {
            form.ApplyTo(Settings);
            SaveSettings();
        }

        try
        {
            var request = form.Request;
            var (run, plan, wsb) = await Task.Run(() => Host.Prepare(request));
            SandboxHost.Start(wsb);
            var monitor = new RunMonitor(Store, run, plan.Folders);
            monitor.ReportArrived += _ => RunsChanged?.Invoke();
            monitor.Ended += _ => RunsChanged?.Invoke();
            var runForm = new RunForm(this, run, null, monitor);
            monitor.Start();
            RunsChanged?.Invoke();
            return runForm;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            MessageBox.Show(owner, $"The sandbox couldn't be started: {ex.Message}", "Sandbox Launcher", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return null;
        }
    }
}
