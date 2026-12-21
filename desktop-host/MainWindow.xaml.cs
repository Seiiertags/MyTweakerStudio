using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using WinTweakStudio.Controls;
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

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    private readonly AppState _state = new();
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(3.4) };
    private readonly DispatcherTimer _ramTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly DispatcherTimer _shellWatcherTimer = new() { Interval = TimeSpan.FromSeconds(4.5) };
    private TrayIconService? _tray;
    private string _currentPage = "home";
    private string? _pendingCategory;
    private bool _shellCheckRunning;
    private bool _ramCheckRunning;
    private bool _guardCheckRunning;
    private int _guardTickCounter;
    internal bool IsReadyForActivation { get; private set; }

    internal void ActivateFromLaunch(string? pluginPath)
    {
        Show();
        ShowInTaskbar = true;
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        if (!string.IsNullOrWhiteSpace(pluginPath) &&
            pluginPath.EndsWith(PluginSystemService.PluginExtension, StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(pluginPath))
        {
            var dialog = new PluginInstallWindow(_state, pluginPath) { Owner = this };
            if (dialog.ShowDialog() == true) ShowPage("workshop");
        }
    }

    private DashboardView? _dashboardView;
    private TweaksView? _tweaksView;
    private WorkshopView? _workshopView;
    private AutomationView? _automationView;
    private MemoryView? _memoryView;
    private AchievementsView? _achievementsView;
    private SystemInfoView? _sysInfoView;
    private CustomizationView? _customView;
    private readonly Dictionary<string, PluginTabView> _pluginTabViews = new();
    private string _lastPluginTabsSig = "";
    private readonly NewYearOverlay _newYearOverlay = new();
    private string _latestUpdateUrl = UpdateCheckService.ReleasesPageUrl;
    private int _steamCheckCounter;

    public MainWindow()
    {
        Anim.EnsureInitialized();
        InitializeComponent();

        if (RootFrame.Child is Grid rootGrid)
        {
            Grid.SetColumnSpan(_newYearOverlay, 2);
            Panel.SetZIndex(_newYearOverlay, 20);
            rootGrid.Children.Add(_newYearOverlay);
            _newYearOverlay.AttachWindow(this);
        }

        _state.StateUpdated += RefreshChromeStats;
        _state.SingleTweakUpdated += (_, _) => RefreshChromeStats();
        _state.RamUpdated += RefreshRamLabel;
        _state.ToastRequested += ShowToast;
        _state.Achievements.AchievementsChanged += RefreshChromeStats;
        AppIconRenderer.IconUpdated += OnDynamicIconUpdated;
        ThemeManager.ThemeApplied += OnThemeAppliedUpdateTray;
        Loc.LanguageChanged += ApplyLocalization;
        StartupService.AutostartChanged += OnAutostartChanged;
        _state.NavigateRequested += (page, cat) =>
        {
            _pendingCategory = cat;
            ShowPage(page);
        };

        _toastTimer.Tick += (_, _) => HideToast();
        _ramTimer.Tick += async (_, _) =>
        {
            if (!_ramCheckRunning && !_state.IsDisposedSafe && IsVisible && WindowState != WindowState.Minimized)
            {
                _ramCheckRunning = true;
                try { await _state.RefreshRamOnlyAsync(); }
                catch (Exception ex) { _state.Notify(ex.Message, true); }
                finally { _ramCheckRunning = false; }
            }
        };

        _shellWatcherTimer.Tick += async (_, _) =>
        {
            if (!_shellCheckRunning && !_state.IsDisposedSafe && NotificationStylerService.IsStylerEnabledInMemoryOrRegistry(_state.Payload.Memory))
            {
                _shellCheckRunning = true;
                try { await Task.Run(() => NotificationStylerService.CheckAndAttachNewShellProcesses(_state.Payload.Memory)); }
                catch (Exception ex) { _state.Notify(ex.Message, true); }
                finally { _shellCheckRunning = false; }
            }

            _steamCheckCounter++;
            if (_steamCheckCounter >= 4)
            {
                _steamCheckCounter = 0;
                _ = Task.Run(() => _state.Achievements.CheckSteamRunning());
            }

            if (!_guardCheckRunning && !_state.IsDisposedSafe && _state.Payload.Memory.AutoReapplyEnabled)
            {
                _guardTickCounter++;
                if (_guardTickCounter >= 60)
                {
                    _guardTickCounter = 0;
                    _guardCheckRunning = true;
                    try
                    {
                        var guardRes = await Task.Run(() => CoreBridge.CheckAndReapplyGuard(_state.MemoryPath));
                        if (guardRes.Ok && guardRes.RestoredIds.Count > 0)
                        {
                            await _state.ReloadAsync(this);
                            _state.Notify(Loc.T(
                                $"Auto-reapplied {guardRes.RestoredIds.Count} drifted tweak(s).",
                                $"Авто-защита восстановила {guardRes.RestoredIds.Count} слетевший(их) твик(а)."));
                        }
                    }
                    catch { /* Best-effort periodic drift guard */ }
                    finally { _guardCheckRunning = false; }
                }
            }
        };

        StateChanged += (_, _) => SyncWindowMaximizedState();
        Closed += (_, _) =>
        {
            _ramTimer.Stop();
            _toastTimer.Stop();
            _shellWatcherTimer.Stop();
            _tray?.Dispose();
            AppIconRenderer.IconUpdated -= OnDynamicIconUpdated;
            ThemeManager.ThemeApplied -= OnThemeAppliedUpdateTray;
            AppIconRenderer.Cleanup();
            Loc.LanguageChanged -= ApplyLocalization;
            StartupService.AutostartChanged -= OnAutostartChanged;
            _state.Dispose();
        };

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
            if (App.IsAutostartLaunch || StartupService.IsAutostartEnabled())
            {
                EnsureTray();
            }
        };

        Loaded += async (_, _) =>
        {
            PluginSystemService.RegisterMtpFileAssociation();
            await _state.ReloadAsync(this, forceTheme: true);
            ApplyLocalization();
            await _state.CheckEmergencyRecoveryOnStartupAsync();
            if (_state.Payload.Memory.AutoReapplyEnabled)
            {
                try
                {
                    var guardRes = await Task.Run(() => CoreBridge.CheckAndReapplyGuard(_state.MemoryPath));
                    if (guardRes.Ok && guardRes.RestoredIds.Count > 0)
                    {
                        await _state.ReloadAsync(this);
                        _state.Notify(Loc.T(
                            $"Auto-reapplied {guardRes.RestoredIds.Count} reverted tweak(s) after startup.",
                            $"Авто-защита восстановила {guardRes.RestoredIds.Count} слетевший(их) твик(а) после запуска."));
                    }
                }
                catch { /* Keep startup resilient */ }
            }
            ShowPage("home");
            _ramTimer.Start();
            _shellWatcherTimer.Start();

            if (NotificationStylerService.IsStylerEnabledInMemoryOrRegistry(_state.Payload.Memory))
            {
                await Task.Run(() => NotificationStylerService.ApplyNow(NotificationStylerService.LoadConfig()));
            }
            else if (NotificationStylerService.IsRegistryFlagEnabled())
            {
                // Clean up stale registry flag / injected DLL left over from before an update or disable.
                await Task.Run(NotificationStylerService.DisableAndPersist);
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
            IsReadyForActivation = true;
            (Application.Current as App)?.DrainActivations(this);

            // Evaluate startup achievements (First Meeting with PC specs, Steam, Night Owl) in background
            _ = Task.Run(() => _state.Achievements.EvaluateStartup(_state.MemoryPath));

            // Check GitHub releases for updates without blocking UI
            _ = CheckGitHubUpdatesAsync();
        };
    }

    private void OnDynamicIconUpdated(ImageSource bmp)
    {
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (SidebarBrandImage != null) SidebarBrandImage.Source = bmp;
        });
    }

    private void OnThemeAppliedUpdateTray()
    {
        if (_tray == null) return;
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                var preset = ThemeManager.Presets.FirstOrDefault(p => p.Id == ThemeManager.ActiveThemeId) ?? ThemeManager.Presets[0];
                var accent = ThemeManager.ParseColor(_state.Payload.Memory.Customization.AccentHex, ThemeManager.ParseColor(preset.DefaultAccentHex, Colors.MediumPurple));
                var hIcon = AppIconRenderer.CreateHIcon(preset, accent, 32);
                if (hIcon != nint.Zero) _tray.UpdateIcon(hIcon, "MyTweakerStudio 1.4.0");
            }
            catch { }
        });
    }

    private async Task CheckGitHubUpdatesAsync()
    {
        try
        {
            var res = await UpdateCheckService.CheckForUpdatesAsync();
            if (res.Ok && res.UpdateAvailable && !_state.IsDisposedSafe)
            {
                _latestUpdateUrl = res.ReleaseUrl;
                await Dispatcher.InvokeAsync(() =>
                {
                    UpdateTitleText.Text = Loc.T(
                        $"Update available: v{res.LatestVersion} (current v{res.CurrentVersion})",
                        $"Доступно обновление: v{res.LatestVersion} (текущая v{res.CurrentVersion})");
                    UpdateDescText.Text = string.IsNullOrWhiteSpace(res.ReleaseNotes)
                        ? Loc.T("A newer release is available on GitHub.", "На GitHub вышла новая версия MyTweakerStudio.")
                        : res.ReleaseNotes;
                    UpdateOpenBtn.Content = Loc.T("Open on GitHub", "Открыть на GitHub");
                    UpdateBanner.Visibility = Visibility.Visible;
                    _state.Notify(res.Message, false);
                });
            }
        }
        catch { }
    }

    private void OnOpenUpdateClick(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_latestUpdateUrl) { UseShellExecute = true });
        }
        catch { }
    }

    private void OnDismissUpdateClick(object sender, RoutedEventArgs e)
    {
        UpdateBanner.Visibility = Visibility.Collapsed;
    }

    private void OnAutostartChanged(bool enabled)
    {
        if (enabled) Dispatcher.BeginInvoke(new Action(EnsureTray));
    }

    private void EnsureTray()
    {
        if (_tray != null || _state.IsDisposedSafe) return;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == nint.Zero) return;
        _tray = new TrayIconService(hwnd, "MyTweakerStudio 1.4.0");
        _tray.OpenRequested += () => Dispatcher.Invoke(() => ActivateFromLaunch(null));
        _tray.ReapplyRequested += async () =>
        {
            try
            {
                if (!NotificationStylerService.IsStylerEnabledInMemoryOrRegistry(_state.Payload.Memory))
                {
                    _state.Notify(Loc.T("Notification Styler is disabled.", "Стилизатор Центра уведомлений отключён."));
                    return;
                }
                var result = await Task.Run(() => NotificationStylerService.ApplyNow(NotificationStylerService.LoadConfig(), forceReattach: true));
                _state.Notify(result.Message, !result.Ok);
            }
            catch (Exception ex) { _state.Notify(ex.Message, true); }
        };
        _tray.ExitRequested += () => Dispatcher.Invoke(Close);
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
                    mmi.ptMaxPosition.X = mi.rcWork.Left - mi.rcMonitor.Left;
                    mmi.ptMaxPosition.Y = mi.rcWork.Top - mi.rcMonitor.Top;
                    mmi.ptMaxSize.X = mi.rcWork.Right - mi.rcWork.Left;
                    mmi.ptMaxSize.Y = mi.rcWork.Bottom - mi.rcWork.Top;
                    mmi.ptMaxTrackSize.X = mmi.ptMaxSize.X;
                    mmi.ptMaxTrackSize.Y = mmi.ptMaxSize.Y;

                    double dpiScale = 1.0;
                    try
                    {
                        var dpi = GetDpiForWindow(hwnd);
                        if (dpi > 0) dpiScale = dpi / 96.0;
                    }
                    catch { }
                    mmi.ptMinTrackSize.X = (int)Math.Ceiling(MinWidth * dpiScale);
                    mmi.ptMinTrackSize.Y = (int)Math.Ceiling(MinHeight * dpiScale);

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
        if (TryFindResource(max ? "IconRestore" : "IconMaximize") is Geometry geo)
            MaxBtnIcon.Data = geo;
        System.Windows.Automation.AutomationProperties.SetName(
            MaxBtn,
            max ? Loc.T("Restore", "Восстановить") : Loc.T("Maximize", "Развернуть"));
        RootFrame.BorderThickness = max ? new Thickness(0) : new Thickness(1);
        RootFrame.Margin = max ? new Thickness(0) : new Thickness(0);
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
        NavAchievementsLabel.Text = Loc.T("nav_achievements");
        NavSystemInfoLabel.Text = Loc.T("nav_sysinfo");
        NavCustomLabel.Text = Loc.T("nav_custom");
        AppSubText.Text = Loc.T("app_sub");
        System.Windows.Automation.AutomationProperties.SetName(NavHome, NavHomeLabel.Text);
        System.Windows.Automation.AutomationProperties.SetName(NavTweaks, NavTweaksLabel.Text);
        System.Windows.Automation.AutomationProperties.SetName(NavWorkshop, NavWorkshopLabel.Text);
        System.Windows.Automation.AutomationProperties.SetName(NavAutomation, NavAutomationLabel.Text);
        System.Windows.Automation.AutomationProperties.SetName(NavMemory, NavMemoryLabel.Text);
        System.Windows.Automation.AutomationProperties.SetName(NavAchievements, NavAchievementsLabel.Text);
        System.Windows.Automation.AutomationProperties.SetName(NavSystemInfo, NavSystemInfoLabel.Text);
        System.Windows.Automation.AutomationProperties.SetName(NavCustom, NavCustomLabel.Text);

        SidebarMemTitle.Text = Loc.T("sidebar_mem_ok");
        RestartExplorerLabel.Text = Loc.T("restart_explorer");
        System.Windows.Automation.AutomationProperties.SetName(RestartExplorerBtn, RestartExplorerLabel.Text);
        LangBtn.Content = Loc.IsEnglish ? "EN" : "RU";
        HelpBtnLabel.Text = Loc.T("help_btn");
        System.Windows.Automation.AutomationProperties.SetName(HelpBtn, HelpBtnLabel.Text);
        System.Windows.Automation.AutomationProperties.SetName(MinBtn, Loc.T("Minimize", "Свернуть"));
        System.Windows.Automation.AutomationProperties.SetName(CloseBtn, Loc.T("Close", "Закрыть"));
        SyncWindowMaximizedState();
        BreadcrumbText.Text = GetBreadcrumb(_currentPage);
        RefreshChromeStats();
    }

    private string GetBreadcrumb(string page)
    {
        if (page.StartsWith("plugin_tab:", StringComparison.Ordinal))
        {
            var id = page["plugin_tab:".Length..];
            var mod = _state.Payload.Memory.Mods.FirstOrDefault(m => m.Id == id);
            if (mod != null)
                return mod.SettingsValues.TryGetValue("tab_title", out var t) && !string.IsNullOrWhiteSpace(t) ? t : mod.Name;
        }
        return page switch
        {
            "tweaks" => Loc.T("nav_tweaks"),
            "workshop" => Loc.T("nav_workshop"),
            "automation" => Loc.T("nav_automation"),
            "memory" => Loc.T("nav_memory"),
            "achievements" => Loc.T("nav_achievements"),
            "sysinfo" => Loc.T("nav_sysinfo"),
            "custom" => Loc.T("nav_custom"),
            _ => Loc.T("nav_home")
        };
    }

    private async void OnToggleLanguageClick(object sender, RoutedEventArgs e)
    {
        var next = CloneCustom(_state.Payload.Memory.Customization);
        next.Language = Loc.IsEnglish ? "ru" : "en";
        if (await _state.SaveCustomizationAsync(next, this))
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
        AchievementsBadge.Text = $"{_state.Achievements.UnlockedCount}/{AchievementService.Catalog.Count}";
        WorkshopBadge.Text = activeMods > 0 ? $"{activeMods} ON" : "LOCAL";
        SidebarMemInfo.Text = modifiedCount == 0
            ? Loc.T("sidebar_mem_zero")
            : (Loc.IsEnglish ? $"Saved rollbacks: {modifiedCount}" : $"Запомнено откатов: {modifiedCount}");

        var acc = _state.ActiveAccount;
        AccountNameText.Text = acc != null ? acc.Username : Loc.T("guest_local");
        if (!string.IsNullOrEmpty(acc?.Username))
        {
            AccountGlyph.Text = acc.Username[..1].ToUpperInvariant();
            AccountGlyph.Visibility = Visibility.Visible;
            AccountVectorIcon.Visibility = Visibility.Collapsed;
        }
        else
        {
            AccountGlyph.Visibility = Visibility.Collapsed;
            AccountVectorIcon.Visibility = Visibility.Visible;
        }
        System.Windows.Automation.AutomationProperties.SetName(AccountCardBtn, AccountNameText.Text);
        SidebarOsText.Text = $"{(sys.IsAdmin ? Loc.T("admin_role") : Loc.T("user_role"))} · {sys.OsDisplay}";
        TopOsChip.Text = sys.IsWindows11 ? $"WINDOWS 11 · {sys.Build}" : $"WINDOWS 10 · {sys.Build}";
        TopRamChip.Text = string.Format(Loc.T("ram_free_fmt"), sys.MemoryLoadPercent, sys.AvailableRamMb / 1024.0);

        RestartExplorerBtn.Visibility = _state.ExplorerRestartSuggested ? Visibility.Visible : Visibility.Collapsed;
        RebuildPluginTabs();
    }

    private void RebuildPluginTabs()
    {
        var tabMods = _state.Payload.Memory.Mods
            .Where(m => m.Enabled && string.Equals(m.Kind, "plugin_tab", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var sig = string.Join("|", tabMods.Select(m => $"{m.Id}:{m.Version}:{m.Name}:{(m.SettingsValues.TryGetValue("tab_title", out var tt) ? tt : "")}"));
        if (sig == _lastPluginTabsSig)
        {
            HighlightPluginTabButtons();
            return;
        }
        _lastPluginTabsSig = sig;

        PluginTabsPanel.Children.Clear();
        if (tabMods.Count == 0)
        {
            PluginTabsPanel.Visibility = Visibility.Collapsed;
            _pluginTabViews.Clear();
            if (_currentPage.StartsWith("plugin_tab:", StringComparison.Ordinal))
                ShowPage("home");
            return;
        }
        PluginTabsPanel.Visibility = Visibility.Visible;

        // Remove cached views for disabled/deleted mods
        var activeIds = tabMods.Select(m => m.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var dead in _pluginTabViews.Keys.Where(k => !activeIds.Contains(k)).ToList())
            _pluginTabViews.Remove(dead);
        if (_currentPage.StartsWith("plugin_tab:", StringComparison.Ordinal) &&
            !activeIds.Contains(_currentPage["plugin_tab:".Length..]))
        {
            ShowPage("home");
        }

        var header = new TextBlock
        {
            Text = Loc.T("PLUGINS", "ПЛАГИНЫ"),
            FontSize = 9.5,
            FontWeight = FontWeights.SemiBold,
            Opacity = 0.72,
            Margin = new Thickness(4, 4, 0, 6)
        };
        header.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        PluginTabsPanel.Children.Add(header);

        foreach (var mod in tabMods)
        {
            var title = mod.SettingsValues.TryGetValue("tab_title", out var tt) && !string.IsNullOrWhiteSpace(tt) ? tt : mod.Name;
            var iconKey = mod.SettingsValues.TryGetValue("tab_icon", out var ik) && !string.IsNullOrWhiteSpace(ik) ? ik : "IconSpark";
            var badgeText = mod.SettingsValues.TryGetValue("tab_badge", out var bt) && !string.IsNullOrWhiteSpace(bt) ? bt : "MTP";
            var pageTag = $"plugin_tab:{mod.Id}";

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var icon = AppIcons.Create(iconKey, 15);
            icon.Margin = new Thickness(0, 0, 10, 0);
            Grid.SetColumn(icon, 0);
            grid.Children.Add(icon);

            var lbl = new TextBlock
            {
                Text = title,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(lbl, 1);
            grid.Children.Add(lbl);

            if (!string.IsNullOrWhiteSpace(badgeText) && !string.Equals(badgeText, title, StringComparison.OrdinalIgnoreCase))
            {
                var badge = new Border
                {
                    Style = (Style)Application.Current.Resources["AppBadge"],
                    Margin = new Thickness(6, 0, 0, 0),
                    Padding = new Thickness(6, 1.5, 6, 1.5)
                };
                badge.SetResourceReference(Border.BackgroundProperty, "SuccessSoftBrush");
                var badgeTb = new TextBlock
                {
                    Text = badgeText.ToUpperInvariant(),
                    FontSize = 8.5,
                    FontWeight = FontWeights.Bold,
                    FontFamily = ThemeManager.ResolveMonoFont()
                };
                badgeTb.SetResourceReference(TextBlock.ForegroundProperty, "SuccessBrush");
                badge.Child = badgeTb;
                Grid.SetColumn(badge, 2);
                grid.Children.Add(badge);
            }

            var btn = new Button
            {
                Style = (Style)Application.Current.Resources["NavBtn"],
                Tag = pageTag,
                Content = grid
            };
            btn.Click += OnNavClick;
            PluginTabsPanel.Children.Add(btn);
        }
        HighlightPluginTabButtons();
    }

    private void HighlightPluginTabButtons()
    {
        foreach (var child in PluginTabsPanel.Children)
        {
            if (child is not Button btn) continue;
            bool active = Equals(btn.Tag, _currentPage);
            if (active)
            {
                btn.SetResourceReference(BackgroundProperty, "AccentSoftBrush");
                btn.SetResourceReference(ForegroundProperty, "AccentTextBrush");
            }
            else
            {
                btn.Background = Brushes.Transparent;
                btn.SetResourceReference(ForegroundProperty, "TextMutedBrush");
            }
            btn.FontWeight = active ? FontWeights.SemiBold : FontWeights.Medium;
        }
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

    private void OnAccountCardClick(object sender, RoutedEventArgs e)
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
            if (active)
            {
                btn.SetResourceReference(BackgroundProperty, "AccentSoftBrush");
                btn.SetResourceReference(ForegroundProperty, "AccentTextBrush");
            }
            else
            {
                btn.Background = Brushes.Transparent;
                btn.SetResourceReference(ForegroundProperty, "TextMutedBrush");
            }
            btn.FontWeight = active ? FontWeights.SemiBold : FontWeights.Medium;
        }

        bool isPluginPage = page.StartsWith("plugin_tab:", StringComparison.Ordinal);
        NavIndicator.Opacity = isPluginPage ? 0.0 : 1.0;
        if (!isPluginPage)
            AnimateSidebarIndicator(activeIdx * 41.0);
        HighlightPluginTabButtons();

        UserControl view;
        if (page.StartsWith("plugin_tab:", StringComparison.Ordinal))
        {
            var modId = page["plugin_tab:".Length..];
            var mod = _state.Payload.Memory.Mods.FirstOrDefault(m => m.Id == modId && m.Enabled);
            if (mod != null)
            {
                if (!_pluginTabViews.TryGetValue(modId, out var existing))
                {
                    existing = new PluginTabView(_state, mod);
                    _pluginTabViews[modId] = existing;
                }
                view = existing;
            }
            else
            {
                view = _dashboardView ??= new DashboardView(_state);
            }
        }
        else
        {
            view = page switch
            {
                "tweaks" => _tweaksView ??= new TweaksView(_state),
                "workshop" => _workshopView ??= new WorkshopView(_state, this),
                "automation" => _automationView ??= new AutomationView(_state),
                "memory" => _memoryView ??= new MemoryView(_state),
                "achievements" => _achievementsView ??= new AchievementsView(_state),
                "sysinfo" => _sysInfoView ??= new SystemInfoView(_state),
                "custom" => _customView ??= new CustomizationView(_state, this),
                _ => _dashboardView ??= new DashboardView(_state)
            };
        }

        if (page == "tweaks" && _tweaksView != null && _pendingCategory != null)
        {
            _tweaksView.SelectCategory(_pendingCategory);
            _pendingCategory = null;
        }

        if (changedPage)
        {
            ViewHost.Content = view;
            Anim.FadeSlideIn(view, 14, 0, 0.988);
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
            if (TryFindResource(isError ? "IconWarning" : "IconCheck") is Geometry toastGeo)
                ToastIconPath.Data = toastGeo;
            ToastIconPath.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, isError ? "DangerBrush" : "SuccessBrush");
            ToastBorder.SetResourceReference(Border.BorderBrushProperty, isError ? "DangerBrush" : "SuccessBrush");

            double mult = ThemeManager.AnimationMultiplier;
            if (mult <= 0.01)
            {
                ToastBorder.BeginAnimation(OpacityProperty, null);
                ToastTransform.BeginAnimation(TranslateTransform.YProperty, null);
                ToastBorder.Opacity = 1;
                ToastTransform.Y = 0;
            }
            else
            {
                if (ToastBorder.Opacity <= 0.01)
                {
                    ToastTransform.BeginAnimation(TranslateTransform.YProperty, null);
                    ToastTransform.Y = 18;
                }
                var dur = TimeSpan.FromMilliseconds(220 * mult);
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                var opAnim = new DoubleAnimation(1, dur) { EasingFunction = ease };
                var trAnim = new DoubleAnimation(0, dur) { EasingFunction = ease };
                Timeline.SetDesiredFrameRate(opAnim, 120);
                Timeline.SetDesiredFrameRate(trAnim, 120);
                ToastBorder.BeginAnimation(OpacityProperty, opAnim);
                ToastTransform.BeginAnimation(TranslateTransform.YProperty, trAnim);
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
            ToastBorder.BeginAnimation(OpacityProperty, null);
            ToastTransform.BeginAnimation(TranslateTransform.YProperty, null);
            ToastBorder.Opacity = 0;
            ToastTransform.Y = 18;
            return;
        }
        var dur = TimeSpan.FromMilliseconds(200 * mult);
        var opAnim = new DoubleAnimation(0, dur);
        var trAnim = new DoubleAnimation(18, dur);
        Timeline.SetDesiredFrameRate(opAnim, 120);
        Timeline.SetDesiredFrameRate(trAnim, 120);
        ToastBorder.BeginAnimation(OpacityProperty, opAnim);
        ToastTransform.BeginAnimation(TranslateTransform.YProperty, trAnim);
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
