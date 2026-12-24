using System.Net;

namespace SandboxLauncher.Core.Agent;

public enum NetworkKind
{
    /// <summary>Looked up a name, like example.com.</summary>
    NameLookup,

    /// <summary>Tried to open a TCP connection.</summary>
    Connection,

    /// <summary>Sent a UDP packet.</summary>
    UdpSend,

    /// <summary>Waited for incoming connections on a port.</summary>
    Listening,
}

public sealed class NetworkRecord
{
    public required NetworkKind Kind { get; init; }

    /// <summary>The name looked up, or the address contacted. Empty for listening.</summary>
    public required string Target { get; init; }
    public int Port { get; init; }
    public required string ProcessName { get; init; }
    public int Pid { get; init; }
    public required DateTimeOffset FirstSeen { get; init; }
    public int Count { get; set; } = 1;

    /// <summary>True when a lookup returned an answer or a connection was established; null when unknown.</summary>
    public bool? Succeeded { get; set; }
}

/// <summary>Network activity, one line per program, kind, target and port.</summary>
public sealed class NetworkLog(int maxRecords = 5000)
{
    private readonly Dictionary<(NetworkKind, string, int, string), NetworkRecord> _records = [];
    private readonly object _lock = new();

    public bool Truncated { get; private set; }

    public void Add(NetworkKind kind, string target, int port, int pid, string processName, DateTimeOffset at, bool? succeeded = null)
    {
        target = target.Trim().TrimEnd('.');
        if (kind != NetworkKind.Listening && (target.Length == 0 || IsLocal(target)))
        {
            return;
        }

        lock (_lock)
        {
            var key = (kind, target.ToLowerInvariant(), port, processName.ToLowerInvariant());
            if (_records.TryGetValue(key, out var record))
            {
                record.Count++;
                if (succeeded == true || record.Succeeded is null)
                {
                    record.Succeeded = succeeded ?? record.Succeeded;
                }

                return;
            }

            if (_records.Count >= maxRecords)
            {
                Truncated = true;
                return;
            }

            _records[key] = new NetworkRecord
            {
                Kind = kind,
                Target = target,
                Port = port,
                Pid = pid,
                ProcessName = processName,
                FirstSeen = at,
                Succeeded = succeeded,
            };
        }
    }

    public IReadOnlyList<NetworkRecord> Records()
    {
        lock (_lock)
        {
            return _records.Values.OrderBy(r => r.FirstSeen).ToList();
        }
    }

    /// <summary>Loopback, unspecified, link-local and multicast addresses, and "localhost", which aren't the internet.</summary>
    public static bool IsLocal(string target)
    {
        if (target.Equals("localhost", StringComparison.OrdinalIgnoreCase) || target.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
            || target.Equals("wpad", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!IPAddress.TryParse(target, out var ip))
        {
            return false;
        }

        if (ip.IsIPv4MappedToIPv6)
        {
            ip = ip.MapToIPv4();
        }

        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) || ip.Equals(IPAddress.IPv6None)
            || ip.IsIPv6LinkLocal || ip.IsIPv6Multicast)
        {
            return true;
        }

        var b = ip.GetAddressBytes();
        return b.Length == 4 && (b[0] == 169 && b[1] == 254 || b[0] >= 224 || b[0] == 0);
    }
}
