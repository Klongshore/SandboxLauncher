using SandboxLauncher.Core.Reports;
using SandboxLauncher.Core.Sandbox;
using SandboxLauncher.Core.Storage;

namespace SandboxLauncher.App.Ui;

/// <summary>Asks how to open one file: network, graphics, clipboard and so on.</summary>
internal sealed class LaunchForm : Form
{
    private readonly CheckBox _network = Box("Networking: let the file reach the internet");
    private readonly CheckBox _gpu = Box("Share the graphics card (faster video, less isolated)");
    private readonly CheckBox _clipboard = Box("Copy and paste between your PC and the sandbox");
    private readonly CheckBox _mic = Box("Microphone");
    private readonly CheckBox _camera = Box("Camera");
    private readonly CheckBox _printers = Box("Printers");
    private readonly CheckBox _protected = Box("Protected mode (extra isolation, slightly slower to start)");
    private readonly CheckBox _shareFolder = Box("Show the file's whole folder to the sandbox (read-only), for installers that need files next to them");
    private readonly CheckBox _downloads = Box("Run it from the sandbox's Downloads folder, like a fresh download");
    private readonly CheckBox _autoFinish = Box("Write the report by itself once everything the file started has closed");
    private readonly TextBox _arguments = new() { Width = 420 };
    private readonly CheckBox _remember = Box("Remember these choices for next time");
    private readonly LauncherSettings _settings;

    public LaunchForm(string filePath, LauncherSettings settings)
    {
        _settings = settings;
        Text = "Open in Windows Sandbox";
        Icon = AppIcon.Value;
        Font = SystemFonts.MessageBoxFont;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        FilePath = filePath;

        var o = settings.Options;
        _network.Checked = o.Networking;
        _gpu.Checked = o.VirtualGpu;
        _clipboard.Checked = o.Clipboard;
        _mic.Checked = o.Microphone;
        _camera.Checked = o.Camera;
        _printers.Checked = o.Printers;
        _protected.Checked = o.ProtectedClient;
        _shareFolder.Checked = settings.ShareWholeFolder;
        _downloads.Checked = settings.CopyToDownloads;
        _autoFinish.Checked = settings.AutoFinish;

        var info = new FileInfo(filePath);
        var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Padding = new Padding(12), WrapContents = false, MaximumSize = new Size(640, 0) };
        flow.Controls.Add(new Label { Text = info.Name, AutoSize = true, Font = new Font(Font.FontFamily, Font.Size + 2, FontStyle.Bold) });
        flow.Controls.Add(new Label { Text = $"{info.DirectoryName}  ·  {(info.Exists ? ReportRenderer.Size(info.Length) : "missing")}", AutoSize = true, ForeColor = SystemColors.GrayText, MaximumSize = new Size(600, 0) });
        flow.Controls.Add(Heading("Sandbox"));
        flow.Controls.AddRange([_network, _gpu, _clipboard, _mic, _camera, _printers, _protected]);
        flow.Controls.Add(Heading("The file"));
        flow.Controls.AddRange([_shareFolder, _downloads, _autoFinish]);
        flow.Controls.Add(new Label { Text = "Arguments (optional):", AutoSize = true, Margin = new Padding(3, 8, 3, 0) });
        flow.Controls.Add(_arguments);
        flow.Controls.Add(new Label
        {
            Text = "Everything in the sandbox is thrown away when you close it. Only the report comes back to your PC.",
            AutoSize = true,
            MaximumSize = new Size(600, 0),
            Margin = new Padding(3, 10, 3, 3),
        });
        flow.Controls.Add(_remember);

        var ok = new Button { Text = "Open in Windows Sandbox", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        flow.Controls.Add(buttons);
        Controls.Add(flow);
        AcceptButton = ok;
        CancelButton = cancel;
        _network.CheckedChanged += (_, _) =>
        {
            if (_network.Checked)
            {
                MessageBox.Show(this, "With networking on, the file can reach the internet and your home network from the sandbox. " +
                    "Leave it off for files you don't trust unless they need it.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        };
        FormClosing += (_, e) =>
        {
            if (DialogResult == DialogResult.OK && _arguments.Text.IndexOfAny(['\r', '\n']) >= 0)
            {
                e.Cancel = true;
            }
        };
    }

    public string FilePath { get; }

    public LaunchRequest Request => new()
    {
        FilePath = FilePath,
        Options = Options,
        ShareWholeFolder = _shareFolder.Checked,
        CopyToDownloads = _downloads.Checked,
        AutoFinish = _autoFinish.Checked,
        QuietSecondsBeforeFinish = _settings.QuietSecondsBeforeFinish,
        Arguments = _arguments.Text.Trim(),
    };

    public bool RememberChoices => _remember.Checked;

    private WsbOptions Options => new()
    {
        Networking = _network.Checked,
        VirtualGpu = _gpu.Checked,
        Clipboard = _clipboard.Checked,
        Microphone = _mic.Checked,
        Camera = _camera.Checked,
        Printers = _printers.Checked,
        ProtectedClient = _protected.Checked,
        MemoryInMB = _settings.Options.MemoryInMB,
    };

    public void ApplyTo(LauncherSettings settings)
    {
        settings.Options = Options;
        settings.ShareWholeFolder = _shareFolder.Checked;
        settings.CopyToDownloads = _downloads.Checked;
        settings.AutoFinish = _autoFinish.Checked;
    }

    private static CheckBox Box(string text) => new() { Text = text, AutoSize = true, MaximumSize = new Size(600, 0) };

    private static Label Heading(string text) => new() { Text = text, AutoSize = true, Font = new Font(SystemFonts.MessageBoxFont!, FontStyle.Bold), Margin = new Padding(3, 10, 3, 2) };
}
