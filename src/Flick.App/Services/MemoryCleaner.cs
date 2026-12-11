using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Flick.Native;
using Microsoft.Win32.SafeHandles;

namespace Flick.Services;

/// <summary>
/// 温和清理收缩当前用户的进程工作集，高级档位由计划任务调用。
/// </summary>
internal static class MemoryCleaner
{
    public const string Gentle = "gentle";
    public const string Standard = "standard";
    public const string Thorough = "thorough";
    public const string Extreme = "extreme";

    public static bool RequiresElevation(string mode) => mode is Standard or Thorough or Extreme;

    private const int SystemMemoryListInformation = 80;
    private const int MemoryEmptyWorkingSets = 2;
    private const int MemoryFlushModifiedList = 3;
    private const int MemoryPurgeStandbyList = 4;
    private const int MemoryPurgeLowPriorityStandbyList = 5;
    private const uint TokenQuery = 0x0008;
    private const uint TokenAdjustPrivileges = 0x0020;

    public sealed record Step(string Name, string? Error = null, int? Processes = null, long? WorkingSetBytes = null);
    public sealed record Result(ulong? AvailableBefore, long? ReleasedBytes, Step[] Steps);

    /// <summary>这些进程不动：系统关键进程 + 桌面外壳（清了会引起重绘）。</summary>
    private static readonly HashSet<string> Skip = new(StringComparer.OrdinalIgnoreCase)
    {
        "Idle", "System", "Registry", "Memory Compression", "Secure System",
        "smss", "csrss", "wininit", "winlogon", "services", "lsass", "lsm",
        "dwm", "explorer", "fontdrvhost", "audiodg", "spoolsv", "sihost", "ctfmon"
    };

    public static Result RunGentle(int foregroundPid)
    {
        using var identity = WindowsIdentity.GetCurrent();
        return Clean(Gentle, Environment.ProcessId, foregroundPid, identity.User);
    }

    public static Result? RunElevated(string mode, int parentPid, int foregroundPid, SecurityIdentifier user)
    {
        var parent = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_INFORMATION, false, parentPid);
        if (parent == IntPtr.Zero) return null;
        try
        {
            return ProcessUser(parent) is { } owner && user.Equals(owner)
                ? Clean(mode, parentPid, foregroundPid, user) : null;
        }
        finally { NativeMethods.CloseHandle(parent); }
    }

    private static Result Clean(string mode, int parentPid, int foregroundPid, SecurityIdentifier? user)
    {
        var before = AvailableBytes();
        var steps = new List<Step> { Trim(parentPid, foregroundPid, user) };
        if (RequiresElevation(mode))
        {
            var profile = EnablePrivilege("SeProfileSingleProcessPrivilege");
            steps.Add(MemoryList("MemoryPurgeLowPriorityStandbyList", MemoryPurgeLowPriorityStandbyList, profile));
            if (mode is Thorough or Extreme)
            {
                steps.Add(MemoryList("MemoryEmptyWorkingSets", MemoryEmptyWorkingSets, profile));
                steps.Add(MemoryList("MemoryFlushModifiedList", MemoryFlushModifiedList, profile));
                steps.Add(FlushFileCache());
            }
            if (mode == Extreme)
                steps.Add(MemoryList("MemoryPurgeStandbyList", MemoryPurgeStandbyList, profile));
        }

        var after = AvailableBytes();
        var released = before is { } start && after is { } end ? (long?)Math.Max(0, (long)end - (long)start) : null;
        return new Result(before, released, steps.ToArray());
    }

    private static Step Trim(int parentPid, int foregroundPid, SecurityIdentifier? user)
    {
        const long minWorkingSet = 24L * 1024 * 1024;
        const string operation = "EmptyWorkingSet";
        if (user is null) return new Step(operation, "无法读取当前用户 SID");
        long total = 0;
        var count = 0;

        Process[] all;
        try { all = Process.GetProcesses(); }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            return new Step(operation, e.Message);
        }

        foreach (var p in all)
        {
            try
            {
                if (p.Id is 0 or 4) continue;
                if (p.Id == parentPid || p.Id == Environment.ProcessId || p.Id == foregroundPid) continue;
                if (Skip.Contains(p.ProcessName)) continue;

                var h = NativeMethods.OpenProcess(
                    NativeMethods.PROCESS_SET_QUOTA | NativeMethods.PROCESS_QUERY_INFORMATION,
                    false, p.Id);
                if (h == IntPtr.Zero) continue;        // 受保护进程，跳过

                try
                {
                    if (WorkingSet(h) is not { } ws || ws < minWorkingSet
                        || ProcessUser(h) is not { } owner || !user.Equals(owner)) continue;
                    if (NativeMethods.EmptyWorkingSet(h))
                    {
                        if (WorkingSet(h) is { } remaining)
                            total += Math.Max(0, ws - remaining);
                        count++;
                    }
                }
                finally { NativeMethods.CloseHandle(h); }
            }
            catch { /* 枚举途中进程可能已经退出 */ }
            finally { p.Dispose(); }
        }

        return new Step(operation, Processes: count, WorkingSetBytes: total);
    }

    private static long? WorkingSet(IntPtr h)
    {
        var c = new NativeMethods.PROCESS_MEMORY_COUNTERS
        {
            cb = (uint)Marshal.SizeOf<NativeMethods.PROCESS_MEMORY_COUNTERS>()
        };
        return NativeMethods.GetProcessMemoryInfo(h, ref c, c.cb) ? (long)c.WorkingSetSize : null;
    }

    private static SecurityIdentifier? ProcessUser(IntPtr process)
    {
        if (!OpenProcessToken(process, TokenQuery, out var token)) return null;
        using (token)
        using (var identity = new WindowsIdentity(token.DangerousGetHandle()))
            return identity.User;
    }

    private static ulong? AvailableBytes()
    {
        var status = new NativeMethods.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<NativeMethods.MEMORYSTATUSEX>() };
        return NativeMethods.GlobalMemoryStatusEx(ref status) ? status.ullAvailPhys : null;
    }

    private static Step MemoryList(string name, int command, string? privilegeError)
    {
        if (privilegeError is not null) return new Step(name, privilegeError);
        var status = NtSetSystemInformation(SystemMemoryListInformation, ref command, sizeof(int));
        return new Step(name, status >= 0 ? null : $"NTSTATUS 0x{status:X8}");
    }

    private static Step FlushFileCache()
    {
        const string name = "SetSystemFileCacheSize";
        var error = EnablePrivilege("SeIncreaseQuotaPrivilege");
        if (error is not null) return new Step(name, error);
        var all = nuint.MaxValue;
        return new Step(name, SetSystemFileCacheSize(all, all, 0) ? null : $"Win32 {Marshal.GetLastWin32Error()}");
    }

    private static string? EnablePrivilege(string name)
    {
        if (!OpenProcessToken(GetCurrentProcess(), TokenAdjustPrivileges | TokenQuery, out var token))
            return $"{name}: Win32 {Marshal.GetLastWin32Error()}";
        using (token)
        {
            if (!LookupPrivilegeValue(null, name, out var luid))
                return $"{name}: Win32 {Marshal.GetLastWin32Error()}";
            var state = new TokenPrivileges { Count = 1, Luid = luid, Attributes = 2 };
            var adjusted = AdjustTokenPrivileges(token, false, ref state, 0, IntPtr.Zero, IntPtr.Zero);
            var error = Marshal.GetLastWin32Error();
            // Windows can return true with ERROR_NOT_ALL_ASSIGNED.
            return adjusted && error == 0 ? null : $"{name}: Win32 {error}";
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Luid
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TokenPrivileges
    {
        public uint Count;
        public Luid Luid;
        public uint Attributes;
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out SafeAccessTokenHandle token);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool LookupPrivilegeValue(string? system, string name, out Luid luid);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool AdjustTokenPrivileges(SafeAccessTokenHandle token, bool disableAll,
        ref TokenPrivileges state, uint size, IntPtr previousState, IntPtr returnLength);

    [DllImport("ntdll.dll")]
    private static extern int NtSetSystemInformation(int infoClass, ref int info, int length);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetSystemFileCacheSize(nuint minimum, nuint maximum, uint flags);
}
