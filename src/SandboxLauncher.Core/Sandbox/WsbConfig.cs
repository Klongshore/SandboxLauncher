using System.Text;
using System.Xml;

namespace SandboxLauncher.Core.Sandbox;

/// <summary>A host folder that shows up inside the sandbox.</summary>
public sealed record MappedFolder(string HostFolder, string SandboxFolder, bool ReadOnly);

/// <summary>Everything that goes into a .wsb file.</summary>
public sealed record WsbConfig(WsbOptions Options, IReadOnlyList<MappedFolder> Folders, string? LogonCommand);

/// <summary>Writes .wsb files (the XML that Windows Sandbox reads to set itself up).</summary>
public static class WsbWriter
{
    public const int MinimumMemoryInMB = 2048;

    public static string ToXml(WsbConfig config)
    {
        Validate(config);

        var settings = new XmlWriterSettings
        {
            Indent = true,
            OmitXmlDeclaration = true,
            Encoding = new UTF8Encoding(false),
        };
        var text = new StringBuilder();
        using (var xml = XmlWriter.Create(text, settings))
        {
            var o = config.Options;
            xml.WriteStartElement("Configuration");
            xml.WriteElementString("Networking", Switch(o.Networking));
            xml.WriteElementString("vGPU", Switch(o.VirtualGpu));
            xml.WriteElementString("ClipboardRedirection", Switch(o.Clipboard));
            xml.WriteElementString("AudioInput", Switch(o.Microphone));
            xml.WriteElementString("VideoInput", Switch(o.Camera));
            xml.WriteElementString("PrinterRedirection", Switch(o.Printers));
            xml.WriteElementString("ProtectedClient", Switch(o.ProtectedClient));
            if (o.MemoryInMB is { } memory)
            {
                xml.WriteElementString("MemoryInMB", Math.Max(memory, MinimumMemoryInMB).ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            if (config.Folders.Count > 0)
            {
                xml.WriteStartElement("MappedFolders");
                foreach (var folder in config.Folders)
                {
                    xml.WriteStartElement("MappedFolder");
                    xml.WriteElementString("HostFolder", folder.HostFolder);
                    xml.WriteElementString("SandboxFolder", folder.SandboxFolder);
                    xml.WriteElementString("ReadOnly", folder.ReadOnly ? "true" : "false");
                    xml.WriteEndElement();
                }

                xml.WriteEndElement();
            }

            if (!string.IsNullOrEmpty(config.LogonCommand))
            {
                xml.WriteStartElement("LogonCommand");
                xml.WriteElementString("Command", config.LogonCommand);
                xml.WriteEndElement();
            }

            xml.WriteEndElement();
        }

        return text.ToString();
    }

    private static string Switch(bool on) => on ? "Enable" : "Disable";

    private static void Validate(WsbConfig config)
    {
        foreach (var folder in config.Folders)
        {
            if (!WindowsPaths.IsFullyQualified(folder.HostFolder))
            {
                throw new ArgumentException($"The host folder '{folder.HostFolder}' must be a full path like C:\\Folder.");
            }

            if (!WindowsPaths.IsFullyQualified(folder.SandboxFolder))
            {
                throw new ArgumentException($"The sandbox folder '{folder.SandboxFolder}' must be a full path like C:\\Folder.");
            }
        }

        var sandboxFolders = config.Folders.Select(f => WindowsPaths.Normalize(f.SandboxFolder)).ToList();
        if (sandboxFolders.Distinct(StringComparer.OrdinalIgnoreCase).Count() != sandboxFolders.Count)
        {
            throw new ArgumentException("Two host folders are mapped to the same sandbox folder.");
        }

        if (config.LogonCommand is { } command && command.IndexOfAny(['\r', '\n']) >= 0)
        {
            throw new ArgumentException("The logon command must be a single line.");
        }
    }
}
