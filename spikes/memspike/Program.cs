// memspike —— 验证「逐进程 EmptyWorkingSet 是否需要管理员」这个核心假设。
//
// 做法：父进程 spawn 一个自己（--child），子进程吃 512MB 且真实触页，
// 然后父进程在没有提权的情况下对子进程调用 EmptyWorkingSet，看工作集是否掉下来。
// 全程不碰用户任何进程，副作用仅限自己 fork 出来的子进程。
//
// 另外顺带测一次 NtSetSystemInformation 的全局命令，确认非管理员下的 NTSTATUS。
//
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;

internal static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    public struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PROCESS_MEMORY_COUNTERS
    {
        public uint cb;
        public uint PageFaultCount;
        public UIntPtr PeakWorkingSetSize;
        public UIntPtr WorkingSetSize;
        public UIntPtr QuotaPeakPagedPoolUsage;
        public UIntPtr QuotaPagedPoolUsage;
        public UIntPtr QuotaPeakNonPagedPoolUsage;
        public UIntPtr QuotaNonPagedPoolUsage;
        public UIntPtr PagefileUsage;
        public UIntPtr PeakPagefileUsage;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [DllImport("psapi.dll", SetLastError = true)]
    public static extern bool EmptyWorkingSet(IntPtr hProcess);

    [DllImport("psapi.dll", SetLastError = true)]
    public static extern bool GetProcessMemoryInfo(IntPtr hProcess, ref PROCESS_MEMORY_COUNTERS counters, uint cb);

    [DllImport("ntdll.dll")]
    public static extern int NtSetSystemInformation(int infoClass, ref int info, int length);
}

internal static class Program
{
    private const int SystemMemoryListInformation = 80;
    private const int MemoryPurgeLowPriorityStandbyList = 5;

    private static void Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        if (args.Length > 0 && args[0] == "--child") { Child(); return; }
        Parent();
    }

    // ---------------------------------------------------------------- 子进程
    private static void Child()
    {
        const int mb = 512;
        var buf = new byte[mb * 1024 * 1024];
        for (var i = 0; i < buf.Length; i += 4096) buf[i] = 1;   // 真实触页，防止被优化掉
        var sum = 0L;
        for (var i = 0; i < buf.Length; i += 1024) sum += buf[i];  // 再摸一遍，确保都在工作集

        Console.Out.WriteLine("WS=" + Ws(Process.GetCurrentProcess().Handle));
        Console.Out.Flush();
        Console.In.ReadLine();                                     // 等父进程下令
        GC.KeepAlive(buf);
        Console.Out.WriteLine("WS=" + Ws(Process.GetCurrentProcess().Handle));
        Console.Out.Flush();
        Console.In.ReadLine();
        Console.Out.WriteLine("SUM=" + sum);
    }

    // ---------------------------------------------------------------- 父进程
    private static void Parent()
    {
        var isAdmin = new WindowsPrincipal(WindowsIdentity.GetCurrent())
            .IsInRole(WindowsBuiltInRole.Administrator);

        Console.WriteLine("==== memspike ====");
        Console.WriteLine($"当前进程是否管理员: {isAdmin}");
        Console.WriteLine($"OS: {Environment.OSVersion.VersionString}");

        var m0 = Mem();
        Console.WriteLine($"\n[系统内存 · 优化前] 可用 {Gb(m0.ullAvailPhys)} GB / 共 {Gb(m0.ullTotalPhys)} GB" +
                          $" → 使用中约 {Gb(m0.ullTotalPhys - m0.ullAvailPhys)} GB ({m0.dwMemoryLoad}%)");

        Console.WriteLine("\n[1] 启动子进程并吃掉 512 MB…");
        var psi = new ProcessStartInfo(Environment.ProcessPath!)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add("--child");
        using var child = Process.Start(psi)!;

        var before = Parse(child.StandardOutput.ReadLine());
        var m0b = Mem();   // 子进程吃满之后的真实基线
        Console.WriteLine($"    子进程工作集: {Mb(before)} MB");
        Console.WriteLine($"    此时系统: 可用 {Gb(m0b.ullAvailPhys)} GB → 使用中约 {Gb(m0b.ullTotalPhys - m0b.ullAvailPhys)} GB");

        Console.WriteLine("\n[2] 对子进程调用 EmptyWorkingSet（不请求任何特权）…");
        var ok = Native.EmptyWorkingSet(child.Handle);
        var err = Marshal.GetLastWin32Error();
        Console.WriteLine($"    返回: {ok}   LastError: {err} ({(ok ? "-" : Marshal.GetExceptionForHR(err)?.Message ?? err.ToString())})");

        var after = Ws(child.Handle);
        Console.WriteLine($"    子进程工作集: {Mb(after)} MB  → 减少 {Mb(before - after)} MB");

        Console.WriteLine("\n[3] 之后系统账本怎么走（脏页先落 Modified，回写后才变 Available）：");
        Console.WriteLine("      时刻   子进程WS   可用内存   使用中");
        var sw = Stopwatch.StartNew();
        foreach (var t in new[] { 0, 300, 800, 1500, 3000 })
        {
            var wait = t - (int)sw.ElapsedMilliseconds;
            if (wait > 0) Thread.Sleep(wait);
            var mm = Mem();
            var w = Ws(child.Handle);
            Console.WriteLine($"      {t,4}ms  {Mb(w),7} MB  {Gb(mm.ullAvailPhys),7} GB  {Gb(mm.ullTotalPhys - mm.ullAvailPhys),6} GB");
        }
        var m1 = Mem();
        var deltaMb = ((double)m1.ullAvailPhys - m0b.ullAvailPhys) / 1048576.0;
        Console.WriteLine($"\n    相对基线(子进程吃满时) 可用内存变化: {(deltaMb >= 0 ? "+" : "")}{deltaMb:F0} MB");

        child.StandardInput.WriteLine("x");
        child.StandardOutput.ReadLine();

        Console.WriteLine("\n[4] 全局命令：NtSetSystemInformation(PurgeLowPriorityStandbyList=5)");
        var cmd = MemoryPurgeLowPriorityStandbyList;
        var st = Native.NtSetSystemInformation(SystemMemoryListInformation, ref cmd, sizeof(int));
        Console.WriteLine($"    NTSTATUS: 0x{st:X8} {StatusText(st)}");

        child.StandardInput.WriteLine("x");
        child.WaitForExit(3000);

        Console.WriteLine("\n[5] 结论");
        Console.WriteLine($"    免提权逐进程 EmptyWorkingSet: {(ok && after < before * 0.7 ? "成立" : "不成立")}");
        Console.WriteLine($"    免提权全局内存列表命令:      {(st == 0 ? "居然成功了" : "不成立（预期需管理员）")}");

        Survey();

        // 收尾再量一次，防止子进程残留
        child.Dispose();
        GC.Collect();
    }

    private static string StatusText(int st) => st switch
    {
        0 => "STATUS_SUCCESS",
        unchecked((int)0xC0000061) => "STATUS_PRIVILEGE_NOT_HELD(需要管理员)",
        unchecked((int)0xC0000022) => "STATUS_ACCESS_DENIED",
        unchecked((int)0xC000000D) => "STATUS_INVALID_PARAMETER",
        _ => "其他",
    };

    // ---------------------------------------------------------------- 权限普查
    // 只 OpenProcess 试权限，不调用 EmptyWorkingSet，零副作用。
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(int access, bool inherit, int pid);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr h);

    private static void Survey()
    {
        const int PROCESS_SET_QUOTA = 0x0100;
        const int PROCESS_QUERY_INFORMATION = 0x0400;
        var okCount = 0;
        var deny = new List<string>();
        var self = Environment.ProcessId;
        var all = Process.GetProcesses();
        foreach (var p in all)
        {
            if (p.Id == self) continue;
            var h = OpenProcess(PROCESS_SET_QUOTA | PROCESS_QUERY_INFORMATION, false, p.Id);
            if (h != IntPtr.Zero) { okCount++; CloseHandle(h); }
            else if (deny.Count < 8) deny.Add($"{p.ProcessName}({p.Id})");
        }
        var total = all.Length - 1;
        Console.WriteLine($"\n[6] 免提权可用句柄普查（不执行任何操作，只试打开）");
        Console.WriteLine($"    进程总数 {total}，可打开 {okCount} ({okCount * 100.0 / Math.Max(1, total):F0}%)，被拒 {total - okCount}");
        Console.WriteLine($"    被拒样例: {string.Join(", ", deny)}");
    }

    private static Native.MEMORYSTATUSEX Mem()
    {
        var m = new Native.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<Native.MEMORYSTATUSEX>() };
        Native.GlobalMemoryStatusEx(ref m);
        return m;
    }

    private static long Ws(IntPtr h)
    {
        var c = new Native.PROCESS_MEMORY_COUNTERS { cb = (uint)Marshal.SizeOf<Native.PROCESS_MEMORY_COUNTERS>() };
        return Native.GetProcessMemoryInfo(h, ref c, c.cb) ? (long)c.WorkingSetSize : -1;
    }

    private static long Parse(string s) => long.TryParse(s?.Replace("WS=", ""), out var v) ? v : -1;
    private static double Gb(ulong b) => Math.Round(b / 1073741824.0, 2);
    private static long Mb(long b) => b / 1048576;
}
