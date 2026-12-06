using System.Runtime.InteropServices;
using Flick.Native;

namespace Flick.Services;

/// <summary>每秒采一次 CPU 与内存。CPU 用 GetSystemTimes 差值，不需要管理员。</summary>
internal sealed class SystemMonitor
{
    private ulong _prevIdle, _prevKernel, _prevUser;

    public double CpuPercent { get; private set; }
    public double MemoryPercent { get; private set; }
    public ulong AvailableBytes { get; private set; }
    public ulong TotalBytes { get; private set; }

    public void Sample()
    {
        SampleCpu();
        SampleMemory();
    }

    private void SampleCpu()
    {
        if (!NativeMethods.GetSystemTimes(out var idle, out var kernel, out var user)) return;

        var i = ToU64(idle);
        var k = ToU64(kernel);
        var u = ToU64(user);

        if (_prevKernel != 0)
        {
            var dIdle = i - _prevIdle;
            var dTotal = (k - _prevKernel) + (u - _prevUser);   // kernel 已包含 idle
            if (dTotal > 0)
                CpuPercent = Math.Clamp((1.0 - (double)dIdle / dTotal) * 100.0, 0, 100);
        }

        _prevIdle = i; _prevKernel = k; _prevUser = u;
    }

    private void SampleMemory()
    {
        var ms = new NativeMethods.MEMORYSTATUSEX
        {
            dwLength = (uint)Marshal.SizeOf<NativeMethods.MEMORYSTATUSEX>()
        };
        if (!NativeMethods.GlobalMemoryStatusEx(ref ms)) return;

        MemoryPercent = ms.dwMemoryLoad;
        AvailableBytes = ms.ullAvailPhys;
        TotalBytes = ms.ullTotalPhys;
    }

    private static ulong ToU64(NativeMethods.FILETIME ft) => ((ulong)ft.dwHighDateTime << 32) | ft.dwLowDateTime;
}
