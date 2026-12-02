using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using WinTweakStudio.Models;
using WinTweakStudio.Services;
using WinTweakStudio.Themes;
using WinTweakStudio.Views;

namespace WinTweakStudio;

public partial class MainWindow : Window
{
    private const int WM_GETMINMAXINFO = 0x0024;
    private const uint MONITOR_DEFAULTTONEAREST = 0x00000002;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public POINT ptReserved;
        public POINT ptMaxSize;
        public POINT ptMaxPosition;
        public POINT ptMinTrackSize;
        public POINT ptMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(nint hMonitor, ref MONITORINFO lpmi);

    private readonly AppState _state = new();
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(3.4) };
    private readonly DispatcherTimer _ramTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly DispatcherTimer _shellWatcherTimer = new() { Interval = TimeSpan.FromSeconds(4.5) };
    private TrayIconService? _tray;
    private string _currentPage = "home";
    private string? _pendingCategory;

    private DashboardView? _dashboardView;
    private TweaksView? _tweaksView;
    private WorkshopView? _workshopView;
    private AutomationView? _automationView;
    private MemoryView? _memoryView;
    private SystemInfoView? _sysInfoView;
    private CustomizationView? _customView;

    public MainWindow()
    {
        InitializeComponent();

        _state.StateUpdated += RefreshChromeStats;
        _state.SingleTweakUpdated += (_, _) => RefreshChromeStats();
        _state.RamUpdated += RefreshRamLabel;
        _state.ToastRequested += ShowToast;
        Loc.LanguageChanged += ApplyLocalization;
        _state.NavigateRequested += (page, cat) =>
        {
            _pendingCategory = cat;
            ShowPage(page);
        };

        _toastTimer.Tick += (_, _) => HideToast();
        _ramTimer.Tick += async (_, _) =>
        {
            if (IsVisible && WindowState != WindowState.Minimized)
            {
                await _state.RefreshRamOnlyAsync();
            }
        };

        _shellWatcherTimer.Tick += async (_, _) =>
        {
            if (!_state.IsDisposedSafe && NotificationStylerService.IsStylerEnabledInMemoryOrRegistry(_state.Payload.Memory))
            {
                await Task.Run(() => NotificationStylerService.CheckAndAttachNewShellProcesses(_state.Payload.Memory));
            }
        };

        StateChanged += (_, _) => SyncWindowMaximizedState();
        Closed += (_, _) =>
        {
            _shellWatcherTimer.Stop();
            _tray?.Dispose();
            Loc.LanguageChanged -= ApplyLocalization;
            _state.Dispose();
        };

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
            if (App.IsAutostartLaunch || StartupService.IsAutostartEnabled())
            {
                _tray = new TrayIconService(hwnd, "MyTweakerStudio 1.3.2");
                _tray.OpenRequested += () => Dispatcher.Invoke(() =>
                {
                    Show();
                    ShowInTaskbar = true;
                    WindowState = WindowState.Normal;
                    Activate();
                });
                _tray.ReapplyRequested += () => _ = Task.Run(() =>
                {
                    var cfg = NotificationStylerService.LoadConfig();
                    NotificationStylerService.ApplyNow(cfg, forceReattach: true);
                });
                _tray.ExitRequested += () => Dispatcher.Invoke(Close);
            }
        };

        Loaded += async (_, _) =>
        {
            PluginSystemService.RegisterMtpFileAssociation();
            await _state.ReloadAsync(this, forceTheme: true);
            ApplyLocalization();
            await _state.CheckEmergencyRecoveryOnStartupAsync();
            ShowPage("home");
            _ramTimer.Start();

            if (NotificationStylerService.IsStylerEnabledInMemoryOrRegistry(_state.Payload.Memory))
            {
                await Task.Run(() => NotificationStylerService.ApplyNow(NotificationStylerService.LoadConfig()));
                _shellWatcherTimer.Start();
            }

            if (App.IsAutostartLaunch)
            {
                ShowInTaskbar = false;
                Hide();
            }

            var startupPlugin = App.StartupPluginPath;
            if (!string.IsNullOrWhiteSpace(startupPlugin) && System.IO.File.Exists(startupPlugin))
            {
                Show();
                ShowInTaskbar = true;
                WindowState = WindowState.Normal;
                var dlg = new PluginInstallWindow(_state, startupPlugin) { Owner = this };
                if (dlg.ShowDialog() == true)
                {
                    if (NotificationStylerService.IsStylerEnabledInMemoryOrRegistry(_state.Payload.Memory) && !_shellWatcherTimer.IsEnabled)
                        _shellWatcherTimer.Start();
                    ShowPage("workshop");
                }
            }
        };
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (_tray != null && _tray.HandleWindowMessage(msg, wParam, lParam))
        {
            handled = true;
            return nint.Zero;
        }
        if (msg == WM_GETMINMAXINFO)
        {
            var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
            var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
            if (monitor != nint.Zero)
            {
                var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                if (GetMonitorInfo(monitor, ref mi))
                {
                    mmi.ptMaxPosition.X = Math.Abs(mi.rcWork.Left - mi.rcMonitor.Left);
                    mmi.ptMaxPosition.Y = Math.Abs(mi.rcWork.Top - mi.rcMonitor.Top);
                    mmi.ptMaxSize.X = Math.Abs(mi.rcWork.Right - mi.rcWork.Left);
                    mmi.ptMaxSize.Y = Math.Abs(mi.rcWork.Bottom - mi.rcWork.Top);
                    Marshal.StructureToPtr(mmi, lParam, true);
                    handled = true;
                }
            }
        }
        return nint.Zero;
    }

    private void SyncWindowMaximizedState()
    {
        bool max = WindowState == WindowState.Maximized;
        MaxBtn.Content = max ? "❐" : "□";
        RootFrame.BorderThickness = max ? new Thickness(0) : new Thickness(1);
    }

    private void ApplyLocalization()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(ApplyLocalization); return; }
        WorkspaceHeaderText.Text = Loc.T("workspace");
        NavHomeLabel.Text = Loc.T("nav_home");
        NavTweaksLabel.Text = Loc.T("nav_tweaks");
        NavWorkshopLabel.Text = Loc.T("nav_workshop");
        NavAutomationLabel.Text = Loc.T("nav_automation");
        NavMemoryLabel.Text = Loc.T("nav_memory");
        NavSystemInfoLabel.Text = Loc.T("nav_sysinfo");
        NavCustomLabel.Text = Loc.T("nav_custom");
        SidebarMemTitle.Text = Loc.T("sidebar_mem_ok");
        RestartExplorerLabel.Text = Loc.T("restart_explorer");
        LangBtn.Content = Loc.IsEnglish ? "EN" : "RU";
        HelpBtn.Content = Loc.T("help_btn");
        BreadcrumbText.Text = GetBreadcrumb(_currentPage);
        RefreshChromeStats();
    }

    private static string GetBreadcrumb(string page) => page switch
    {
        "tweaks" => Loc.T("nav_tweaks"),
        "workshop" => Loc.T("nav_workshop"),
        "automation" => Loc.T("nav_automation"),
        "memory" => Loc.T("nav_memory"),
        "sysinfo" => Loc.T("nav_sysinfo"),
        "custom" => Loc.T("nav_custom"),
        _ => Loc.T("nav_home")
    };

    private async void OnToggleLanguageClick(object sender, RoutedEventArgs e)
    {
        var next = CloneCustom(_state.Payload.Memory.Customization);
        next.Language = Loc.IsEnglish ? "ru" : "en";
        await _state.SaveCustomizationAsync(next, this);
        _state.Notify(Loc.IsEnglish ? "Interface language: English" : "Язык интерфейса: Русский");
    }

    private void OnHelpSafetyClick(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(this, Loc.EulaFullText(), Loc.T("help_btn"), MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private static AppCustomization CloneCustom(AppCustomization c) => new()
    {
        ThemeId = c.ThemeId,
        AccentHex = c.AccentHex,
        Backdrop = c.Backdrop,
        CornerRadius = c.CornerRadius,
        Density = c.Density,
        AnimationSpeed = c.AnimationSpeed,
        CardLayout = c.CardLayout,
        CardOpacity = c.CardOpacity,
        PortableMemory = c.PortableMemory,
        Language = c.Language,
        EulaAccepted = c.EulaAccepted
    };

    private void RefreshChromeStats()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(RefreshChromeStats); return; }

        var sys = _state.Payload.System;
        var mem = _state.Payload.Memory;
        int compatCount = _state.Payload.Tweaks.Count(t => t.Compatible) + _state.Payload.CustomTweaks.Count;
        int modifiedCount = mem.Baselines.Count;
        int activeMods = mem.Mods.Count(m => m.Enabled);

        TweaksBadge.Text = compatCount.ToString();
        MemoryBadge.Text = modifiedCount.ToString();
        WorkshopBadge.Text = activeMods > 0 ? $"{activeMods} ON" : "LOCAL";
        SidebarMemInfo.Text = modifiedCount == 0
            ? Loc.T("sidebar_mem_zero")
            : (Loc.IsEnglish ? $"Saved rollbacks: {modifiedCount}" : $"Запомнено откатов: {modifiedCount}");

        var acc = _state.ActiveAccount;
        AccountNameText.Text = acc != null ? acc.Username : Loc.T("guest_local");
        AccountGlyph.Text = acc != null ? acc.Username[..1].ToUpperInvariant() : "👤";
        SidebarOsText.Text = $"{(sys.IsAdmin ? Loc.T("admin_role") : Loc.T("user_role"))} · {sys.OsDisplay}";
        TopOsChip.Text = sys.IsWindows11 ? $"WINDOWS 11 · {sys.Build}" : $"WINDOWS 10 · {sys.Build}";
        TopRamChip.Text = string.Format(Loc.T("ram_free_fmt"), sys.MemoryLoadPercent, sys.AvailableRamMb / 1024.0);

        RestartExplorerBtn.Visibility = _state.ExplorerRestartSuggested ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshRamLabel(RamSnapshot ram)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(() => RefreshRamLabel(ram)); return; }
        TopRamChip.Text = string.Format(Loc.T("ram_free_fmt"), ram.MemoryLoadPercent, ram.AvailableRamMb / 1024.0);
    }

    private void OnNavClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string page)
        {
            _pendingCategory = null;
            ShowPage(page);
        }
    }

    private void OnAccountCardClick(object sender, MouseButtonEventArgs e)
    {
        ShowPage("workshop");
    }

    private void ShowPage(string page)
    {
        bool changedPage = _currentPage != page || ViewHost.Content == null;
        _currentPage = page;
        BreadcrumbText.Text = GetBreadcrumb(page);

        int activeIdx = 0;
        for (int i = 0; i < NavPanel.Children.Count; i++)
        {
            if (NavPanel.Children[i] is not Button btn) continue;
            bool active = Equals(btn.Tag, page);
            if (active) activeIdx = i;
            if (active) btn.SetResourceReference(BackgroundProperty, "AccentSoftBrush");
            else btn.Background = Brushes.Transparent;
            btn.SetResourceReference(ForegroundProperty, active ? "AccentBrush" : "MutedBrush");
            btn.FontWeight = active ? FontWeights.SemiBold : FontWeights.Medium;
        }

        AnimateSidebarIndicator(activeIdx * 44.0);

        UserControl view = page switch
        {
            "tweaks" => _tweaksView ??= new TweaksView(_state),
            "workshop" => _workshopView ??= new WorkshopView(_state, this),
            "automation" => _automationView ??= new AutomationView(_state),
            "memory" => _memoryView ??= new MemoryView(_state),
            "sysinfo" => _sysInfoView ??= new SystemInfoView(_state),
            "custom" => _customView ??= new CustomizationView(_state, this),
            _ => _dashboardView ??= new DashboardView(_state)
        };

        if (page == "tweaks" && _tweaksView != null && _pendingCategory != null)
        {
            _tweaksView.SelectCategory(_pendingCategory);
            _pendingCategory = null;
        }

        if (changedPage)
        {
            ViewHost.Content = view;
            Anim.FadeSlideIn(view, 16, 0, 0.985);
        }
    }

    private void AnimateSidebarIndicator(double targetY)
    {
        double mult = ThemeManager.AnimationMultiplier;
        if (mult <= 0.01)
        {
            NavIndicatorTransform.BeginAnimation(TranslateTransform.YProperty, null);
            NavIndicatorTransform.Y = targetY;
            return;
        }
        var anim = new DoubleAnimation(targetY, TimeSpan.FromMilliseconds(210 * mult))
        {
            EasingFunction = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 4 }
        };
        Timeline.SetDesiredFrameRate(anim, 120);
        NavIndicatorTransform.BeginAnimation(TranslateTransform.YProperty, anim);
    }

    private void ShowToast(string message, bool isError)
    {
        Dispatcher.Invoke(() =>
        {
            _toastTimer.Stop();
            ToastText.Text = message;
            ToastIcon.Text = isError ? "!" : "✓";
            ToastIcon.SetResourceReference(TextBlock.ForegroundProperty, isError ? "DangerBrush" : "SuccessBrush");
            ToastBorder.SetResourceReference(Border.BorderBrushProperty, isError ? "DangerBrush" : "SuccessBrush");

            double mult = ThemeManager.AnimationMultiplier;
            if (mult <= 0.01)
            {
                ToastBorder.Opacity = 1;
                ToastTransform.Y = 0;
            }
            else
            {
                var dur = TimeSpan.FromMilliseconds(220 * mult);
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                ToastBorder.BeginAnimation(OpacityProperty, new DoubleAnimation(1, dur) { EasingFunction = ease });
                ToastTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, dur) { EasingFunction = ease });
            }
            _toastTimer.Start();
        });
    }

    private void HideToast()
    {
        _toastTimer.Stop();
        double mult = ThemeManager.AnimationMultiplier;
        if (mult <= 0.01)
        {
            ToastBorder.Opacity = 0;
            return;
        }
        var dur = TimeSpan.FromMilliseconds(200 * mult);
        ToastBorder.BeginAnimation(OpacityProperty, new DoubleAnimation(0, dur));
        ToastTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(18, dur));
    }

    private async void OnRestartExplorerClick(object sender, RoutedEventArgs e)
    {
        var res = await Task.Run(CoreBridge.RestartExplorer);
        if (res.Ok)
        {
            _state.ExplorerRestartSuggested = false;
            RefreshChromeStats();
        }
        _state.Notify(res.Message, !res.Ok);
    }

    private void OnMinClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaxClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
