using SandboxLauncher.App.Ui;
using SandboxLauncher.Core.Reports;
using SandboxLauncher.Core.Sandbox;

namespace SandboxLauncher.App.Agent;

/// <summary>The small window inside the sandbox with the Done button.</summary>
internal sealed class AgentForm : Form
{
    private readonly AgentRunner _runner;
    private readonly Label _status = new() { AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(4) };
    private readonly Button _done = new() { Text = "Done, write the report", AutoSize = true, Enabled = false };
    private readonly CheckBox _auto = new() { Text = "Finish by itself when everything the file started has closed", AutoSize = true };
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    private bool _finishing;

    public AgentForm(AgentRunner runner)
    {
        _runner = runner;
        Text = $"Sandbox Launcher: {runner.Job.FileName}";
        Icon = AppIcon.Value;
        TopMost = true;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        StartPosition = FormStartPosition.Manual;
        ClientSize = new Size(520, 150);
        Font = SystemFonts.MessageBoxFont;
        _auto.Checked = runner.Job.AutoFinish;
        _auto.Enabled = false;

        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(4) };
        bottom.Controls.Add(_done);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1 };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(_status, 0, 0);
        layout.Controls.Add(_auto, 0, 1);
        layout.Controls.Add(bottom, 0, 2);
        Controls.Add(layout);

        _done.Click += (_, _) => Finish(FinishReason.UserPressedDone);
        _timer.Tick += (_, _) => Tick();
        runner.PhaseChanged += phase => BeginInvoke(() => Show(phase));
        Load += async (_, _) =>
        {
            var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1024, 768);
            Location = new Point(area.Right - Width - 16, area.Top + 16);
            await StartAsync();
        };
    }

    private async Task StartAsync()
    {
        try
        {
            await Sta.Run(() => { _runner.Start(); return true; });
            if (_runner.StartFailed)
            {
                Finish(FinishReason.DidNotStart);
                return;
            }

            _done.Enabled = true;
            _timer.Start();
        }
        catch (Exception ex)
        {
            _runner.SetPhase(AgentPhase.Failed);
            _status.Text = $"Something went wrong before the file opened: {ex.Message}";
        }
    }

    private void Tick()
    {
        if (_finishing)
        {
            return;
        }

        if (_runner.ShouldFinishByItself())
        {
            Finish(FinishReason.EverythingClosed);
            return;
        }

        var left = _runner.SecondsUntilFinish();
        _status.Text = left is { } s
            ? $"Everything the file started has closed. Writing the report in {s} seconds unless something else starts."
            : "The file is open. Use it as you normally would, then press Done.";
    }

    private async void Finish(FinishReason reason)
    {
        if (_finishing)
        {
            return;
        }

        _finishing = true;
        _timer.Stop();
        _done.Enabled = false;
        try
        {
            await Sta.Run(() => { _runner.Finish(reason); return true; });
            _status.Text = "The report is on your PC now. You can keep exploring here, or close Windows Sandbox (everything in it is thrown away).";
        }
        catch (Exception ex)
        {
            _runner.SetPhase(AgentPhase.Failed);
            _status.Text = $"The report couldn't be written: {ex.Message}";
            _finishing = false;
            _done.Enabled = true;
        }
    }

    private void Show(AgentPhase phase)
    {
        _status.Text = phase switch
        {
            AgentPhase.TakingBeforeSnapshot => "Recording the sandbox before opening the file. This takes up to a minute…",
            AgentPhase.Watching => "The file is open. Use it as you normally would, then press Done.",
            AgentPhase.TakingAfterSnapshot => "Recording what changed…",
            _ => _status.Text,
        };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _runner.Dispose();
        }

        base.Dispose(disposing);
    }
}
