using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace WinTweakStudio.Services;

public static class StartupService
{
    private const string TaskName = "MyTweakerStudio_Autostart";
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StateSubkey = @"Software\MyTweakerStudio";
    public static event Action<bool>? AutostartChanged;

    public static bool IsAutostartEnabled()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(StateSubkey);
            if (k?.GetValue("AutostartEnabled") is int v && v == 1)
                return true;

            using var run = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            if (run?.GetValue("MyTweakerStudio") is string s && !string.IsNullOrWhiteSpace(s))
                return true;
        }
        catch { }
        return false;
    }

    public static (bool Ok, string Message) SetWindowsAutostart(bool enable, string? exePathOverride = null)
    {
        try
        {
            var exe = string.IsNullOrWhiteSpace(exePathOverride) ? Environment.ProcessPath : exePathOverride;
            using var cfg = Registry.CurrentUser.CreateSubKey(StateSubkey);

            if (enable)
            {
                if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
                    return (false, Loc.T("Executable path not found.", "Не найден путь к исполняемому файлу."));

                // Prefer Scheduled Task (runs at logon elevated cleanly without UAC prompt)
                var args = $"/Create /TN \"{TaskName}\" /TR \"\\\"{exe}\\\" --autostart\" /SC ONLOGON /RL HIGHEST /F";
                var (code, _) = RunSchtasks(args);
                if (code == 0)
                {
                    using var run = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
                    run?.DeleteValue("MyTweakerStudio", throwOnMissingValue: false);
                    cfg?.SetValue("AutostartEnabled", 1, RegistryValueKind.DWord);
                    AutostartChanged?.Invoke(true);
                    return (true, Loc.T("Autostart enabled via Windows Task Scheduler (background elevated launch).", "Автозапуск с Windows включён (тихий старт через Планировщик задач)."));
                }

                // Fallback to HKCU Run
                using (var run = Registry.CurrentUser.CreateSubKey(RunKeyPath))
                {
                    run?.SetValue("MyTweakerStudio", $"\"{exe}\" --autostart", RegistryValueKind.String);
                }
                cfg?.SetValue("AutostartEnabled", 1, RegistryValueKind.DWord);
                AutostartChanged?.Invoke(true);
                return (true, Loc.T("Autostart enabled via Windows Run registry.", "Автозапуск с Windows включён через реестр Run."));
            }
            else
            {
                var (queryCode, _) = RunSchtasks($"/Query /TN \"{TaskName}\"");
                if (queryCode == 0)
                {
                    var (deleteCode, output) = RunSchtasks($"/Delete /TN \"{TaskName}\" /F");
                    if (deleteCode != 0) return (false, output);
                }
                using var run = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
                run?.DeleteValue("MyTweakerStudio", throwOnMissingValue: false);
                cfg?.SetValue("AutostartEnabled", 0, RegistryValueKind.DWord);
                AutostartChanged?.Invoke(false);
                return (true, Loc.T("Windows autostart disabled.", "Автозапуск с Windows отключён."));
            }
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    private static (int ExitCode, string Output) RunSchtasks(string arguments)
    {
        try
        {
            var psi = new ProcessStartInfo("schtasks.exe", arguments)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var p = Process.Start(psi);
            if (p == null) return (-1, "");
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(5000))
            {
                p.Kill(entireProcessTree: true);
                return (-1, Loc.T("Task Scheduler command timed out.", "Превышено время ожидания Планировщика задач."));
            }
            var output = stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult();
            return (p.ExitCode, output);
        }
        catch
        {
            return (-1, "");
        }
    }
}

public sealed class TrayIconService : IDisposable
{
    public const int WM_TRAYICON = 0x8000 + 101;
    public const int WM_COMMAND = 0x0111;
    public const int CmdOpen = 1001;
    public const int CmdReapply = 1002;
    public const int CmdExit = 1003;

    private const int NIM_ADD = 0x00000000;
    private const int NIM_MODIFY = 0x00000001;
    private const int NIM_DELETE = 0x00000002;
    private const int NIF_MESSAGE = 0x00000001;
    private const int NIF_ICON = 0x00000002;
    private const int NIF_TIP = 0x00000004;
    private const int WM_LBUTTONDBLCLK = 0x0203;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_RBUTTONUP = 0x0205;

    private readonly nint _hwnd;
    private nint _hIcon;
    private bool _added;

    public event Action? OpenRequested;
    public event Action? ReapplyRequested;
    public event Action? ExitRequested;

    public TrayIconService(nint hwnd, string tooltip = "MyTweakerStudio 1.4.0")
    {
        _hwnd = hwnd;
        EnsureIcon();
        Show(tooltip);
    }

    private void EnsureIcon()
    {
        if (_hIcon != nint.Zero) return;
        try
        {
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exe) && File.Exists(exe))
            {
                ushort idx = 0;
                _hIcon = ExtractAssociatedIconW(nint.Zero, exe, ref idx);
            }
        }
        catch { }
        if (_hIcon == nint.Zero)
            _hIcon = LoadIconW(nint.Zero, (nint)32512);
    }

    public void UpdateIcon(nint newHIcon, string? tooltip = null)
    {
        if (_hwnd == nint.Zero || newHIcon == nint.Zero) return;
        if (_hIcon != nint.Zero && _hIcon != newHIcon)
            DestroyIcon(_hIcon);
        _hIcon = newHIcon;
        Show(tooltip ?? "MyTweakerStudio 1.4.0");
    }

    public void Show(string tooltip)
    {
        if (_hwnd == nint.Zero) return;
        var nid = CreateData(tooltip);
        if (_added)
        {
            Shell_NotifyIconW(NIM_MODIFY, ref nid);
        }
        else
        {
            _added = Shell_NotifyIconW(NIM_ADD, ref nid);
        }
    }

    public bool HandleWindowMessage(int msg, nint wParam, nint lParam)
    {
        if (msg == WM_TRAYICON)
        {
            int mouseMsg = (int)(lParam.ToInt64() & 0xFFFF);
            if (mouseMsg is WM_LBUTTONDBLCLK or WM_LBUTTONUP)
            {
                OpenRequested?.Invoke();
                return true;
            }
            if (mouseMsg == WM_RBUTTONUP)
            {
                ShowContextMenu();
                return true;
            }
        }
        else if (msg == WM_COMMAND)
        {
            int cmd = (int)(wParam.ToInt64() & 0xFFFF);
            if (cmd == CmdOpen) { OpenRequested?.Invoke(); return true; }
            if (cmd == CmdReapply) { ReapplyRequested?.Invoke(); return true; }
            if (cmd == CmdExit) { ExitRequested?.Invoke(); return true; }
        }
        return false;
    }

    private void ShowContextMenu()
    {
        var menu = CreatePopupMenu();
        if (menu == nint.Zero) return;
        try
        {
            AppendMenuW(menu, 0, (nuint)CmdOpen, Loc.T("Open MyTweakerStudio", "Открыть MyTweakerStudio"));
            AppendMenuW(menu, 0, (nuint)CmdReapply, Loc.T("Re-apply Notification Styler", "Применить стиль уведомлений"));
            AppendMenuW(menu, 0x0800, 0, null);
            AppendMenuW(menu, 0, (nuint)CmdExit, Loc.T("Exit", "Выход"));

            GetCursorPos(out var pt);
            SetForegroundWindow(_hwnd);
            int chosen = TrackPopupMenu(menu, 0x0100 /* TPM_RETURNCMD */, pt.X, pt.Y, 0, _hwnd, nint.Zero);
            if (chosen == CmdOpen) OpenRequested?.Invoke();
            else if (chosen == CmdReapply) ReapplyRequested?.Invoke();
            else if (chosen == CmdExit) ExitRequested?.Invoke();
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    private NOTIFYICONDATAW CreateData(string tip)
    {
        return new NOTIFYICONDATAW
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATAW>(),
            hWnd = _hwnd,
            uID = 1,
            uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
            uCallbackMessage = WM_TRAYICON,
            hIcon = _hIcon,
            szTip = tip.Length > 120 ? tip[..120] : tip
        };
    }

    public void Dispose()
    {
        if (_added && _hwnd != nint.Zero)
        {
            var nid = CreateData("");
            Shell_NotifyIconW(NIM_DELETE, ref nid);
            _added = false;
        }
        if (_hIcon != nint.Zero)
        {
            DestroyIcon(_hIcon);
            _hIcon = nint.Zero;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public int cbSize;
        public nint hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public nint hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIconW(int dwMessage, ref NOTIFYICONDATAW lpData);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern nint ExtractAssociatedIconW(nint hInst, string pszIconPath, ref ushort piIcon);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint LoadIconW(nint hInstance, nint lpIconName);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint hIcon);

    [DllImport("user32.dll")]
    private static extern nint CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenuW(nint hMenu, uint uFlags, nuint uIDNewItem, string? lpNewItem);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(nint hMenu);

    [DllImport("user32.dll")]
    private static extern int TrackPopupMenu(nint hMenu, uint uFlags, int x, int y, int nReserved, nint hWnd, nint prcRect);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint hWnd);
}
