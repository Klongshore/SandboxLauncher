using SandboxLauncher.Core.Tracking;
using Microsoft.Win32;

namespace SandboxLauncher.App.Windows;

/// <summary>
/// Records the registry areas in <see cref="RegistryAreas.All"/>: values (or, for big trees, subkey names) a
/// program can use to start itself or hook into Windows.
/// </summary>
public sealed class RegistryAreaCollector : ISnapshotCollector
{
    private const int MaxValuesPerKey = 300;
    private const int MaxItemsPerArea = 5000;

    public ItemCategory Category => ItemCategory.RegistryArea;

    public void Collect(ICollectorSink sink, CancellationToken cancellationToken)
    {
        foreach (var area in RegistryAreas.All)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var hive = area.Hive == RegHive.LocalMachine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser;
            using var key = Reg.Open(hive, RegistryView.Registry64, area.Path, sink);
            if (key is null)
            {
                continue;
            }

            var count = 0;
            Walk(area, key, area.FullPath, area.Depth, sink, ref count, cancellationToken);
            if (count >= MaxItemsPerArea)
            {
                sink.Problem($"{area.Name} has more entries than are recorded; only the first {MaxItemsPerArea} were compared.");
            }
        }
    }

    private void Walk(RegistryArea area, RegistryKey key, string fullPath, int depthLeft, ICollectorSink sink, ref int count, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!area.KeysOnly)
        {
            foreach (var name in Reg.ValueNames(key, sink).Take(MaxValuesPerKey))
            {
                if (count++ >= MaxItemsPerArea)
                {
                    return;
                }

                var display = $@"{fullPath}\{(name.Length == 0 ? "(Default)" : name)}";
                sink.Add(Items.New(Category, RegistryAreas.ValueKey(fullPath, name), display)
                    .Set(RegistryAreas.AreaProperty, area.Name)
                    .Set(Props.Value, Reg.Text(key, name) ?? ""));
            }
        }

        if (depthLeft <= 0)
        {
            return;
        }

        foreach (var sub in Reg.SubKeyNames(key, sink))
        {
            var relative = fullPath[(area.FullPath.Length)..].TrimStart('\\');
            var relativeSub = relative.Length == 0 ? sub : relative + "\\" + sub;
            if (area.Skip?.Any(s => s.Equals(relativeSub, StringComparison.OrdinalIgnoreCase)) == true)
            {
                continue;
            }

            var subPath = fullPath + "\\" + sub;
            if (area.KeysOnly)
            {
                if (count++ >= MaxItemsPerArea)
                {
                    return;
                }

                sink.Add(Items.New(Category, RegistryAreas.SubkeyKey(subPath), subPath).Set(RegistryAreas.AreaProperty, area.Name));
            }

            if (depthLeft > 1 || !area.KeysOnly)
            {
                using var child = Reg.OpenSubQuiet(key, sub);
                if (child is not null)
                {
                    Walk(area, child, subPath, depthLeft - 1, sink, ref count, token);
                }
            }
        }
    }
}
