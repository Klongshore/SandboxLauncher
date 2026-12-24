namespace SandboxLauncher.App.Ui;

/// <summary>
/// Runs work on its own single-threaded-apartment thread, off the UI thread. The Task Scheduler and shortcut
/// (WScript.Shell) COM objects the collectors use behave best from an STA thread.
/// </summary>
internal static class Sta
{
    public static Task<T> Run<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                done.SetResult(work());
            }
            catch (Exception ex)
            {
                done.SetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "Sandbox Launcher worker",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }
}

internal static class AppIcon
{
    public static readonly Lazy<Icon> Lazy = new(() =>
    {
        using var stream = typeof(AppIcon).Assembly.GetManifestResourceStream("app.ico");
        return stream is null ? SystemIcons.Application : new Icon(stream);
    });

    public static Icon Value => Lazy.Value;
}
