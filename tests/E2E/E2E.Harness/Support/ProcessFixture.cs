using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace E2E.Harness.Support;

public sealed record LaunchedProcess(
    Process Process,
    string WorkingDir,
    string ExePath,
    string? MemoryPath);

public sealed record CliRunResult(
    int ExitCode,
    string StdOut,
    string StdErr,
    bool TimedOut);

public sealed class ProcessFixture : IDisposable
{
    private const string AvalonGraphicsSubKey = @"Software\Microsoft\Avalon.Graphics";
    private const string DisableHwAccelValue = "DisableHWAcceleration";
    private static readonly object AvalonLock = new();

    private readonly List<Process> _trackedProcesses = new();
    private readonly List<string> _tempDirsToDelete = new();
    private readonly List<IDisposable> _activeScopes = new();
    private bool _disposed;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    private delegate bool EnumWindowsProc(nint hWnd, nint lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, nint lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint hWnd);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint hWnd, out RECT lpRect);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(nint hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(nint hWnd, StringBuilder lpString, int nMaxCount);

    public LaunchedProcess LaunchIsolatedApp(
        string? seededMemoryJson = "{}",
        string args = "",
        bool createMemoryFile = true,
        bool softwareRender = true)
    {
        var appExe = RepoLocator.AppExePath;
        if (!File.Exists(appExe))
            throw new FileNotFoundException($"Release application EXE not found at '{appExe}'.", appExe);

        var tempDir = CreateTempDir("WTS_E2E_App");
        var copiedExe = Path.Combine(tempDir, Path.GetFileName(appExe));
        File.Copy(appExe, copiedExe, overwrite: true);

        string? memoryPath = null;
        if (createMemoryFile)
        {
            memoryPath = Path.Combine(tempDir, "memory.mts");
            File.WriteAllText(memoryPath, seededMemoryJson ?? "{}");
        }

        var psi = CreateStartInfo(copiedExe, args, tempDir, applyRunAsInvokerIfNeeded: true);
        return StartWithOptionalSoftwareRender(psi, tempDir, copiedExe, memoryPath, softwareRender);
    }

    public LaunchedProcess LaunchInstaller(
        bool copyToIsolatedDir = false,
        string? exeFileNameOverride = null,
        string args = "",
        bool? softwareRender = null)
    {
        var installerExe = RepoLocator.FindInstallerExe()
            ?? throw new FileNotFoundException($"Installer EXE not found under '{RepoLocator.DistDir}'.");

        string launchPath = installerExe;
        string workingDir = Path.GetDirectoryName(installerExe)!;

        if (copyToIsolatedDir)
        {
            var tempDir = CreateTempDir("WTS_E2E_Setup");
            var name = string.IsNullOrWhiteSpace(exeFileNameOverride)
                ? Path.GetFileName(installerExe)
                : exeFileNameOverride;
            launchPath = Path.Combine(tempDir, name);
            File.Copy(installerExe, launchPath, overwrite: true);
            workingDir = tempDir;
        }

        var psi = CreateStartInfo(launchPath, args, workingDir, applyRunAsInvokerIfNeeded: true);
        bool useSoftwareRender = softwareRender ?? string.IsNullOrWhiteSpace(args);
        return StartWithOptionalSoftwareRender(psi, workingDir, launchPath, null, useSoftwareRender);
    }

    public IDisposable BeginSoftwareRenderScope()
    {
        var scope = new AvalonSoftwareRenderScope();
        _activeScopes.Add(scope);
        return scope;
    }

    private LaunchedProcess StartWithOptionalSoftwareRender(
        ProcessStartInfo psi,
        string workingDir,
        string exePath,
        string? memoryPath,
        bool softwareRender)
    {
        if (!softwareRender)
        {
            var proc = Process.Start(psi)
                ?? throw new InvalidOperationException($"Failed to start '{exePath}'.");
            _trackedProcesses.Add(proc);
            return new LaunchedProcess(proc, workingDir, exePath, memoryPath);
        }

        lock (AvalonLock)
        {
            using var scope = new AvalonSoftwareRenderScope();
            _activeScopes.Add(scope);
            try
            {
                var proc = Process.Start(psi)
                    ?? throw new InvalidOperationException($"Failed to start '{exePath}'.");
                _trackedProcesses.Add(proc);

                // Wait strictly until the process exits or its main WPF window initializes,
                // then immediately restore HKCU\Software\Microsoft\Avalon.Graphics\DisableHWAcceleration.
                WaitForWindowInit(proc, TimeSpan.FromSeconds(12));
                return new LaunchedProcess(proc, workingDir, exePath, memoryPath);
            }
            finally
            {
                scope.Dispose();
                _activeScopes.Remove(scope);
            }
        }
    }

    private static void WaitForWindowInit(Process proc, TimeSpan timeout)
    {
        try { proc.WaitForInputIdle(3000); }
        catch { }

        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                if (proc.HasExited) return;
                if (HasInitializedMainWindow(proc.Id))
                {
                    // Allow WPF HwndTarget/render thread a brief settle slice before restoring HKCU.
                    Thread.Sleep(250);
                    return;
                }
            }
            catch
            {
                return;
            }
            Thread.Sleep(100);
        }
    }

    private static bool HasInitializedMainWindow(int pid)
    {
        bool found = false;
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd)) return true;
            GetWindowThreadProcessId(hwnd, out uint winPid);
            if ((int)winPid != pid) return true;

            var cls = new StringBuilder(128);
            GetClassNameW(hwnd, cls, cls.Capacity);
            if (string.Equals(cls.ToString(), "UAC_InputIndicatorOverlayWnd", StringComparison.OrdinalIgnoreCase))
                return true;

            var title = new StringBuilder(256);
            GetWindowTextW(hwnd, title, title.Capacity);
            if (string.IsNullOrWhiteSpace(title.ToString()))
                return true;

            if (GetWindowRect(hwnd, out var rect) &&
                (rect.Right - rect.Left) >= 150 &&
                (rect.Bottom - rect.Top) >= 100)
            {
                found = true;
                return false;
            }
            return true;
        }, nint.Zero);

        return found;
    }

    private sealed class AvalonSoftwareRenderScope : IDisposable
    {
        private readonly bool _keyExisted;
        private readonly bool _valueExisted;
        private readonly object? _originalValue;
        private readonly RegistryValueKind _originalKind;
        private bool _disposed;

        public AvalonSoftwareRenderScope()
        {
            using (var existing = Registry.CurrentUser.OpenSubKey(AvalonGraphicsSubKey, writable: false))
            {
                _keyExisted = existing != null;
                if (existing != null)
                {
                    _originalValue = existing.GetValue(DisableHwAccelValue, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                    _valueExisted = _originalValue != null;
                    _originalKind = _valueExisted ? existing.GetValueKind(DisableHwAccelValue) : RegistryValueKind.DWord;
                }
            }

            using var writable = Registry.CurrentUser.CreateSubKey(AvalonGraphicsSubKey, writable: true)
                ?? throw new InvalidOperationException($"Failed to open/create HKCU\\{AvalonGraphicsSubKey}.");
            writable.SetValue(DisableHwAccelValue, 1, RegistryValueKind.DWord);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            try
            {
                if (_valueExisted && _originalValue != null)
                {
                    using var key = Registry.CurrentUser.CreateSubKey(AvalonGraphicsSubKey, writable: true);
                    key?.SetValue(DisableHwAccelValue, _originalValue, _originalKind);
                }
                else
                {
                    using var key = Registry.CurrentUser.OpenSubKey(AvalonGraphicsSubKey, writable: true);
                    key?.DeleteValue(DisableHwAccelValue, throwOnMissingValue: false);

                    if (!_keyExisted && key != null && key.ValueCount == 0 && key.SubKeyCount == 0)
                    {
                        key.Dispose();
                        Registry.CurrentUser.DeleteSubKey(AvalonGraphicsSubKey, throwOnMissingSubKey: false);
                    }
                }
            }
            catch
            {
                // Best-effort HKCU restoration on dispose.
            }
        }
    }

    public Process StartTargetProcess(
        string exePath,
        string args = "",
        string? workingDir = null,
        bool runAsInvokerIfNonElevated = false)
    {
        var psi = CreateStartInfo(
            exePath,
            args,
            workingDir ?? Path.GetDirectoryName(exePath) ?? RepoLocator.RepoRoot,
            applyRunAsInvokerIfNeeded: runAsInvokerIfNonElevated);
        var proc = Process.Start(psi)
            ?? throw new InvalidOperationException($"Failed to start target process '{exePath}'.");
        _trackedProcesses.Add(proc);
        return proc;
    }

    public CliRunResult RunCli(
        string exePath,
        string args,
        TimeSpan timeout,
        string? workingDir = null,
        bool runAsInvokerIfNonElevated = false)
    {
        var psi = new ProcessStartInfo(exePath, args)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = workingDir ?? Path.GetDirectoryName(exePath) ?? RepoLocator.RepoRoot
        };

        if (runAsInvokerIfNonElevated && !RepoLocator.IsElevated)
            psi.Environment["__COMPAT_LAYER"] = "RunAsInvoker";

        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException($"Failed to start CLI process '{exePath}'.");

        var stdoutTask = proc.StandardOutput.ReadToEndAsync();
        var stderrTask = proc.StandardError.ReadToEndAsync();

        bool exited = proc.WaitForExit((int)timeout.TotalMilliseconds);
        if (!exited)
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            return new CliRunResult(-1, stdoutTask.GetAwaiter().GetResult(), stderrTask.GetAwaiter().GetResult(), TimedOut: true);
        }

        return new CliRunResult(
            proc.ExitCode,
            stdoutTask.GetAwaiter().GetResult(),
            stderrTask.GetAwaiter().GetResult(),
            TimedOut: false);
    }

    public string CreateTempDir(string prefix = "WTS_E2E_Proc")
    {
        var dir = Path.Combine(Path.GetTempPath(), $"{prefix}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        _tempDirsToDelete.Add(dir);
        return dir;
    }

    private static ProcessStartInfo CreateStartInfo(
        string exePath,
        string args,
        string workingDir,
        bool applyRunAsInvokerIfNeeded)
    {
        var psi = new ProcessStartInfo(exePath, args)
        {
            UseShellExecute = false,
            WorkingDirectory = workingDir
        };

        if (applyRunAsInvokerIfNeeded && !RepoLocator.IsElevated)
            psi.Environment["__COMPAT_LAYER"] = "RunAsInvoker";

        return psi;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        for (int i = _activeScopes.Count - 1; i >= 0; i--)
        {
            try { _activeScopes[i].Dispose(); }
            catch { }
        }
        _activeScopes.Clear();

        foreach (var proc in _trackedProcesses)
        {
            try
            {
                if (!proc.HasExited)
                {
                    proc.Kill(entireProcessTree: true);
                    proc.WaitForExit(3000);
                }
            }
            catch
            {
            }
            finally
            {
                proc.Dispose();
            }
        }

        foreach (var dir in _tempDirsToDelete)
        {
            if (!Directory.Exists(dir)) continue;
            for (int i = 0; i < 6; i++)
            {
                try
                {
                    Directory.Delete(dir, recursive: true);
                    break;
                }
                catch
                {
                    Thread.Sleep(100);
                }
            }
        }
    }
}
