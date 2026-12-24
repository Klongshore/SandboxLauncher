using SandboxLauncher.App.Host;
using SandboxLauncher.Core.Reports;
using SandboxLauncher.Core.Setup;

using ContextMenu = SandboxLauncher.Core.Setup.ContextMenu;

namespace SandboxLauncher.App.Ui;

/// <summary>Whether Windows Sandbox is ready, the right-click entry, and past reports.</summary>
internal sealed class MainForm : Form
{
    private readonly AppServices _app;
    private readonly Label _availabilityTitle = new() { AutoSize = true };
    private readonly Label _availabilityText = new() { AutoSize = true, MaximumSize = new Size(820, 0) };
    private readonly Button _turnOn = new() { Text = "Turn on Windows Sandbox (needs administrator, then a restart)", AutoSize = true };
    private readonly Button _features = new() { Text = "Open Windows features", AutoSize = true };
    private readonly Button _recheck = new() { Text = "Check again", AutoSize = true };
    private readonly Button _open = new() { Text = "Open a file in Windows Sandbox…", AutoSize = true };
    private readonly Label _menuState = new() { AutoSize = true, MaximumSize = new Size(820, 0) };
    private readonly Button _menuAdd = new() { Text = "Add \"Open in Windows Sandbox\" to the right-click menu", AutoSize = true };
    private readonly Button _menuRemove = new() { Text = "Remove it from the right-click menu", AutoSize = true };
    private readonly ListView _runs = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false };
    private readonly Button _view = new() { Text = "Open report", AutoSize = true };
    private readonly Button _delete = new() { Text = "Delete", AutoSize = true };

    public MainForm(AppServices app)
    {
        _app = app;
        Text = "Sandbox Launcher";
        Icon = AppIcon.Value;
        Font = SystemFonts.MessageBoxFont;
        Size = new Size(900, 680);
        StartPosition = FormStartPosition.CenterScreen;
        _availabilityTitle.Font = new Font(Font.FontFamily, Font.Size + 3, FontStyle.Bold);

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(12) };
        top.Controls.Add(_availabilityTitle);
        top.Controls.Add(_availabilityText);
        var setupButtons = Row(_turnOn, _features, _recheck);
        top.Controls.Add(setupButtons);
        top.Controls.Add(Row(_open));
        top.Controls.Add(new Label { Text = "Right-click menu", AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(3, 12, 3, 2) });
        top.Controls.Add(_menuState);
        top.Controls.Add(Row(_menuAdd, _menuRemove));
        top.Controls.Add(new Label { Text = "Reports", AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(3, 12, 3, 2) });

        _runs.Columns.Add("Opened", 140);
        _runs.Columns.Add("File", 260);
        _runs.Columns.Add("Result", 440);
        var list = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 0, 12, 0) };
        list.Controls.Add(_runs);
        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(10) };
        bottom.Controls.Add(_view);
        bottom.Controls.Add(_delete);

        Controls.Add(list);
        Controls.Add(bottom);
        Controls.Add(top);

        _turnOn.Click += async (_, _) => await TurnOnAsync();
        _features.Click += (_, _) => WindowsSetup.OpenWindowsFeatures();
        _recheck.Click += (_, _) => RefreshAvailability();
        _open.Click += async (_, _) => await PickAndOpenAsync();
        _menuAdd.Click += (_, _) => ChangeMenu(add: true);
        _menuRemove.Click += (_, _) => ChangeMenu(add: false);
        _view.Click += (_, _) => ViewSelected();
        _runs.DoubleClick += (_, _) => ViewSelected();
        _delete.Click += (_, _) => DeleteSelected();
        _runs.SelectedIndexChanged += (_, _) => _view.Enabled = _delete.Enabled = _runs.SelectedItems.Count == 1;
        _app.RunsChanged += () => BeginInvoke(RefreshRuns);

        Load += (_, _) =>
        {
            RefreshAvailability();
            RefreshMenu();
            RefreshRuns();
            _app.Host.CleanUpOldRuns();
        };
    }

    private static FlowLayoutPanel Row(params Control[] controls)
    {
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 6, 0, 0) };
        row.Controls.AddRange(controls);
        return row;
    }

    private void RefreshAvailability()
    {
        var a = _app.Availability();
        _availabilityTitle.Text = a.Title;
        _availabilityTitle.ForeColor = a.IsReady ? Color.FromArgb(26, 127, 55) : Color.FromArgb(154, 103, 0);
        _availabilityText.Text = a.Explanation;
        _turnOn.Visible = a.CanOfferToTurnOn;
        _features.Visible = !a.IsReady && a.State is not (SandboxState.HomeEdition or SandboxState.Not64Bit or SandboxState.WindowsTooOld);
        _recheck.Visible = !a.IsReady;
        _open.Enabled = a.IsReady;
    }

    private async Task TurnOnAsync()
    {
        var answer = MessageBox.Show(this,
            "This turns on the Windows feature \"Windows Sandbox\". Windows asks for administrator permission, " +
            "then the PC needs a restart before the sandbox works. Turn it on now?",
            "Turn on Windows Sandbox", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes)
        {
            return;
        }

        _turnOn.Enabled = false;
        _turnOn.Text = "Turning on Windows Sandbox…";
        var problem = await WindowsSetup.TurnOnSandboxAsync();
        _turnOn.Text = "Turn on Windows Sandbox (needs administrator, then a restart)";
        _turnOn.Enabled = true;
        if (problem is null)
        {
            _app.Settings.EnableRequestedAt = DateTimeOffset.Now;
            _app.SaveSettings();
            MessageBox.Show(this, "Windows Sandbox is turned on. Restart the PC to finish.", "Turn on Windows Sandbox", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        else
        {
            MessageBox.Show(this, problem, "Turn on Windows Sandbox", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        RefreshAvailability();
    }

    private void RefreshMenu()
    {
        var state = _app.ContextMenu.State(_app.ExePath);
        _menuState.Text = state switch
        {
            ContextMenuState.Added => "Right-click any file and choose \"Open in Windows Sandbox\". On Windows 11 it's under \"Show more options\".",
            ContextMenuState.AddedForAnotherCopy => "The right-click entry points at another copy of this app. Add it again to use this copy.",
            _ => "Not added. Adding it only changes your own settings (no administrator needed), and you can remove it here any time.",
        };
        _menuAdd.Visible = state != ContextMenuState.Added;
        _menuRemove.Visible = state != ContextMenuState.NotAdded;
    }

    private void ChangeMenu(bool add)
    {
        try
        {
            if (add)
            {
                _app.ContextMenu.Add(_app.ExePath);
            }
            else
            {
                _app.ContextMenu.Remove();
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or ArgumentException or System.Security.SecurityException)
        {
            MessageBox.Show(this, ex.Message, "Sandbox Launcher", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        RefreshMenu();
    }

    private async Task PickAndOpenAsync()
    {
        using var dialog = new OpenFileDialog { Title = "Pick a file to open in Windows Sandbox", Filter = "All files (*.*)|*.*" };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        var runForm = await _app.OpenInSandboxAsync(this, dialog.FileName);
        runForm?.Show();
    }

    private void RefreshRuns()
    {
        _runs.BeginUpdate();
        _runs.Items.Clear();
        foreach (var run in _app.Store.ListRuns())
        {
            var stored = _app.Store.Load(run.RunId);
            var result = stored?.Report is { } report
                ? Summary(report)
                : run.Outcome ?? "Waiting for the report…";
            var item = new ListViewItem([_app.Time(run.StartedAt), run.FileName, result]) { Tag = run.RunId };
            _runs.Items.Add(item);
        }

        _runs.EndUpdate();
        _view.Enabled = _delete.Enabled = _runs.SelectedItems.Count == 1;
    }

    private static string Summary(SandboxReport report)
    {
        var highlights = Highlights.For(report);
        var warnings = highlights.Count(h => h.Level == HighlightLevel.Warning);
        var first = highlights.FirstOrDefault(h => h.Level == HighlightLevel.Warning) ?? highlights.FirstOrDefault();
        return warnings > 0 ? $"{warnings} warning{(warnings == 1 ? "" : "s")}: {first?.Text}" : first?.Text ?? "";
    }

    private void ViewSelected()
    {
        if (_runs.SelectedItems.Count != 1 || _runs.SelectedItems[0].Tag is not string id || _app.Store.Load(id) is not { } stored)
        {
            return;
        }

        new RunForm(_app, stored.Run, stored.Report).Show(this);
    }

    private void DeleteSelected()
    {
        if (_runs.SelectedItems.Count != 1 || _runs.SelectedItems[0].Tag is not string id)
        {
            return;
        }

        if (MessageBox.Show(this, "Delete this report?", "Sandbox Launcher", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
        {
            _app.Store.Delete(id);
            RefreshRuns();
        }
    }
}
