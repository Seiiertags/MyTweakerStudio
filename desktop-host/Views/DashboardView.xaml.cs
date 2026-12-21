using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using WinTweakStudio.Controls;
using WinTweakStudio.Models;
using WinTweakStudio.Services;
using WinTweakStudio.Themes;

namespace WinTweakStudio.Views;

public partial class DashboardView : UserControl
{
    private readonly AppState _state;
    private readonly Dictionary<string, TextBlock> _catCountLabels = new();
    private bool _tilesBuilt;

    public DashboardView(AppState state)
    {
        InitializeComponent();
        _state = state;
        _state.StateUpdated += Refresh;
        _state.SingleTweakUpdated += (_, _) => { if (IsLoaded) RefreshCountersOnly(); };
        _state.RamUpdated += ram => { if (IsLoaded) UpdateRamOnly(ram); };
        AppIconRenderer.IconUpdated += bmp =>
        {
            if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
            Dispatcher.BeginInvoke(() => { if (HeroBrandImage != null) HeroBrandImage.Source = bmp; });
        };
        Loc.LanguageChanged += () =>
        {
            if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
            if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(() => { _tilesBuilt = false; if (IsLoaded) Refresh(); }); return; }
            _tilesBuilt = false;
            if (IsLoaded) Refresh();
        };
        Loaded += (_, _) =>
        {
            if (AppIconRenderer.CurrentUiIcon != null && HeroBrandImage != null)
                HeroBrandImage.Source = AppIconRenderer.CurrentUiIcon;
            Refresh();
            AnimateDashboardEntrance();
            Anim.StartPulse(HeroAuraRing, 0.45, 0.95, 2200);
        };
        Unloaded += (_, _) => Anim.StopPulse(HeroAuraRing);
    }

    private void AnimateDashboardEntrance()
    {
        Anim.AttachHoverLift(RamMetricCard, -2);
        Anim.AttachHoverLift(CatalogMetricCard, -2);
        Anim.AttachHoverLift(MemoryMetricCard, -2);
        Anim.AttachHoverLift(BenchCard, -2);
        Anim.AttachHoverLift(GuardCard, -2);

        Anim.FadeSlideIn(HeroCard, 10, 0, 0.992);
        Anim.FadeSlideIn(RamMetricCard, 10, 20);
        Anim.FadeSlideIn(CatalogMetricCard, 10, 40);
        Anim.FadeSlideIn(MemoryMetricCard, 10, 60);
        Anim.FadeSlideIn(BenchCard, 10, 75);
        Anim.FadeSlideIn(GuardCard, 10, 95);

        int d = 90;
        foreach (FrameworkElement child in QuickCategoriesPanel.Children)
        {
            Anim.FadeSlideIn(child, 8, d);
            d += 14;
        }
    }

    private void Refresh()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(Refresh); return; }
        if (!IsLoaded) return;
        var sys = _state.Payload.System;
        RefreshCountersOnly();

        HeroTitle1Run.Text = Loc.T("dash_title_1");
        AppIcons.SetButtonContent(DashTweaksBtn, "IconArrowRight", Loc.T("dash_btn_tweaks"), 13.5, 8, iconAfter: true);
        AppIcons.SetButtonContent(DashWorkshopBtn, "IconWorkshop", Loc.T("dash_btn_workshop"), 13.5, 7);
        AppIcons.SetButtonContent(DashAutoBtn, "IconBolt", Loc.T("dash_btn_auto"), 13.5, 7);
        AppIcons.SetButtonContent(DashStyleBtn, "IconPalette", Loc.T("dash_btn_style"), 13.5, 7);

        RamCardTitleText.Text = Loc.T("dash_ram_title");
        RamTrimBtn.Content = Loc.T("dash_trim_ram");
        CatCardTitleText.Text = Loc.T("dash_cat_title");
        CatAvailLabel.Text = Loc.T("dash_avail_tweaks");
        MemCardTitleText.Text = Loc.T("dash_mem_title");
        MemSnapsLabel.Text = Loc.T("dash_orig_snaps");
        AppIcons.SetButtonContent(MemCardBtn, "IconArrowRight", Loc.T("dash_mem_btn"), 11.5, 6, iconAfter: true);

        QuickCatsHeader.Text = Loc.T("dash_cats_hdr");

        UpdateRamOnly(new RamSnapshot
        {
            TotalRamMb = sys.TotalRamMb,
            AvailableRamMb = sys.AvailableRamMb,
            MemoryLoadPercent = sys.MemoryLoadPercent
        });

        var (hudTitle, hudBadge) = ThemeManager.ActiveHudOverrides;
        HeroBadgeText.Text = string.IsNullOrWhiteSpace(hudBadge)
            ? "MYTWEAKERSTUDIO 1.4.0  ·  C# + RUST"
            : hudBadge;
        HeroAccentRun.Text = string.IsNullOrWhiteSpace(hudTitle)
            ? Loc.T("dash_title_2")
            : hudTitle;

        int compatTotal = _state.Payload.Tweaks.Count(t => t.Compatible) + _state.Payload.CustomTweaks.Count;
        HeroSubtitle.Text = Loc.IsEnglish
            ? $"Detected {sys.OsDisplay}. {compatTotal} compatible tweaks, Workshop mods, and memory.mts rollback ready."
            : $"Обнаружена {sys.OsDisplay}. Доступно {compatTotal} твиков, локальная мастерская модов и защита memory.mts.";

        if (!_tilesBuilt)
        {
            BuildCategoryTilesOnce();
            _tilesBuilt = true;
        }
        else
        {
            UpdateCategoryTileCounts();
        }
        RefreshGuardAndLatencyUi();
    }

    private void RefreshCountersOnly()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(RefreshCountersOnly); return; }
        var tweaks = _state.Payload.Tweaks;
        var custom = _state.Payload.CustomTweaks;
        var mem = _state.Payload.Memory;

        int compat = tweaks.Count(t => t.Compatible) + custom.Count;
        int active = tweaks.Count(t => t.Compatible && t.State == 1) + custom.Count(c => c.State == 1);

        CompatCountText.Text = compat.ToString();
        ActiveTweaksText.Text = Loc.IsEnglish
            ? $"Active now: {active} · Tracked baselines: {mem.Baselines.Count}"
            : $"Активно сейчас: {active} · Изменено в памяти: {mem.Baselines.Count}";
        BaselineCountText.Text = mem.Baselines.Count.ToString();
        MemorySizeText.Text = Loc.IsEnglish
            ? $"{Math.Max(1, _state.Payload.MemoryFileBytes / 1024.0):F1} KB · History: {mem.History.Count}"
            : $"{Math.Max(1, _state.Payload.MemoryFileBytes / 1024.0):F1} КБ · История: {mem.History.Count}";
    }

    private void UpdateRamOnly(RamSnapshot ram)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(() => UpdateRamOnly(ram)); return; }
        RamPctText.Text = $"{ram.MemoryLoadPercent}%";
        Anim.AnimateProgress(RamBar, ram.MemoryLoadPercent, 300);
        RamDetailText.Text = Loc.IsEnglish
            ? $"Free {ram.AvailableRamMb / 1024.0:F1} of {ram.TotalRamMb / 1024.0:F1} GB"
            : $"Свободно {ram.AvailableRamMb / 1024.0:F1} из {ram.TotalRamMb / 1024.0:F1} ГБ";
    }

    private void BuildCategoryTilesOnce()
    {
        QuickCategoriesPanel.Children.Clear();
        _catCountLabels.Clear();
        (string Key, string DescEn, string DescRu)[] cats =
        [
            ("Appearance", "Dark theme, DWM, animations", "Тёмная тема, DWM, анимации"),
            ("Taskbar", "Widgets, search, tray, Copilot", "Виджеты, поиск, трей, Copilot"),
            ("Explorer", "Classic menu, file extensions", "Классическое меню, расширения"),
            ("Performance", "HAGS, Game Mode, responsiveness", "HAGS, Game Mode, отклик"),
            ("Memory", "RAM cache, hibernation, NTFS", "RAM-кэш, гибернация, NTFS"),
            ("Privacy", "Telemetry, Recall, suggestions", "Телеметрия, Recall, советы"),
            ("Network", "QoS, P2P, IPv4, BSOD behavior", "QoS, P2P, IPv4, BSOD"),
            ("Services", "Windows services, tasks, DISM", "Службы Windows, задачи, DISM"),
            ("Custom", "Tweaks from local Workshop", "Твики из локальной мастерской")
        ];

        foreach (var (key, descEn, descRu) in cats)
        {
            string localTitle = key == "Custom" ? Loc.T("cat_custom") : Loc.CategoryLabel(key);
            string desc = Loc.IsEnglish ? descEn : descRu;

            var card = new Button
            {
                Margin = new Thickness(0, 0, 12, 12),
                Padding = new Thickness(15, 13, 15, 13),
                Cursor = Cursors.Hand,
                FocusVisualStyle = null,
                BorderThickness = new Thickness(1),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch,
                Template = BuildCategoryTileTemplate()
            };
            card.SetResourceReference(BackgroundProperty, "CardBrush");
            card.SetResourceReference(BorderBrushProperty, "GlassBorderBrush");
            card.SetResourceReference(ForegroundProperty, "TextBrush");
            AutomationProperties.SetName(card, $"{localTitle}: {desc}");

            var sp = new StackPanel();
            var top = new DockPanel();
            var iconBox = new Border
            {
                Width = 32,
                Height = 32,
                CornerRadius = new CornerRadius(8),
                Margin = new Thickness(0, 0, 10, 0)
            };
            iconBox.SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush");
            iconBox.Child = AppIcons.Create(AppIcons.IconKeyForCategory(key), 15, "AccentBrush", 1.7);

            var countLbl = new TextBlock
            {
                Text = Loc.IsEnglish ? "0 tweaks" : "0 твиков",
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            countLbl.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
            DockPanel.SetDock(countLbl, Dock.Right);
            _catCountLabels[key] = countLbl;

            top.Children.Add(countLbl);
            top.Children.Add(iconBox);

            var titleTb = new TextBlock { Text = localTitle, FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 2) };
            var descTb = new TextBlock { Text = desc, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
            descTb.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");

            sp.Children.Add(top);
            sp.Children.Add(titleTb);
            sp.Children.Add(descTb);
            card.Content = sp;

            card.Click += (_, _) => _state.Navigate("tweaks", key);
            Anim.AttachHoverLift(card);
            QuickCategoriesPanel.Children.Add(card);
        }
        UpdateCategoryTileCounts();
    }

    private static ControlTemplate BuildCategoryTileTemplate()
    {
        var template = new ControlTemplate(typeof(Button));
        var bd = new FrameworkElementFactory(typeof(Border), "bd");
        bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(BorderBrushProperty));
        bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(BorderThicknessProperty));
        bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(PaddingProperty));
        bd.SetResourceReference(Border.CornerRadiusProperty, "GlobalCornerRadius");

        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
        cp.SetValue(VerticalAlignmentProperty, VerticalAlignment.Stretch);
        bd.AppendChild(cp);
        template.VisualTree = bd;

        var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("CardHoverBrush"), "bd"));
        hover.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("AccentBorderBrush"), "bd"));
        template.Triggers.Add(hover);

        var focus = new Trigger { Property = IsKeyboardFocusedProperty, Value = true };
        focus.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("AccentBrush"), "bd"));
        template.Triggers.Add(focus);

        return template;
    }

    private void UpdateCategoryTileCounts()
    {
        foreach (var kv in _catCountLabels)
        {
            int count = kv.Key == "Custom"
                ? _state.Payload.CustomTweaks.Count
                : _state.Payload.Tweaks.Count(t => t.Compatible && t.Category == kv.Key);
            kv.Value.Text = Loc.IsEnglish ? $"{count} tweaks" : $"{count} твиков";
        }
    }

    private void OnGoTweaks(object sender, RoutedEventArgs e) => _state.Navigate("tweaks");
    private void OnGoWorkshop(object sender, RoutedEventArgs e) => _state.Navigate("workshop");
    private void OnGoAutomation(object sender, RoutedEventArgs e) => _state.Navigate("automation");
    private void OnGoCustom(object sender, RoutedEventArgs e) => _state.Navigate("custom");
    private void OnGoMemory(object sender, RoutedEventArgs e) => _state.Navigate("memory");

    private bool _syncingGuard;
    private LatencySnapshot? _lastAfterBench;

    private void RefreshGuardAndLatencyUi()
    {
        if (DashGuardCheck == null) return;
        _syncingGuard = true;
        try
        {
            var mem = _state.Payload.Memory;
            DashGuardCheck.IsChecked = mem.AutoReapplyEnabled;
            GuardHeaderText.Text = Loc.T("Preset Guard (Tweaks Stay Applied)", "Защита пресета (Твики не слетают)");
            DashGuardCheckText.Text = Loc.T("Auto-restore reverted tweaks after Windows Update / reboot", "Автоматически возвращать сброшенные Windows твики при старте и в фоне");
            GuardStatusText.Text = mem.AutoReapplyEnabled
                ? Loc.T($"Active protection: {mem.ActiveGuardTweaks.Count} tweaks guarded.", $"Защита активна: под наблюдением {mem.ActiveGuardTweaks.Count} твиков.")
                : Loc.T($"Guarded list: {mem.ActiveGuardTweaks.Count} tweaks (enable checkbox above for auto-restore).", $"В списке: {mem.ActiveGuardTweaks.Count} твиков (включите флажок выше для авто-восстановления).");

            BenchHeaderText.Text = Loc.T("dash_bench_hdr");
            AppIcons.SetButtonContent(BenchBeforeBtn, "IconGauge", Loc.T("dash_bench_before"), 12.5, 6);
            AppIcons.SetButtonContent(BenchAfterBtn, "IconBolt", Loc.T("dash_bench_after"), 12.5, 6);
            AppIcons.SetButtonContent(GuardCheckNowBtn, "IconRefresh", Loc.T("dash_guard_check_now"), 12.5, 6);

            var before = mem.LatencyBefore;
            var after = _lastAfterBench ?? before;
            if (after != null && after.Ok)
            {
                BenchScoreText.Text = $"{after.Score} / 100";
                BenchMetricsText.Text = $"Timer {after.TimerResolutionMs:F2}ms · Sleep {after.SleepAvgMs:F2}ms · Jitter {after.JitterUs:F0}µs · Dispatch {after.DispatchNs:F0}ns · Reg {after.RegReadUs:F1}µs";
                if (before != null && _lastAfterBench != null)
                {
                    int deltaScore = (int)_lastAfterBench.Score - (int)before.Score;
                    double jitterPct = before.JitterUs > 1 ? ((before.JitterUs - _lastAfterBench.JitterUs) / before.JitterUs) * 100.0 : 0;
                    BenchDeltaText.Text = Loc.T(
                        $"Before: {before.Score} -> After: {_lastAfterBench.Score} ({(deltaScore >= 0 ? "+" : "")}{deltaScore} pts, jitter {(jitterPct >= 0 ? "-" : "+")}{Math.Abs(jitterPct):F0}%)",
                        $"До: {before.Score} → После: {_lastAfterBench.Score} ({(deltaScore >= 0 ? "+" : "")}{deltaScore} балл., jitter {(jitterPct >= 0 ? "-" : "+")}{Math.Abs(jitterPct):F0}%)");
                    BenchDeltaText.SetResourceReference(TextBlock.ForegroundProperty, deltaScore >= 0 ? "SuccessBrush" : "WarningBrush");
                }
                else
                {
                    BenchDeltaText.Text = Loc.T("Baseline «Before» saved. Apply tweaks and run «Test After»!", "Базовый замер «До» сохранён. Примените твики и запустите «Тест После»!");
                    BenchDeltaText.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
                }
            }
            else
            {
                BenchDeltaText.Text = Loc.T("Run «Measure Before», apply tweaks, then run «Test After».", "Нажмите «Замер До», примените твики и запустите «Тест После».");
                BenchDeltaText.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
                BenchMetricsText.Text = Loc.T("Timer · Sleep Jitter · CPU Dispatch · Registry", "Таймер · Sleep Jitter · Диспетчер CPU · Реестр");
            }
        }
        finally
        {
            _syncingGuard = false;
        }
    }

    private async void OnMeasureBefore(object sender, RoutedEventArgs e)
    {
        BenchBeforeBtn.IsEnabled = false;
        try
        {
            var snap = await Task.Run(CoreBridge.MeasureLatency);
            _lastAfterBench = null;
            if (snap.Ok)
            {
                await Task.Run(() => CoreBridge.SaveLatencyBefore(_state.MemoryPath, snap));
                await _state.ReloadAsync();
                _state.Notify(Loc.T($"Baseline saved: {snap.Message}", $"Замер «До» сохранён: {snap.Score}/100 (Jitter {snap.JitterUs:F0} µs)"));
            }
        }
        finally
        {
            BenchBeforeBtn.IsEnabled = true;
        }
    }

    private async void OnMeasureAfter(object sender, RoutedEventArgs e)
    {
        BenchAfterBtn.IsEnabled = false;
        try
        {
            var snap = await Task.Run(CoreBridge.MeasureLatency);
            _lastAfterBench = snap;
            RefreshGuardAndLatencyUi();
            _state.Notify(Loc.T($"Benchmark complete: {snap.Score}/100", $"Замер «После»: {snap.Score}/100 ({snap.Grade})"));
        }
        finally
        {
            BenchAfterBtn.IsEnabled = true;
        }
    }

    private async void OnDashGuardToggled(object sender, RoutedEventArgs e)
    {
        if (_syncingGuard) return;
        bool enable = DashGuardCheck.IsChecked == true;
        var res = await Task.Run(() => CoreBridge.SetAutoReapply(_state.MemoryPath, enable));
        if (enable) _ = StartupService.SetWindowsAutostart(true);
        await _state.ReloadAsync();
        _state.Notify(res.Message, !res.Ok);
    }

    private async void OnCheckGuardNow(object sender, RoutedEventArgs e)
    {
        GuardCheckNowBtn.IsEnabled = false;
        try
        {
            var res = await Task.Run(() => CoreBridge.CheckAndReapplyGuard(_state.MemoryPath));
            await _state.ReloadAsync();
            _state.Notify(res.Message, !res.Ok);
        }
        finally
        {
            GuardCheckNowBtn.IsEnabled = true;
        }
    }

    private async void OnQuickRamTrim(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn) btn.IsEnabled = false;
        try { await _state.OptimizeRamAsync(); }
        finally { if (sender is Button b) b.IsEnabled = true; }
    }
}
