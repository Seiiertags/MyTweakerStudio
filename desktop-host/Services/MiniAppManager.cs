using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using WinTweakStudio.Models;

namespace WinTweakStudio.Services;

public sealed class MiniAppManager : IDisposable
{
    private sealed class RunningEntry
    {
        public Process Process { get; init; } = null!;
        public List<string> Logs { get; } = [];
        public object Sync { get; } = new();
    }

    private readonly ConcurrentDictionary<string, RunningEntry> _running = new();
    private readonly ConcurrentDictionary<string, List<string>> _lastLogs = new();

    public event Action<string>? StateChanged;

    public bool IsRunning(string appId)
    {
        if (!_running.TryGetValue(appId, out var entry)) return false;
        try
        {
            if (!entry.Process.HasExited) return true;
        }
        catch { }
        _running.TryRemove(appId, out _);
        return false;
    }

    public int? GetPid(string appId)
    {
        if (!_running.TryGetValue(appId, out var entry)) return null;
        try
        {
            return entry.Process.HasExited ? null : entry.Process.Id;
        }
        catch { return null; }
    }

    public IReadOnlyList<string> GetLogs(string appId)
    {
        if (_running.TryGetValue(appId, out var entry))
        {
            lock (entry.Sync) return entry.Logs.ToList();
        }
        if (_lastLogs.TryGetValue(appId, out var cached))
        {
            lock (cached) return cached.ToList();
        }
        return Array.Empty<string>();
    }

    public (bool Ok, string Message) Start(MiniAppConfig cfg)
    {
        if (string.IsNullOrWhiteSpace(cfg.ExecutablePath))
            return (false, "Не указан путь к файлу мини-приложения.");

        if (!File.Exists(cfg.ExecutablePath) && !IsSystemCommand(cfg.ExecutablePath))
            return (false, $"Файл не найден: {cfg.ExecutablePath}");

        if (IsRunning(cfg.Id))
            return (false, $"Мини-приложение «{cfg.Name}» уже запущено.");

        try
        {
            var ext = Path.GetExtension(cfg.ExecutablePath).ToLowerInvariant();
            string fileName;
            string arguments;
            bool captureOutput = !cfg.RunAsAdmin;

            if (ext == ".ps1")
            {
                fileName = "powershell.exe";
                arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{cfg.ExecutablePath}\" {cfg.Arguments}".Trim();
            }
            else if (ext is ".bat" or ".cmd")
            {
                fileName = "cmd.exe";
                arguments = $"/c \"\"{cfg.ExecutablePath}\" {cfg.Arguments}\"".Trim();
            }
            else if (ext == ".py")
            {
                fileName = "python.exe";
                arguments = $"\"{cfg.ExecutablePath}\" {cfg.Arguments}".Trim();
            }
            else
            {
                fileName = cfg.ExecutablePath;
                arguments = cfg.Arguments ?? "";
            }

            var workDir = !string.IsNullOrWhiteSpace(cfg.WorkingDirectory) && Directory.Exists(cfg.WorkingDirectory)
                ? cfg.WorkingDirectory
                : (Path.GetDirectoryName(cfg.ExecutablePath) ?? Environment.CurrentDirectory);
            if (!Directory.Exists(workDir)) workDir = Environment.CurrentDirectory;

            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                WorkingDirectory = workDir,
                UseShellExecute = cfg.RunAsAdmin,
                Verb = cfg.RunAsAdmin ? "runas" : "",
                CreateNoWindow = captureOutput && ext is ".ps1" or ".bat" or ".cmd" or ".py",
                RedirectStandardOutput = captureOutput,
                RedirectStandardError = captureOutput
            };

            var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
            var logs = new List<string> { $"[{DateTime.Now:HH:mm:ss}] Запуск: {fileName} {arguments}" };
            var entry = new RunningEntry { Process = proc };
            lock (entry.Sync) entry.Logs.AddRange(logs);
            _lastLogs[cfg.Id] = entry.Logs;

            if (captureOutput)
            {
                proc.OutputDataReceived += (_, e) => AppendLog(entry, e.Data, false);
                proc.ErrorDataReceived += (_, e) => AppendLog(entry, e.Data, true);
            }

            proc.Exited += (_, _) =>
            {
                int code = 0;
                try { code = proc.ExitCode; } catch { }
                AppendLog(entry, $"Процесс завершён (код {code})", false);
                _running.TryRemove(cfg.Id, out _);
                StateChanged?.Invoke(cfg.Id);
            };

            if (!proc.Start())
                return (false, "Не удалось запустить процесс.");

            _running[cfg.Id] = entry;
            if (captureOutput)
            {
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();
            }

            StateChanged?.Invoke(cfg.Id);
            return (true, $"«{cfg.Name}» запущено (PID {proc.Id})");
        }
        catch (Exception ex)
        {
            return (false, $"Ошибка запуска: {ex.Message}");
        }
    }

    public (bool Ok, string Message) Stop(string appId)
    {
        if (!_running.TryRemove(appId, out var entry))
            return (true, "Процесс уже остановлен.");

        try
        {
            if (!entry.Process.HasExited)
            {
                entry.Process.Kill(entireProcessTree: true);
                entry.Process.WaitForExit(3000);
            }
            AppendLog(entry, "Остановлено пользователем", false);
            StateChanged?.Invoke(appId);
            return (true, "Мини-приложение остановлено.");
        }
        catch (Exception ex)
        {
            return (false, $"Не удалось остановить процесс: {ex.Message}");
        }
    }

    private static void AppendLog(RunningEntry entry, string? line, bool isErr)
    {
        if (string.IsNullOrEmpty(line)) return;
        lock (entry.Sync)
        {
            entry.Logs.Add($"[{DateTime.Now:HH:mm:ss}] {(isErr ? "[ERR] " : "")}{line}");
            if (entry.Logs.Count > 300)
                entry.Logs.RemoveRange(0, entry.Logs.Count - 300);
        }
    }

    private static bool IsSystemCommand(string exe) =>
        !exe.Contains('\\') && !exe.Contains('/');

    public void Dispose()
    {
        foreach (var id in _running.Keys.ToList())
        {
            Stop(id);
        }
    }
}
