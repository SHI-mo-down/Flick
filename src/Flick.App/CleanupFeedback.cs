using Flick.Services;

namespace Flick;

internal readonly record struct CleanupFeedback(string Label, string Detail)
{
    public static CleanupFeedback Fallback(ElevatedClean.RunFailure reason) => reason switch
    {
        ElevatedClean.RunFailure.Cancelled => new("已取消", "已取消管理员授权，本次改用温和档"),
        ElevatedClean.RunFailure.SetupFailed => new("准备失败", "无法准备管理员清理，本次改用温和档"),
        ElevatedClean.RunFailure.TimedOut => new("已超时", "管理员清理超时，本次改用温和档"),
        _ => new("清理失败", "管理员清理失败，本次改用温和档"),
    };

    public static CleanupFeedback FromResult(MemoryCleaner.Result result, ulong available)
    {
        var errors = result.Steps.Where(step => step.Error is not null).ToArray();
        if (errors.Length > 0)
        {
            var label = errors.Length == result.Steps.Length ? "清理失败" : "部分完成";
            return new(label, string.Join(Environment.NewLine, errors.Select(step => $"{step.Name} · {step.Error}")));
        }
        // 可用内存的净变化包含其他进程的活动；采样缺失时不把它当成零。
        var delta = result.AvailableBefore is { } before ? (long)available - (long)before : result.ReleasedBytes;
        if (delta is null) return new("已完成", "未能读取内存变化");
        if (delta <= 0) return new("无净增", "可用内存无净增");
        const long mb = 1L << 20, gb = 1L << 30;
        var size = delta < mb ? "<1 MB" : delta < gb ? $"{delta / mb} MB" : $"{(double)delta / gb:0.0} GB";
        return new(delta < mb ? size : "+" + size, $"可用内存净增 {size}");
    }
}
