using System.Runtime.InteropServices;
using SandboxLauncher.Core.Agent;

namespace SandboxLauncher.App.Windows;

/// <summary>Reads the process list with parent ids, start times, paths and command lines.</summary>
internal static unsafe class NativeProcesses
{
    private const uint TH32CS_SNAPPROCESS = 0x2;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const int ProcessCommandLineInformation = 60;

    private static readonly Dictionary<(int, DateTimeOffset?), (string? Path, string? CommandLine)> Details = [];

    /// <summary>One sample of every process. Paths and command lines are read once per process and remembered.</summary>
    public static List<ProcessSample> Sample()
    {
        var list = new List<ProcessSample>();
        var snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (snap == -1)
        {
            return list;
        }

        try
        {
            var entry = new PROCESSENTRY32W { dwSize = (uint)sizeof(PROCESSENTRY32W) };
            for (var ok = Process32FirstW(snap, ref entry); ok; ok = Process32NextW(snap, ref entry))
            {
                var pid = (int)entry.th32ProcessID;
                var name = new string(entry.szExeFile);
                var created = CreationTime(pid);
                if (!Details.TryGetValue((pid, created), out var details))
                {
                    details = (ImagePath(pid), CommandLine(pid));
                    Details[(pid, created)] = details;
                }

                list.Add(new ProcessSample(pid, (int)entry.th32ParentProcessID, name, created, details.Path, details.CommandLine));
            }
        }
        finally
        {
            CloseHandle(snap);
        }

        return list;
    }

    private static DateTimeOffset? CreationTime(int pid)
    {
        var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
        if (h == 0)
        {
            return null;
        }

        try
        {
            return GetProcessTimes(h, out var created, out _, out _, out _) && created > 0
                ? DateTimeOffset.FromFileTime(created).ToUniversalTime()
                : null;
        }
        finally
        {
            CloseHandle(h);
        }
    }

    private static string? ImagePath(int pid)
    {
        var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
        if (h == 0)
        {
            return null;
        }

        try
        {
            var buffer = new char[1024];
            var size = (uint)buffer.Length;
            fixed (char* p = buffer)
            {
                return QueryFullProcessImageNameW(h, 0, p, ref size) ? new string(p, 0, (int)size) : null;
            }
        }
        finally
        {
            CloseHandle(h);
        }
    }

    /// <summary>The command line, via NtQueryInformationProcess (Windows 8.1 and later).</summary>
    private static string? CommandLine(int pid)
    {
        var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
        if (h == 0)
        {
            return null;
        }

        try
        {
            var length = 0u;
            NtQueryInformationProcess(h, ProcessCommandLineInformation, null, 0, &length);
            if (length == 0 || length > 1 << 20)
            {
                return null;
            }

            var buffer = new byte[length];
            fixed (byte* b = buffer)
            {
                if (NtQueryInformationProcess(h, ProcessCommandLineInformation, b, length, &length) != 0)
                {
                    return null;
                }

                // The buffer starts with a UNICODE_STRING that points into the same buffer.
                var us = (UNICODE_STRING*)b;
                return us->Buffer == 0 || us->Length == 0 ? null : new string((char*)us->Buffer, 0, us->Length / 2);
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            CloseHandle(h);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct UNICODE_STRING
    {
        public ushort Length;
        public ushort MaximumLength;
        public nint Buffer;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PROCESSENTRY32W
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public nint th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        public fixed char szExeFile[260];
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint CreateToolhelp32Snapshot(uint flags, uint pid);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32FirstW(nint snapshot, ref PROCESSENTRY32W entry);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32NextW(nint snapshot, ref PROCESSENTRY32W entry);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint pid);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessTimes(nint process, out long creation, out long exit, out long kernel, out long user);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(nint process, uint flags, char* name, ref uint size);

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(nint process, int infoClass, void* info, uint length, uint* returnLength);
}
