using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;

namespace Flick.Services;

internal static class ElevatedClean
{
    public const string TaskName = @"FLICK\ElevatedClean";

    private const string TaskFolder = @"\FLICK";
    private const string TaskLeaf = "ElevatedClean";
    private const string RequestFile = "flick-clean-request.json";
    private const int ErrorCancelled = 1223;
    private const int TaskUpdateWithoutPrincipalAce = 0x04 | 0x10;
    private const int TaskLogonInteractiveToken = 3;
    // 父进程等待上限。彻底档实测 11 秒（备用页少）到 58 秒（备用页多）都有，
    // 因为 MemoryPurgeStandbyList 是同步的、耗时随备用列表规模变化。
    // 原来 5 秒会提前判超时，任务其实还在跑。
    private static readonly TimeSpan RunTimeout = TimeSpan.FromSeconds(90);

    // 请求有效期只要覆盖"任务被调度起来"这一段，不覆盖清理本身。
    // 关键：已部署的 worker 二进制可能是旧版，它按 5 秒校验请求；
    // 这里保持 5 秒才能向后兼容，清理耗时靠上面的 RunTimeout 兜住。
    private static readonly TimeSpan RequestTtl = TimeSpan.FromSeconds(5);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static string WorkerDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "FLICK ElevatedClean");
    private static string WorkerExe => Path.Combine(WorkerDirectory, "Flick.exe");
    private static string RequestPath => Path.Combine(Path.GetTempPath(), RequestFile);
    private static string ResultPath => Path.Combine(WorkerDirectory, "flick-clean-result.json");
    private static string StatusPath => Path.Combine(WorkerDirectory, "flick-task-status.json");

    private sealed record Request(Guid Id, string Mode, int ParentPid, int ForegroundPid, DateTimeOffset Expires);
    private sealed record Reply(Guid Id, MemoryCleaner.Result Result);
    private sealed record Status(Guid Id, bool Success, string Message);
    internal enum MaintenanceResult { Success, Cancelled, Failed }

    public static bool HasOwnedTask()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var task = FindTask(ConnectScheduler());
            return task is not null && IsOwner(task.Definition, identity);
        }
        catch (Exception e) when (IsOperationalError(e)) { return false; }
    }

    public static bool IsTaskInstalled()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var task = FindTask(ConnectScheduler());
            if (task is null || !File.Exists(WorkerExe)) return false;
            dynamic definition = task.Definition;
            if (!task.Enabled || !IsOwner(definition, identity) || definition.Principal.RunLevel != 1
                || definition.Triggers.Count != 0 || definition.Actions.Count != 1
                || !definition.Settings.AllowDemandStart)
                return false;
            dynamic action = definition.Actions.Item(1);
            return SamePath(action.Path, WorkerExe)
                && SamePath(action.WorkingDirectory, WorkerDirectory)
                && action.Arguments == WorkerArguments(RequestPath);
        }
        catch (Exception e) when (IsOperationalError(e)) { return false; }
    }

    public static bool RestoreGentleIfTaskUnavailable(AppSettings settings)
    {
        if (settings.CleanMode == MemoryCleaner.Gentle || IsTaskInstalled()) return false;
        settings.CleanMode = MemoryCleaner.Gentle;
        settings.Save();
        return true;
    }

    public static async Task<MaintenanceResult> PrepareTask()
    {
        if (IsTaskInstalled()) return MaintenanceResult.Success;

        var result = await StartMaintenance("--install-task").ConfigureAwait(false);
        return result == MaintenanceResult.Success && !IsTaskInstalled() ? MaintenanceResult.Failed : result;
    }

    public static async Task<bool> RemoveTask() =>
        await StartMaintenance("--remove-task").ConfigureAwait(false) == MaintenanceResult.Success;

    private static async Task<MaintenanceResult> StartMaintenance(string command)
    {
        var id = Guid.NewGuid();
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var start = new ProcessStartInfo(ExecutablePath())
            {
                UseShellExecute = true,
                Verb = "runas",
            };
            start.ArgumentList.Add(command);
            start.ArgumentList.Add(id.ToString("N"));
            start.ArgumentList.Add(identity.User!.Value);
            start.ArgumentList.Add(RequestPath);

            using var process = Process.Start(start) ?? throw new InvalidOperationException();
            await process.WaitForExitAsync().ConfigureAwait(false);
            var status = ReadJson<Status>(StatusPath);
            if (status is { Success: true } && status.Id == id) return MaintenanceResult.Success;

            Trace.TraceWarning(status?.Id == id ? status.Message : $"计划任务维护退出码 {process.ExitCode}");
            return MaintenanceResult.Failed;
        }
        catch (Win32Exception e) when (e.NativeErrorCode == ErrorCancelled)
        {
            return MaintenanceResult.Cancelled;
        }
        catch (Exception e) when (IsOperationalError(e))
        {
            Trace.TraceWarning(e.Message);
            return MaintenanceResult.Failed;
        }
    }

    public static async Task<MemoryCleaner.Result?> RunTask(string mode, int foregroundPid)
    {
        if (mode is not (MemoryCleaner.Standard or MemoryCleaner.Thorough)) return null;
        var path = RequestPath;
        var expires = DateTimeOffset.UtcNow + RequestTtl;
        using var timeout = new CancellationTokenSource(RunTimeout);
        try
        {
            if (!await Task.Run(IsTaskInstalled).WaitAsync(timeout.Token).ConfigureAwait(false))
                return null;

            // 同一用户的多个登录会话共用 TEMP。
            using var requestLock = new FileStream(path + ".lock", FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            var request = new Request(Guid.NewGuid(), mode, Environment.ProcessId, foregroundPid, expires);
            try
            {
                WriteJson(path, request);
                if (await Schtasks(timeout.Token, "/run", "/tn", TaskName).ConfigureAwait(false) != 0)
                    return null;

                while (!timeout.IsCancellationRequested)
                {
                    var reply = ReadJson<Reply>(ResultPath);
                    if (reply?.Id == request.Id) return reply.Result;
                    await Task.Delay(100, timeout.Token).ConfigureAwait(false);
                }
            }
            finally { DeleteFile(path); }
        }
        catch (Exception e) when (IsOperationalError(e)) { }
        return null;
    }

    public static int RunMaintenance(string[] args)
    {
        if (args.Length != 4 || !Guid.TryParseExact(args[1], "N", out var id)) return 2;
        using var identity = WindowsIdentity.GetCurrent();
        if (!IsAdministrator(identity) || identity.User?.Value != args[2]) return 740;

        var install = args[0] == "--install-task";
        var message = install ? "无法创建计划任务" : "无法移除计划任务";
        try
        {
            PrepareWorkerDirectory();
            using var operationLock = new FileStream(Path.Combine(WorkerDirectory, "maintenance.lock"),
                FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            var success = false;
            try
            {
                dynamic scheduler = ConnectScheduler();
                var task = FindTask(scheduler);
                if (task is not null && !IsOwner(task.Definition, identity))
                    message = "计划任务属于其他 Windows 账户";
                else
                {
                    if (install)
                    {
                        if (!IsRequestPath(args[3])) throw new IOException("请求文件路径不可用");
                        InstallFromWorker(scheduler, identity, args[3]);
                    }
                    else if (task is not null)
                        CheckExit(Schtasks("/delete", "/tn", TaskName, "/f"));

                    success = true;
                    message = install ? "已启用，清理时可直接运行" : "已移除计划任务";
                }
            }
            catch (Exception e) when (IsOperationalError(e)) { }

            WriteJson(StatusPath, new Status(id, success, message));
            return success ? 0 : 1;
        }
        catch (Exception e) when (IsOperationalError(e)) { return 1; }
    }

    public static int RunWorker(string[] args)
    {
        if (args.Length != 3 || !SamePath(Environment.ProcessPath, WorkerExe)
            || !IsRequestPath(args[1]) || !SamePath(args[2], ResultPath))
            return 2;

        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            if (!IsAdministrator(identity) || identity.User is not { } user) return 740;

            var request = ReadJson<Request>(args[1]);
            var now = DateTimeOffset.UtcNow;
            if (request is null || request.Id == Guid.Empty || request.ParentPid <= 0
                || request.Mode is not (MemoryCleaner.Standard or MemoryCleaner.Thorough)
                || request.Expires <= now || request.Expires > now + RequestTtl + TimeSpan.FromSeconds(10)
                || ReadJson<Reply>(ResultPath)?.Id == request.Id)
                return 2;

            var result = MemoryCleaner.RunElevated(request.Mode, request.ParentPid, request.ForegroundPid, user);
            if (result is null) return 5;
            WriteJson(ResultPath, new Reply(request.Id, result));
            return 0;
        }
        catch (Exception e) when (IsOperationalError(e)) { return 1; }
    }

    private static void InstallFromWorker(dynamic scheduler, WindowsIdentity identity, string requestPath)
    {
        var sid = identity.User!.Value;
        var taskAcl = $"O:BAG:BAD:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;FRFX;;;{sid})";
        dynamic folder;
        try { folder = scheduler.GetFolder(TaskFolder); }
        catch (Exception e) when (IsMissing(e))
        {
            folder = scheduler.GetFolder(@"\").CreateFolder(TaskFolder.TrimStart('\\'), taskAcl);
        }

        var source = Path.GetDirectoryName(ExecutablePath())!;
        foreach (var name in new[] { "Flick.exe", "Flick.dll", "Flick.deps.json", "Flick.runtimeconfig.json" })
        {
            var destination = Path.Combine(WorkerDirectory, name);
            if (!SamePath(Path.Combine(source, name), destination))
                ReplaceFile(destination, temporary => File.Copy(Path.Combine(source, name), temporary));
        }

        var arguments = WorkerArguments(requestPath);
        string[] create = ["/create", "/tn", TaskName, "/tr", $"\"{WorkerExe}\" {arguments}",
            "/sc", "once", "/st", "00:00", "/rl", "HIGHEST", "/f"];
        try
        {
            if (Schtasks(create) != 0)
            {
                // 部分 Windows 版本拒绝当天已经过去的 00:00。
                CheckExit(Schtasks([..create, "/sd", TomorrowForSchtasks()]));
            }

            dynamic task = folder.GetTask(TaskLeaf);
            dynamic definition = task.Definition;
            definition.Triggers.Clear();
            definition.Principal.UserId = sid;
            definition.Principal.LogonType = TaskLogonInteractiveToken;
            definition.Principal.RunLevel = 1;
            definition.Actions.Clear();
            dynamic action = definition.Actions.Create(0);
            action.Path = WorkerExe;
            action.Arguments = arguments;
            action.WorkingDirectory = WorkerDirectory;
            definition.Settings.AllowDemandStart = true;
            definition.Settings.StartWhenAvailable = false;
            definition.Settings.DisallowStartIfOnBatteries = false;
            definition.Settings.StopIfGoingOnBatteries = false;
            definition.Settings.MultipleInstances = 2; // IgnoreNew
            definition.Settings.ExecutionTimeLimit = "PT30S";
            folder.RegisterTaskDefinition(TaskLeaf, definition, TaskUpdateWithoutPrincipalAce,
                sid, null, TaskLogonInteractiveToken, taskAcl);
        }
        catch (Exception e) when (IsOperationalError(e))
        {
            Schtasks("/delete", "/tn", TaskName, "/f");
            throw;
        }
    }

    private static object ConnectScheduler()
    {
        var type = Type.GetTypeFromProgID("Schedule.Service", throwOnError: true)!;
        dynamic scheduler = Activator.CreateInstance(type)!;
        scheduler.Connect();
        return scheduler;
    }

    private static dynamic? FindTask(dynamic scheduler)
    {
        try { return scheduler.GetFolder(TaskFolder).GetTask(TaskLeaf); }
        catch (Exception e) when (IsMissing(e)) { return null; }
    }

    private static bool IsMissing(Exception e) => e.HResult is unchecked((int)0x80070002) or unchecked((int)0x80070003);

    private static bool IsOwner(dynamic definition, WindowsIdentity identity)
    {
        // 计划任务里存的主体可能是完整 SID、DOMAIN\name，也可能只有裸账户名
        // （实测本机 COM 返回的就是 "35046"），三种形式都要认。
        var user = (string?)definition.Principal.UserId;
        if (string.IsNullOrEmpty(user)) return false;

        if (string.Equals(user, identity.User?.Value, StringComparison.OrdinalIgnoreCase)) return true;
        if (string.Equals(user, identity.Name, StringComparison.OrdinalIgnoreCase)) return true;

        return string.Equals(BareName(user), BareName(identity.Name), StringComparison.OrdinalIgnoreCase);
    }

    private static string BareName(string value)
    {
        var slash = value.LastIndexOf('\\');
        return slash >= 0 && slash < value.Length - 1 ? value[(slash + 1)..] : value;
    }

    private static void PrepareWorkerDirectory()
    {
        // OWNER RIGHTS 也限制本账户拥有的子文件，防止中完整性进程取得 WRITE_DAC。
        const string acl = "O:BAG:BAD:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;FRFX;;;BU)(A;OICI;FRFX;;;OW)";
        const AccessControlSections sections = AccessControlSections.Owner | AccessControlSections.Access;
        var security = new DirectorySecurity();
        security.SetSecurityDescriptorSddlForm(acl, sections);
        var directory = new DirectoryInfo(WorkerDirectory);
        if (!directory.Exists) directory.Create(security);
        if ((directory.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new UnauthorizedAccessException("计划任务的工作目录权限不符合要求");
        var actual = directory.GetAccessControl(sections);
        if (!actual.AreAccessRulesProtected
            || !Equals(actual.GetOwner(typeof(SecurityIdentifier)), security.GetOwner(typeof(SecurityIdentifier)))
            || !AccessRules(actual).SequenceEqual(AccessRules(security)))
            throw new UnauthorizedAccessException("计划任务的工作目录权限不符合要求");
    }

    private static IEnumerable<(string Sid, FileSystemRights Rights, AccessControlType Type,
        InheritanceFlags Inheritance, PropagationFlags Propagation)> AccessRules(DirectorySecurity security) =>
        security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
            .OrderBy(rule => rule.IdentityReference.Value, StringComparer.Ordinal)
            .Select(rule => (rule.IdentityReference.Value, rule.FileSystemRights, rule.AccessControlType,
                rule.InheritanceFlags, rule.PropagationFlags));

    private static string TomorrowForSchtasks()
    {
        var pattern = CultureInfo.CurrentCulture.DateTimeFormat.ShortDatePattern;
        var order = pattern.IndexOfAny(['M', 'd', 'y']);
        var format = (order < 0 ? 'M' : pattern[order]) switch
        {
            'd' => "dd/MM/yyyy",
            'y' => "yyyy/MM/dd",
            _ => "MM/dd/yyyy",
        };
        return DateTime.Today.AddDays(1).ToString(format, CultureInfo.InvariantCulture);
    }

    private static async Task<int> Schtasks(CancellationToken cancellation, params string[] arguments)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Environment.SystemDirectory,
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException();
        try { await process.WaitForExitAsync(cancellation).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            try { process.Kill(); }
            catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
            throw;
        }
        return process.ExitCode;
    }

    private static int Schtasks(params string[] arguments)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        return Schtasks(timeout.Token, arguments).GetAwaiter().GetResult();
    }

    private static void CheckExit(int code)
    {
        if (code != 0) throw new InvalidOperationException($"schtasks 退出码 {code}");
    }

    private static bool IsAdministrator(WindowsIdentity identity) =>
        new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);

    private static bool IsRequestPath(string path) =>
        Path.IsPathFullyQualified(path) && Path.GetPathRoot(path)?.Length == 3
        && !path.Contains('%') && string.Equals(Path.GetFileName(path), RequestFile, StringComparison.OrdinalIgnoreCase);

    private static bool SamePath(string? first, string second) =>
        string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    private static string ExecutablePath() => Environment.ProcessPath ?? throw new InvalidOperationException();
    private static string WorkerArguments(string requestPath) => $"--clean-run \"{requestPath}\" \"{ResultPath}\"";

    private static T? ReadJson<T>(string path) where T : class
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            return file.Length <= 4096 ? JsonSerializer.Deserialize<T>(file, Json) : null;
        }
        catch (IOException) { return null; }
        catch (JsonException) { return null; }
    }

    private static void WriteJson<T>(string path, T value) => ReplaceFile(path, temporary =>
    {
        using var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(file, value, Json);
    });

    private static void ReplaceFile(string path, Action<string> write)
    {
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, Path.GetRandomFileName());
        try
        {
            write(temporary);
            File.Move(temporary, path, overwrite: true);
        }
        finally { DeleteFile(temporary); }
    }

    private static void DeleteFile(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static bool IsOperationalError(Exception e) => e is IOException or UnauthorizedAccessException
        or Win32Exception or COMException or InvalidOperationException or ArgumentException or OperationCanceledException;
}
