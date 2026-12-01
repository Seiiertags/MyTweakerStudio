using System.Windows;
using System.Windows.Controls;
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
        _state.SingleTweakUpdated += (_, _) => RefreshCountersOnly();
        _state.RamUpdated += UpdateRamOnly;
        Loc.LanguageChanged += () => { _tilesBuilt = false; Refresh(); };
        Loaded += (_, _) =>
        {
            Refresh();
            Anim.StartPulse(HeroAuraRing, 0.45, 0.95, 2200);
        };
        Unloaded += (_, _) => Anim.StopPulse(HeroAuraRing);
    }

    private void Refresh()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(Refresh); return; }
        var sys = _state.Payload.System;
        RefreshCountersOnly();

        HeroTitle1Run.Text = Loc.T("dash_title_1");
        DashTweaksBtn.Content = Loc.T("dash_btn_tweaks");
        DashWorkshopBtn.Content = Loc.T("dash_btn_workshop");
        DashAutoBtn.Content = Loc.T("dash_btn_auto");
        DashStyleBtn.Content = Loc.T("dash_btn_style");
        QuickCatsHeader.Text = Loc.T("dash_cats_hdr");

        UpdateRamOnly(new RamSnapshot
        {
            TotalRamMb = sys.TotalRamMb,
            AvailableRamMb = sys.AvailableRamMb,
            MemoryLoadPercent = sys.MemoryLoadPercent
        });

        var (hudTitle, hudBadge) = ThemeManager.ActiveHudOverrides;
        HeroBadgeText.Text = string.IsNullOrWhiteSpace(hudBadge)
            ? "✦  MYTWEAKERSTUDIO 1.3.0  ·  C# + RUST"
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
        ActiveTweaksText.Text = $"Активно сейчас: {active} · Изменено в памяти: {mem.Baselines.Count}";
        BaselineCountText.Text = mem.Baselines.Count.ToString();
        MemorySizeText.Text = $"{Math.Max(1, _state.Payload.MemoryFileBytes / 1024.0):F1} КБ · История: {mem.History.Count}";
    }

    private void UpdateRamOnly(RamSnapshot ram)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(() => UpdateRamOnly(ram)); return; }
        RamPctText.Text = $"{ram.MemoryLoadPercent}%";
        Anim.AnimateProgress(RamBar, ram.MemoryLoadPercent, 300);
        RamDetailText.Text = $"Свободно {ram.AvailableRamMb / 1024.0:F1} из {ram.TotalRamMb / 1024.0:F1} ГБ";
    }

    private void BuildCategoryTilesOnce()
    {
        QuickCategoriesPanel.Children.Clear();
        _catCountLabels.Clear();
        (string Key, string Icon, string Title, string Desc)[] cats =
        [
            ("Appearance", "◈", "Облик и интерфейс", "Тёмная тема, DWM, анимации"),
            ("Taskbar", "▰", "Панель задач и Пуск", "Виджеты, поиск, трей, Copilot"),
            ("Explorer", "⌕", "Проводник", "Классическое меню, расширения"),
            ("Performance", "⚡", "Производительность", "HAGS, Game Mode, отклик"),
            ("Memory", "🧠", "Память и SSD", "RAM-кэш, гибернация, NTFS"),
            ("Privacy", "🛡", "Приватность", "Телеметрия, Recall, советы"),
            ("Network", "🌐", "Сеть и Система", "QoS, P2P, IPv4, BSOD"),
            ("Services", "⚙", "Службы и Задачи", "Службы Windows, задачи, DISM"),
            ("Custom", "★", "Пользовательские", "Твики из локальной мастерской")
        ];

        int delay = 0;
        foreach (var (key, icon, title, desc) in cats)
        {
            string localTitle = key == "Custom" ? Loc.T("cat_custom") : Loc.CategoryLabel(key);
            var card = new Border
            {
                Margin = new Thickness(0, 0, 12, 12),
                Padding = new Thickness(15, 13, 15, 13),
                Cursor = System.Windows.Input.Cursors.Hand,
                BorderThickness = new Thickness(1)
            };
            card.SetResourceReference(Border.BackgroundProperty, "CardBrush");
            card.SetResourceReference(Border.BorderBrushProperty, "GlassBorderBrush");
            card.SetResourceReference(Border.CornerRadiusProperty, "GlobalCornerRadius");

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
            var iconLbl = new TextBlock
            {
                Text = icon,
                FontSize = 15,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            iconLbl.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
            iconBox.Child = iconLbl;

            var countLbl = new TextBlock
            {
                Text = "0 твиков",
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
            card.Child = sp;

            card.MouseLeftButtonUp += (_, _) => _state.Navigate("tweaks", key);
            Anim.AttachHoverLift(card);
            Anim.FadeSlideIn(card, 8, delay);
            delay += 18;

            QuickCategoriesPanel.Children.Add(card);
        }
        UpdateCategoryTileCounts();
    }

    private void UpdateCategoryTileCounts()
    {
        foreach (var kv in _catCountLabels)
        {
            int count = kv.Key == "Custom"
                ? _state.Payload.CustomTweaks.Count
                : _state.Payload.Tweaks.Count(t => t.Compatible && t.Category == kv.Key);
            kv.Value.Text = $"{count} твиков";
        }
    }

    private void OnGoTweaks(object sender, RoutedEventArgs e) => _state.Navigate("tweaks");
    private void OnGoWorkshop(object sender, RoutedEventArgs e) => _state.Navigate("workshop");
    private void OnGoAutomation(object sender, RoutedEventArgs e) => _state.Navigate("automation");
    private void OnGoCustom(object sender, RoutedEventArgs e) => _state.Navigate("custom");
    private void OnGoMemory(object sender, RoutedEventArgs e) => _state.Navigate("memory");

    private async void OnQuickRamTrim(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn) btn.IsEnabled = false;
        try { await _state.OptimizeRamAsync(); }
        finally { if (sender is Button b) b.IsEnabled = true; }
    }
}
