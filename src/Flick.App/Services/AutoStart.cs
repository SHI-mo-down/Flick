// 读取和修改当前 Windows 用户的 FLICK 登录启动项。
using System.IO;
using System.Security;
using Microsoft.Win32;

namespace Flick.Services;

internal static class AutoStart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "FLICK";

    /// <summary>最近一次失败的原因，供设置页就地展示。</summary>
    public static string? LastError { get; private set; }

    private static string? Command
    {
        get
        {
            if (Environment.ProcessPath is not { } path) return null;
            if (string.Equals(Path.GetFileName(path), "dotnet.exe", StringComparison.OrdinalIgnoreCase))
                path = Path.Combine(AppContext.BaseDirectory, "Flick.exe");
            return File.Exists(path) ? $"\"{Path.GetFullPath(path)}\"" : null;
        }
    }

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return Command is { } command && string.Equals(
                key?.GetValue(ValueName) as string, command, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException)
        {
            return false;
        }
    }

    public static bool Enable()
    {
        try
        {
            if (Command is not { } command)
            {
                LastError = "取不到程序自身路径";
                return false;
            }
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (key is null)
            {
                LastError = "注册表项打不开";
                return false;
            }
            key.SetValue(ValueName, command, RegistryValueKind.String);
            LastError = null;
            return true;
        }
        catch (Exception e)
        {
            LastError = e is UnauthorizedAccessException
                ? "系统拒绝了写入，可能被安全软件拦截"
                : "写入失败";
            return false;
        }
    }

    public static bool Disable()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException)
        {
            return false;
        }
    }
}
