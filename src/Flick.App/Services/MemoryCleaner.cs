using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.Json;
using Flick.Native;
using Microsoft.Win32.SafeHandles;

namespace Flick.Services;

/// <summary>
/// 温和清理沿用逐进程收缩工作集，两个系统级档位由一次性提权实例执行。
/// </summary>
internal static class MemoryCleaner
{
    public const string Gentle = "gentle";
    public const string Standard = "standard";
    public const string Thorough = "thorough";

    private const int SystemMemoryListInformation = 80;
    private const int MemoryEmptyWorkingSets = 2;
    private const int MemoryFlushModifiedList = 3;
    private const int MemoryPurgeStandbyList = 4;
    private const int MemoryPurgeLowPriorityStandbyList = 5;
    private const int ErrorCancelled = 1223;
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

    public static async Task<Result?> RunAsync(string mode, int foregroundPid)
    {
        if (mode == Gentle)
        {
            using var identity = WindowsIdentity.GetCurrent();
            return Clean(mode, Environment.ProcessId, foregroundPid, identity.User);
        }
        if (mode is not (Standard or Thorough)) throw new ArgumentOutOfRangeException(nameof(mode));

        var resultPath = Path.Combine(Path.GetTempPath(), $"Flick-clean-{Guid.NewGuid():N}.json");
        try
        {
            var start = new ProcessStartInfo
            {
                FileName = Environment.ProcessPath ?? throw new InvalidOperationException("找不到 FLICK 可执行文件"),
                UseShellExecute = true,
                Verb = "runas",
            };
            foreach (var argument in new[]
            {
                "--clean", mode, "--result", resultPath,
                "--parent", Environment.ProcessId.ToString(), "--foreground", foregroundPid.ToString()
            })
                start.ArgumentList.Add(argument);

            using var process = Process.Start(start) ?? throw new InvalidOperationException("无法启动提权实例");
            await process.WaitForExitAsync().ConfigureAwait(false);
            if (process.ExitCode != 0) throw new InvalidOperationException($"提权实例退出码 {process.ExitCode}");
            using var file = File.OpenRead(resultPath);
            return JsonSerializer.Deserialize<Result>(file) ?? throw new JsonException("缺少清理结果");
        }
        catch (Win32Exception e) when (e.NativeErrorCode == ErrorCancelled)
        {
            return null;
        }
        finally
        {
            try { File.Delete(resultPath); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public static int RunWorker(string[] args)
    {
        if (args.Length is not (4 or 8) || args[1] is not (Standard or Thorough)
            || args[2] != "--result" || !Path.IsPathFullyQualified(args[3]))
            return 2;

        var parentPid = Environment.ProcessId;
        var hwnd = NativeMethods.GetForegroundWindow();
        NativeMethods.GetWindowThreadProcessId(hwnd, out var activePid);
        var foregroundPid = (int)activePid;
        if (args.Length == 8 &&
            (args[4] != "--parent" || !int.TryParse(args[5], out parentPid) || parentPid <= 0
                || args[6] != "--foreground" || !int.TryParse(args[7], out foregroundPid)))
            return 2;

        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) return 740;

            var parent = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_INFORMATION, false, parentPid);
            if (parent == IntPtr.Zero) return 5;
            SecurityIdentifier? user;
            try { user = ProcessUser(parent); }
            finally { NativeMethods.CloseHandle(parent); }
            if (user is null) return 5;

            using var file = new FileStream(args[3], FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            JsonSerializer.Serialize(file, Clean(args[1], parentPid, foregroundPid, user));
            return 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception or ArgumentException)
        {
            return 1;
        }
    }

    private static Result Clean(string mode, int parentPid, int foregroundPid, SecurityIdentifier? user)
    {
        var before = AvailableBytes();
        var steps = new List<Step> { Trim(parentPid, foregroundPid, user) };
        if (mode != Gentle)
        {
            var profile = EnablePrivilege("SeProfileSingleProcessPrivilege");
            if (mode == Standard)
            {
                steps.Add(MemoryList("MemoryPurgeLowPriorityStandbyList", MemoryPurgeLowPriorityStandbyList, profile));
            }
            else
            {
                steps.Add(MemoryList("MemoryEmptyWorkingSets", MemoryEmptyWorkingSets, profile));
                steps.Add(FlushFileCache());
                steps.Add(MemoryList("MemoryFlushModifiedList", MemoryFlushModifiedList, profile));
                steps.Add(MemoryList("MemoryPurgeStandbyList", MemoryPurgeStandbyList, profile));
            }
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
