using System.Diagnostics;
using Flick.Native;

namespace Flick.Services;

/// <summary>
/// T1 级清理：只对"同用户、非前台、非系统"的进程逐个 EmptyWorkingSet。
/// 不需要管理员权限，也不碰任何受保护进程（打不开就跳过）。
/// </summary>
internal static class MemoryCleaner
{
    public readonly record struct Result(int Trimmed, long WorkingSetBytes);

    /// <summary>这些进程不动：系统关键进程 + 桌面外壳（清了会引起重绘）。</summary>
    private static readonly HashSet<string> Skip = new(StringComparer.OrdinalIgnoreCase)
    {
        "Idle", "System", "Registry", "Memory Compression", "Secure System",
        "smss", "csrss", "wininit", "winlogon", "services", "lsass", "lsm",
        "dwm", "explorer", "fontdrvhost", "audiodg", "spoolsv", "sihost", "ctfmon"
    };

    /// <param name="selfPid">自己</param>
    /// <param name="foregroundPid">用户正在用的前台进程，不动它</param>
    /// <param name="minWorkingSet">工作集太小就跳过，清了也看不到效果</param>
    public static Result Trim(int selfPid, int foregroundPid, long minWorkingSet = 24L * 1024 * 1024)
    {
        long total = 0;
        var count = 0;

        Process[] all;
        try { all = Process.GetProcesses(); }
        catch { return new Result(0, 0); }

        foreach (var p in all)
        {
            try
            {
                if (p.Id is 0 or 4) continue;
                if (p.Id == selfPid || p.Id == foregroundPid) continue;
                if (Skip.Contains(p.ProcessName)) continue;

                var h = NativeMethods.OpenProcess(
                    NativeMethods.PROCESS_SET_QUOTA | NativeMethods.PROCESS_QUERY_INFORMATION,
                    false, p.Id);
                if (h == IntPtr.Zero) continue;        // 受保护进程，跳过

                try
                {
                    var ws = WorkingSet(h);
                    if (ws < minWorkingSet) continue;
                    if (NativeMethods.EmptyWorkingSet(h))
                    {
                        total += ws;
                        count++;
                    }
                }
                finally { NativeMethods.CloseHandle(h); }
            }
            catch { /* 枚举途中进程可能已经退出 */ }
            finally { p.Dispose(); }
        }

        return new Result(count, total);
    }

    private static long WorkingSet(IntPtr h)
    {
        var c = new NativeMethods.PROCESS_MEMORY_COUNTERS
        {
            cb = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.PROCESS_MEMORY_COUNTERS>()
        };
        return NativeMethods.GetProcessMemoryInfo(h, ref c, c.cb) ? (long)c.WorkingSetSize : 0;
    }
}
