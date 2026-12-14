// 便携版把偏好和停靠位置保存在程序旁，安装版使用当前用户的 AppData。
using System.IO;
using System.Security;
using System.Text.Json;

namespace Flick.Services;

internal sealed class AppSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    public bool Autostart { get; set; }
    public bool ClipboardEnabled { get; set; } = true;
    public string CleanMode { get; set; } = MemoryCleaner.Thorough;
    public string DockSide { get; set; } = "right";
    public string? DockScreenKey { get; set; }
    public double DockVertical { get; set; } = 0.5;

    private static string SettingsPath
    {
        get
        {
            if (File.Exists(Path.Combine(AppContext.BaseDirectory, "Flick.portable")))
                return Path.Combine(AppContext.BaseDirectory, "settings.json");

            var folder = Environment.GetEnvironmentVariable("APPDATA");
            if (folder is null || !Path.IsPathFullyQualified(folder))
                folder = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrEmpty(folder)) throw new IOException("无法找到 AppData 目录。");
            return Path.Combine(folder, "FLICK", "settings.json");
        }
    }

    public static AppSettings Load()
    {
        try
        {
            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath), JsonOptions) ?? new();
            if (settings.CleanMode != MemoryCleaner.Gentle && !MemoryCleaner.RequiresElevation(settings.CleanMode))
                settings.CleanMode = MemoryCleaner.Thorough;
            if (settings.DockSide != "left") settings.DockSide = "right";
            settings.DockVertical = double.IsFinite(settings.DockVertical)
                ? Math.Clamp(settings.DockVertical, 0, 1)
                : 0.5;
            return settings;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException or JsonException)
        {
            return new AppSettings();
        }
    }

    public void Save()
    {
        string? temporary = null;
        try
        {
            var path = SettingsPath;
            var directory = Path.GetDirectoryName(path)!;
            Directory.CreateDirectory(directory);
            temporary = Path.Combine(directory, Path.GetRandomFileName());
            File.WriteAllText(temporary, JsonSerializer.Serialize(this, JsonOptions));
            File.Move(temporary, path, overwrite: true);
            temporary = null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException)
        {
            if (temporary is not null)
            {
                try { File.Delete(temporary); }
                catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException or SecurityException) { }
            }
        }
    }
}
