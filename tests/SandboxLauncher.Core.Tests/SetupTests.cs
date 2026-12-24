using Moq;
using SandboxLauncher.Core.Setup;

namespace SandboxLauncher.Core.Tests;

[TestClass]
public sealed class SandboxAvailabilityTests
{
    private static readonly SandboxFacts Pro = new() { EditionId = "Professional", Build = 26100 };

    [TestMethod]
    public void SandboxInstalledEvenOnHome_Checked_Ready()
    {
        var availability = SandboxAvailability.Check(new SandboxFacts { SandboxInstalled = true, EditionId = "Core", Build = 1000 });

        Assert.AreEqual(SandboxState.Ready, availability.State);
        Assert.IsTrue(availability.IsReady);
        Assert.IsFalse(availability.CanOfferToTurnOn);
    }

    [TestMethod]
    [DataRow("Core")]
    [DataRow("CoreSingleLanguage")]
    [DataRow("corecountryspecific")]
    public void HomeEdition_Checked_ExplainsUpgrade(string edition)
    {
        var availability = SandboxAvailability.Check(Pro with { EditionId = edition });

        Assert.AreEqual(SandboxState.HomeEdition, availability.State);
        Assert.Contains("Pro", availability.Explanation);
        Assert.IsFalse(availability.CanOfferToTurnOn);
    }

    [TestMethod]
    [DataRow("Professional")]
    [DataRow("Enterprise")]
    [DataRow("Education")]
    [DataRow("ServerCore")]
    public void NonHomeEdition_CheckedForHome_IsNotHome(string edition)
    {
        Assert.IsFalse(SandboxAvailability.IsHomeEdition(edition));
    }

    [TestMethod]
    public void BuildBeforeFirstSandboxBuild_Checked_WindowsTooOld()
    {
        Assert.AreEqual(SandboxState.WindowsTooOld, SandboxAvailability.Check(Pro with { Build = SandboxAvailability.FirstBuild - 1 }).State);
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(SandboxAvailability.FirstBuild)]
    public void UnknownOrFirstSandboxBuild_Checked_CanBeTurnedOn(int build)
    {
        Assert.AreEqual(SandboxState.CanBeTurnedOn, SandboxAvailability.Check(Pro with { Build = build }).State);
    }

    [TestMethod]
    public void EnableRequestedBeforeRestart_Checked_RestartNeeded()
    {
        var availability = SandboxAvailability.Check(Pro with { EnableRequestedBeforeRestart = true });

        Assert.AreEqual(SandboxState.RestartNeeded, availability.State);
        Assert.IsFalse(availability.CanOfferToTurnOn);
    }

    [TestMethod]
    public void VirtualizationOffInFirmware_Checked_VirtualizationOffButOffersToTurnOn()
    {
        var availability = SandboxAvailability.Check(Pro with { VirtualizationInFirmware = false });

        Assert.AreEqual(SandboxState.VirtualizationOff, availability.State);
        Assert.IsTrue(availability.CanOfferToTurnOn);
    }

    [TestMethod]
    public void VirtualizationReportedOffButHypervisorRunning_Checked_CanBeTurnedOn()
    {
        var availability = SandboxAvailability.Check(Pro with { VirtualizationInFirmware = false, HypervisorRunning = true });

        Assert.AreEqual(SandboxState.CanBeTurnedOn, availability.State);
        Assert.IsTrue(availability.CanOfferToTurnOn);
    }

    [TestMethod]
    public void ThirtyTwoBitHome_Checked_Not64BitFirst()
    {
        Assert.AreEqual(SandboxState.Not64Bit, SandboxAvailability.Check(Pro with { Is64Bit = false, EditionId = "Core" }).State);
    }

    [TestMethod]
    public void HomeOnOldBuild_Checked_HomeEditionFirst()
    {
        Assert.AreEqual(SandboxState.HomeEdition, SandboxAvailability.Check(Pro with { EditionId = "Core", Build = 17763 }).State);
    }

    [TestMethod]
    public void TurnOnButton_CommandAsked_DismEnablesFeatureWithoutRestart()
    {
        var (program, arguments) = SandboxAvailability.EnableCommand();

        Assert.AreEqual("dism.exe", program);
        Assert.Contains("/featurename:Containers-DisposableClientVM", arguments);
        Assert.Contains("/norestart", arguments);
        Assert.Contains("/online", arguments);
    }
}

[TestClass]
public sealed class ContextMenuTests
{
    private const string Exe = @"C:\Tools\SandboxLauncher.exe";
    private const string ExpectedCommand = @"""C:\Tools\SandboxLauncher.exe"" --open ""%1""";

    private static Mock<IUserRegistry> Registry(string? command = null)
    {
        var registry = new Mock<IUserRegistry>();
        registry.Setup(r => r.GetString(ContextMenu.CommandKeyPath, "")).Returns(command);
        return registry;
    }

    [TestMethod]
    public void ExePath_CommandBuilt_QuotesExeAndPassesFile()
    {
        Assert.AreEqual(ExpectedCommand, ContextMenu.Command(Exe));
    }

    [TestMethod]
    public void FullExePath_Added_WritesVerbIconAndCommand()
    {
        var registry = Registry();

        new ContextMenu(registry.Object).Add(Exe);

        registry.Verify(r => r.SetString(@"Software\Classes\*\shell\SandboxLauncher.Open", "MUIVerb", "Open in Windows Sandbox"));
        registry.Verify(r => r.SetString(@"Software\Classes\*\shell\SandboxLauncher.Open", "Icon", @"""C:\Tools\SandboxLauncher.exe"",0"));
        registry.Verify(r => r.SetString(@"Software\Classes\*\shell\SandboxLauncher.Open\command", "", ExpectedCommand));
        registry.VerifyNoOtherCalls();
    }

    [TestMethod]
    [DataRow("SandboxLauncher.exe")]
    [DataRow(@"Tools\SandboxLauncher.exe")]
    public void RelativeExePath_Added_ThrowsAndWritesNothing(string exe)
    {
        var registry = Registry();

        Assert.ThrowsExactly<ArgumentException>(() => new ContextMenu(registry.Object).Add(exe));

        registry.VerifyNoOtherCalls();
    }

    [TestMethod]
    public void Entry_Removed_DeletesWholeKey()
    {
        var registry = Registry();

        new ContextMenu(registry.Object).Remove();

        registry.Verify(r => r.DeleteTree(ContextMenu.KeyPath), Times.Once);
        registry.VerifyNoOtherCalls();
    }

    [TestMethod]
    public void NoCommandValue_StateChecked_NotAdded()
    {
        Assert.AreEqual(ContextMenuState.NotAdded, new ContextMenu(Registry().Object).State(Exe));
    }

    [TestMethod]
    [DataRow(ExpectedCommand)]
    [DataRow(@"""c:\tools\sandboxlauncher.EXE"" --OPEN ""%1""")]
    public void CommandForThisExe_StateChecked_AddedIgnoringCase(string command)
    {
        Assert.AreEqual(ContextMenuState.Added, new ContextMenu(Registry(command).Object).State(Exe));
    }

    [TestMethod]
    public void CommandForAnotherExe_StateChecked_AddedForAnotherCopy()
    {
        var registry = Registry(@"""D:\Old\SandboxLauncher.exe"" --open ""%1""");

        Assert.AreEqual(ContextMenuState.AddedForAnotherCopy, new ContextMenu(registry.Object).State(Exe));
    }
}
