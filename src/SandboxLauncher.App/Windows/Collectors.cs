using SandboxLauncher.Core.Tracking;

namespace SandboxLauncher.App.Windows;

public static class Collectors
{
    /// <summary>Every Windows collector, in <see cref="ItemCategory"/> order.</summary>
    public static IReadOnlyList<ISnapshotCollector> All() =>
    [
        new InstalledProgramCollector(),
        new ServiceCollector(ItemCategory.Service),
        new ServiceCollector(ItemCategory.Driver),
        new StartupEntryCollector(),
        new ScheduledTaskCollector(),
        new ShellExtensionCollector(),
        new FileAssociationCollector(),
        new BrowserExtensionCollector(),
        new EnvironmentVariableCollector(),
        new FirewallRuleCollector(),
        new RegistryAreaCollector(),
        new FileSystemCollector(),
    ];
}
