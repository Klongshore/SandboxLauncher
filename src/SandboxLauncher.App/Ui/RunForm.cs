using SandboxLauncher.App.Host;
using SandboxLauncher.Core.Reports;
using SandboxLauncher.Core.Sandbox;

namespace SandboxLauncher.App.Ui;

/// <summary>Shows one run: progress while the sandbox is open, then the report.</summary>
internal sealed class RunForm : Form
{
    private readonly AppServices _app;
    private readonly RunRecord _run;
    private readonly RunMonitor? _monitor;
    private readonly Label _status = new() { Dock = DockStyle.Top, AutoSize = false, Height = 48, Padding = new Padding(10, 8, 10, 4) };
    private readonly WebBrowser _browser = new()
    {
        Dock = DockStyle.Fill,
        AllowWebBrowserDrop = false,
        IsWebBrowserContextMenuEnabled = false,
        ScriptErrorsSuppressed = true,
    };
    private readonly Button _export = new() { Text = "Export report…", AutoSize = true, Enabled = false };
    private SandboxReport? _report;
    private bool _allowNavigation;

    public RunForm(AppServices app, RunRecord run, SandboxReport? report, RunMonitor? monitor = null)
    {
        _app = app;
        _run = run;
        _report = report;
        _monitor = monitor;
        Text = $"{run.FileName}: Sandbox Launcher";
        Icon = AppIcon.Value;
        Font = SystemFonts.MessageBoxFont;
        Size = new Size(1100, 800);
        StartPosition = FormStartPosition.CenterScreen;

        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
        var close = new Button { Text = "Close", AutoSize = true };
        close.Click += (_, _) => Close();
        bottom.Controls.Add(close);
        bottom.Controls.Add(_export);
        Controls.Add(_browser);
        Controls.Add(_status);
        Controls.Add(bottom);

        // The report is shown as a page with no scripts or links; block every navigation after it's drawn.
        _browser.Navigating += (_, e) =>
        {
            if (!_allowNavigation)
            {
                e.Cancel = true;
            }
        };
        _browser.DocumentCompleted += (_, _) => _allowNavigation = false;
        _export.Click += (_, _) => Export();

        if (monitor is not null)
        {
            monitor.PhaseChanged += phase => _status.Text = AgentStatus.Describe(phase);
            monitor.ReportArrived += r =>
            {
                _report = r;
                _status.Text = "The report is ready. You can keep exploring in the sandbox; closing it throws everything in it away.";
                Render();
                Activate();
            };
            monitor.Ended += why =>
            {
                if (why is not null)
                {
                    _status.Text = why;
                    Render();
                }
                else
                {
                    _status.Text = "Windows Sandbox is closed and everything in it is gone. The report is saved.";
                }
            };
            _status.Text = AgentStatus.Describe(AgentPhase.Unknown);
            ShowWaiting();
        }
        else
        {
            _status.Text = report is null ? run.Outcome ?? "No report came back from the sandbox." : $"Saved report from {app.Time(run.StartedAt)}.";
            Render();
        }
    }

    private void ShowWaiting() => Show(
        "<!DOCTYPE html><html><head><meta http-equiv=\"X-UA-Compatible\" content=\"IE=edge\"></head>" +
        "<body style=\"font-family:Segoe UI,Arial;font-size:14px;margin:2rem;color:#1f2328\">" +
        $"<h2>Waiting for {System.Net.WebUtility.HtmlEncode(_run.FileName)}</h2>" +
        "<p>Windows Sandbox takes a minute or so to start. A small Sandbox Launcher window opens inside it, records the sandbox, then opens the file.</p>" +
        "<p>Use the file there as you normally would. When you're done, press <b>Done, write the report</b> in that window " +
        "(or let it finish by itself when everything the file started has closed). The report then appears here.</p></body></html>");

    private void Render()
    {
        Show(ReportRenderer.ToHtml(_run, _report, _app.Zone));
        _export.Enabled = true;
    }

    private void Show(string html)
    {
        _allowNavigation = true;
        _browser.DocumentText = html;
    }

    private void Export()
    {
        using var dialog = new SaveFileDialog
        {
            Title = "Export report",
            Filter = "Web page (*.html)|*.html|Markdown (*.md)|*.md",
            FileName = $"{Path.GetFileNameWithoutExtension(_run.FileName)} sandbox report {_app.Time(_run.StartedAt).Replace(':', '-')}",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        var markdown = dialog.FilterIndex == 2 || dialog.FileName.EndsWith(".md", StringComparison.OrdinalIgnoreCase);
        var text = markdown ? ReportRenderer.ToMarkdown(_run, _report, _app.Zone) : ReportRenderer.ToHtml(_run, _report, _app.Zone);
        File.WriteAllText(dialog.FileName, text);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _monitor?.Dispose();
        }

        base.Dispose(disposing);
    }
}
