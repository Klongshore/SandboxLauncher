using System.Net;
using System.Runtime.InteropServices;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;
using SandboxLauncher.Core.Agent;

namespace SandboxLauncher.App.Windows;

/// <summary>Reads Windows' TCP connection table with the owning process of each connection.</summary>
internal static unsafe class TcpTable
{
    private const int AF_INET = 2;
    private const int AF_INET6 = 23;
    private const int TCP_TABLE_OWNER_PID_ALL = 5;
    private const uint StateListen = 2;
    private const uint StateSynSent = 3;
    private const uint StateEstablished = 5;

    public sealed record Row(IPAddress Remote, int RemotePort, int LocalPort, int Pid, bool Listening, bool Established);

    public static List<Row> Read()
    {
        var rows = new List<Row>();
        Read(AF_INET, rows);
        Read(AF_INET6, rows);
        return rows;
    }

    private static void Read(int family, List<Row> rows)
    {
        var size = 0;
        GetExtendedTcpTable(null, ref size, false, family, TCP_TABLE_OWNER_PID_ALL, 0);
        if (size <= 0)
        {
            return;
        }

        var buffer = new byte[size + 4096];
        size = buffer.Length;
        fixed (byte* b = buffer)
        {
            if (GetExtendedTcpTable(b, ref size, false, family, TCP_TABLE_OWNER_PID_ALL, 0) != 0)
            {
                return;
            }

            var count = *(uint*)b;
            if (family == AF_INET)
            {
                // MIB_TCPROW_OWNER_PID: state, local addr, local port, remote addr, remote port, pid (6 x 4 bytes).
                var row = (uint*)(b + 4);
                for (var i = 0; i < count; i++, row += 6)
                {
                    Add(rows, row[0], new IPAddress(row[3]), Port(row[4]), Port(row[2]), (int)row[5]);
                }
            }
            else
            {
                // MIB_TCP6ROW_OWNER_PID: local addr[16], local scope, local port, remote addr[16], remote scope,
                // remote port, state, pid = 56 bytes.
                var row = b + 4;
                for (var i = 0; i < count; i++, row += 56)
                {
                    var remote = new IPAddress(new ReadOnlySpan<byte>(row + 24, 16));
                    var u = (uint*)row;
                    Add(rows, u[12], remote, Port(u[11]), Port(u[5]), (int)u[13]);
                }
            }
        }
    }

    private static void Add(List<Row> rows, uint state, IPAddress remote, int remotePort, int localPort, int pid)
    {
        if (state is StateListen or StateSynSent or StateEstablished)
        {
            rows.Add(new Row(remote, remotePort, localPort, pid, state == StateListen, state == StateEstablished));
        }
    }

    /// <summary>Ports are stored in network byte order in the low 16 bits.</summary>
    private static int Port(uint raw) => (int)(((raw & 0xFF) << 8) | ((raw >> 8) & 0xFF));

    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedTcpTable(byte* table, ref int size, [MarshalAs(UnmanagedType.Bool)] bool order, int family, int tableClass, uint reserved);
}

/// <summary>
/// Name lookups and connection attempts from Windows' own event tracing (ETW). This sees attempts even when the
/// sandbox has no network, where the connection table never shows them. Needs administrator rights, which the
/// sandbox account has.
/// </summary>
internal sealed class EtwNetworkWatcher(NetworkLog log, Func<int, string> processName) : IDisposable
{
    private const string SessionName = "SandboxLauncher-Network";
    private static readonly Guid DnsClient = new("1C95126E-7EEA-49A9-A3FE-A378B03DDB4D");
    private static readonly Guid KernelNetwork = new("7DD42A49-5329-4832-8DFD-43D979153A88");
    private const ulong KeywordIpv4 = 0x10;
    private const ulong KeywordIpv6 = 0x20;

    private TraceEventSession? _session;

    public string? Problem { get; private set; }

    public bool Running => _session is not null && Problem is null;

    public void Start()
    {
        try
        {
            if (TraceEventSession.IsElevated() != true)
            {
                Problem = "Name lookups and connection attempts weren't traced, because the helper didn't have administrator rights.";
                return;
            }

            _session = new TraceEventSession(SessionName) { StopOnDispose = true };
            _session.EnableProvider(DnsClient, TraceEventLevel.Verbose, ulong.MaxValue);
            _session.EnableProvider(KernelNetwork, TraceEventLevel.Informational, KeywordIpv4 | KeywordIpv6);
            _session.Source.AllEvents += OnEvent;
            var thread = new Thread(() =>
            {
                try
                {
                    _session.Source.Process();
                }
                catch (Exception ex)
                {
                    Problem = $"Windows stopped sending network events: {ex.Message}";
                }
            })
            { IsBackground = true, Name = "Network events" };
            thread.Start();
        }
        catch (Exception ex)
        {
            _session?.Dispose();
            _session = null;
            Problem = $"Windows wouldn't trace name lookups and connection attempts: {ex.Message}";
        }
    }

    private unsafe void OnEvent(TraceEvent data)
    {
        try
        {
            if (data.ProviderGuid == DnsClient)
            {
                OnDns(data);
            }
            else if (data.ProviderGuid == KernelNetwork)
            {
                OnKernelNetwork(data);
            }
        }
        catch
        {
            // One odd event must never stop the watch.
        }
    }

    // DNS client 3006 = query started, 3008 = query finished. Both start with the name as a UTF-16 string;
    // 3008 then has the type (4 bytes), options (8 bytes) and status (4 bytes, 0 = answered).
    private unsafe void OnDns(TraceEvent data)
    {
        var id = (int)data.ID;
        if (id is not (3006 or 3008) || data.EventDataLength < 4)
        {
            return;
        }

        var start = (char*)data.DataStart;
        var maxChars = data.EventDataLength / 2;
        var len = 0;
        while (len < maxChars && start[len] != '\0')
        {
            len++;
        }

        var name = new string(start, 0, len);
        if (name.Length == 0)
        {
            return;
        }

        bool? answered = null;
        var statusOffset = (len + 1) * 2 + 4 + 8;
        if (id == 3008 && statusOffset + 4 <= data.EventDataLength)
        {
            answered = *(uint*)((byte*)data.DataStart + statusOffset) == 0;
        }

        log.Add(NetworkKind.NameLookup, name, 0, data.ProcessID, processName(data.ProcessID), DateTimeOffset.UtcNow, id == 3008 ? answered : null);
    }

    // Kernel-Network payloads start with PID, size, destination address, source address, destination port.
    // 12 = TCP connect (IPv4), 28 = TCP connect (IPv6), 42 = UDP send (IPv4), 58 = UDP send (IPv6).
    private unsafe void OnKernelNetwork(TraceEvent data)
    {
        var id = (int)data.ID;
        var v6 = id is 28 or 58;
        if (id is not (12 or 28 or 42 or 58))
        {
            return;
        }

        var addrSize = v6 ? 16 : 4;
        if (data.EventDataLength < 8 + addrSize * 2 + 2)
        {
            return;
        }

        var b = (byte*)data.DataStart;
        var pid = (int)*(uint*)b;
        var address = new IPAddress(new ReadOnlySpan<byte>(b + 8, addrSize));
        var portRaw = *(ushort*)(b + 8 + addrSize * 2);
        var port = (portRaw >> 8) | ((portRaw & 0xFF) << 8);
        var kind = id is 12 or 28 ? NetworkKind.Connection : NetworkKind.UdpSend;
        log.Add(kind, address.ToString(), port, pid, processName(pid), DateTimeOffset.UtcNow);
    }

    public void Dispose()
    {
        _session?.Dispose();
        _session = null;
    }
}

/// <summary>Follows file changes on every fixed drive.</summary>
internal sealed class FileActivityWatcher(FileActivityLog log) : IDisposable
{
    private readonly List<FileSystemWatcher> _watchers = [];

    public List<string> Problems { get; } = [];

    public void Start()
    {
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
        {
            try
            {
                var w = new FileSystemWatcher(drive.RootDirectory.FullName)
                {
                    IncludeSubdirectories = true,
                    InternalBufferSize = 64 * 1024,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                };
                w.Created += (_, e) => log.Add(FileEventKind.Created, e.FullPath, DateTimeOffset.UtcNow);
                w.Changed += (_, e) => log.Add(FileEventKind.Changed, e.FullPath, DateTimeOffset.UtcNow);
                w.Deleted += (_, e) => log.Add(FileEventKind.Deleted, e.FullPath, DateTimeOffset.UtcNow);
                w.Renamed += (_, e) => log.Add(FileEventKind.Renamed, e.FullPath, DateTimeOffset.UtcNow, e.OldFullPath);
                w.Error += (_, _) => log.Overflowed();
                w.EnableRaisingEvents = true;
                _watchers.Add(w);
            }
            catch (Exception ex)
            {
                Problems.Add($"Couldn't follow file changes on {drive.Name}: {ex.Message}");
            }
        }
    }

    public void Dispose()
    {
        foreach (var w in _watchers)
        {
            w.Dispose();
        }

        _watchers.Clear();
    }
}
