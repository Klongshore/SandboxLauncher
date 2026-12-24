using SandboxLauncher.App.Agent;
using SandboxLauncher.App.Ui;
using SandboxLauncher.Core.Sandbox;
using SandboxLauncher.Core.Setup;

using ContextMenu = SandboxLauncher.Core.Setup.ContextMenu;

namespace SandboxLauncher.App;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
            MessageBox.Show(e.Exception.Message, "Sandbox Launcher", MessageBoxButtons.OK, MessageBoxIcon.Error);

        // Inside the sandbox: SandboxLauncher.exe --agent C:\SandboxLauncher\job\job.json
        if (args.Length == 2 && args[0] == SandboxPlanner.AgentSwitch)
        {
            RunAgent(args[1]);
            return;
        }

        var app = AppServices.Create();

        // From the right-click menu: SandboxLauncher.exe --open "C:\Users\...\file.exe"
        if (args.Length == 2 && args[0] == ContextMenu.OpenSwitch)
        {
            RunOpen(app, args[1]);
            return;
        }

        Application.Run(new MainForm(app));
    }

    private static void RunAgent(string jobPath)
    {
        AgentRunner runner;
        try
        {
            runner = AgentRunner.Load(jobPath);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"The sandbox helper couldn't read its instructions: {ex.Message}", "Sandbox Launcher", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        Application.Run(new AgentForm(runner));
    }

    private static void RunOpen(AppServices app, string filePath)
    {
        // A small invisible owner keeps dialogs on the taskbar and in front.
        using var context = new ApplicationContext();
        var task = app.OpenInSandboxAsync(null, filePath);
        task.ContinueWith(t =>
        {
            if (t.Result is { } form)
            {
                form.FormClosed += (_, _) => context.ExitThread();
                form.Show();
            }
            else
            {
                context.ExitThread();
            }
        }, TaskScheduler.FromCurrentSynchronizationContext());
        Application.Run(context);
    }
}
