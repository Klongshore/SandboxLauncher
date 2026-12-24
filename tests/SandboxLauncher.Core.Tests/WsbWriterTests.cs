using System.Xml.Linq;
using SandboxLauncher.Core.Sandbox;

namespace SandboxLauncher.Core.Tests;

[TestClass]
public sealed class WsbWriterTests
{
    private static XElement Write(WsbOptions options, IReadOnlyList<MappedFolder>? folders = null, string? logon = null) =>
        XElement.Parse(WsbWriter.ToXml(new WsbConfig(options, folders ?? [], logon)));

    private static string Value(XElement root, string name) => root.Element(name)!.Value;

    [TestMethod]
    public void CautiousOptions_Written_EverythingOffExceptProtectedClient()
    {
        var root = Write(WsbOptions.Cautious);

        var values = new[] { "Networking", "vGPU", "ClipboardRedirection", "AudioInput", "VideoInput", "PrinterRedirection", "ProtectedClient" }
            .Select(n => Value(root, n)).ToArray();

        CollectionAssert.AreEqual(new[] { "Disable", "Disable", "Disable", "Disable", "Disable", "Disable", "Enable" }, values);
        Assert.AreEqual("Configuration", root.Name.LocalName);
    }

    [TestMethod]
    public void EverySwitchFlipped_Written_EachElementFollowsItsOption()
    {
        var options = new WsbOptions
        {
            Networking = true, VirtualGpu = true, Clipboard = true, Microphone = true, Camera = true, Printers = true, ProtectedClient = false,
        };

        var root = Write(options);

        var values = new[] { "Networking", "vGPU", "ClipboardRedirection", "AudioInput", "VideoInput", "PrinterRedirection", "ProtectedClient" }
            .Select(n => Value(root, n)).ToArray();
        CollectionAssert.AreEqual(new[] { "Enable", "Enable", "Enable", "Enable", "Enable", "Enable", "Disable" }, values);
    }

    [TestMethod]
    [DataRow(1024, "2048")]
    [DataRow(2048, "2048")]
    [DataRow(8192, "8192")]
    public void MemorySet_Written_ClampedToMinimum(int memory, string expected)
    {
        var root = Write(new WsbOptions { MemoryInMB = memory });

        Assert.AreEqual(expected, Value(root, "MemoryInMB"));
    }

    [TestMethod]
    public void NoMemoryNoFoldersNoCommand_Written_ThoseElementsLeftOut()
    {
        var root = Write(WsbOptions.Cautious);

        Assert.IsNull(root.Element("MemoryInMB"));
        Assert.IsNull(root.Element("MappedFolders"));
        Assert.IsNull(root.Element("LogonCommand"));
    }

    [TestMethod]
    public void TwoFolders_Written_EachMappedWithItsReadOnlyFlag()
    {
        var root = Write(WsbOptions.Cautious,
        [
            new MappedFolder(@"C:\run\job", @"C:\SandboxLauncher\job", ReadOnly: true),
            new MappedFolder(@"C:\run\out", @"C:\SandboxLauncher\out", ReadOnly: false),
        ]);

        var mapped = root.Element("MappedFolders")!.Elements("MappedFolder")
            .Select(m => (Value(m, "HostFolder"), Value(m, "SandboxFolder"), Value(m, "ReadOnly")))
            .ToArray();
        CollectionAssert.AreEqual(
            new[] { (@"C:\run\job", @"C:\SandboxLauncher\job", "true"), (@"C:\run\out", @"C:\SandboxLauncher\out", "false") },
            mapped);
    }

    [TestMethod]
    public void LogonCommand_Written_InsideCommandElement()
    {
        var root = Write(WsbOptions.Cautious, logon: @"""C:\app\x.exe"" --agent");

        Assert.AreEqual(@"""C:\app\x.exe"" --agent", root.Element("LogonCommand")!.Element("Command")!.Value);
    }

    [TestMethod]
    public void AmpersandInPathAndAngleBracketInCommand_Written_EscapedAndReadBackUnchanged()
    {
        var xml = WsbWriter.ToXml(new WsbConfig(WsbOptions.Cautious,
            [new MappedFolder(@"C:\Tom & Jerry", @"C:\in", ReadOnly: true)],
            "cmd /c echo a<b && exit"));

        var root = XElement.Parse(xml);

        Assert.Contains("Tom &amp; Jerry", xml);
        Assert.Contains("a&lt;b &amp;&amp; exit", xml);
        Assert.AreEqual(@"C:\Tom & Jerry", Value(root.Element("MappedFolders")!.Element("MappedFolder")!, "HostFolder"));
        Assert.AreEqual("cmd /c echo a<b && exit", root.Element("LogonCommand")!.Element("Command")!.Value);
    }

    [TestMethod]
    public void RelativeHostFolder_Written_Throws()
    {
        var config = new WsbConfig(WsbOptions.Cautious, [new MappedFolder(@"run\job", @"C:\job", ReadOnly: true)], null);

        Assert.ThrowsExactly<ArgumentException>(() => WsbWriter.ToXml(config));
    }

    [TestMethod]
    public void RelativeSandboxFolder_Written_Throws()
    {
        var config = new WsbConfig(WsbOptions.Cautious, [new MappedFolder(@"C:\run\job", "job", ReadOnly: true)], null);

        Assert.ThrowsExactly<ArgumentException>(() => WsbWriter.ToXml(config));
    }

    [TestMethod]
    public void TwoFoldersMappedToSameSandboxFolderInDifferentCase_Written_Throws()
    {
        var config = new WsbConfig(WsbOptions.Cautious,
        [
            new MappedFolder(@"C:\a", @"C:\SandboxLauncher\in", ReadOnly: true),
            new MappedFolder(@"C:\b", @"c:\sandboxlauncher\IN\", ReadOnly: true),
        ], null);

        Assert.ThrowsExactly<ArgumentException>(() => WsbWriter.ToXml(config));
    }

    [TestMethod]
    [DataRow("run.exe\r\nformat c:")]
    [DataRow("run.exe\nformat c:")]
    public void MultiLineLogonCommand_Written_Throws(string command)
    {
        var config = new WsbConfig(WsbOptions.Cautious, [], command);

        Assert.ThrowsExactly<ArgumentException>(() => WsbWriter.ToXml(config));
    }
}
