using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using WinTweakStudio.Controls;
using WinTweakStudio.Models;
using WinTweakStudio.Services;

namespace WinTweakStudio.Views;

public partial class WorkshopView : UserControl
{
    private readonly AppState _state;
    private readonly Window _hostWindow;
    private string _activeTab = "catalog";
    private string _modFilter = "all";
    private string _activeDetailSubTab = "details";
    private string? _selectedModId;
    private string? _selectedMiniAppConsoleId;
    private bool _safeMode;
    private double _availWidth = 960;
    private FileSecurityReport? _pendingSecurityReport;
    private readonly Dictionary<string, FrameworkElement> _yamlInputs = new();

    private const string DefaultCppModTemplate =
@"// ==WindhawkMod==
// @id              custom-safe-hook
// @name            My Custom Safe Mod
// @description     Нативный C++ мод для MyTweakerStudio
// @version         1.0.0
// @author          LocalAuthor
// @include         notepad.exe
// ==/WindhawkMod==

// ==WindhawkModReadme==
// Демонстрационный нативный C++ мод с безопасным перехватом WinAPI через wts_mod_sdk.h.
// ==/WindhawkModReadme==

// ==WindhawkModSettings==
// - enabledLog: true
//   $name: Логировать инициализацию
//   $description: Записывать события запуска в Wh_Log
// ==/WindhawkModSettings==

#define WTS_MOD_DEFINE_ENGINE_EXPORTS
#include ""wts_mod_sdk.h""

BOOL Wh_ModInit(void) {
    if (Wh_GetIntSetting(L""enabledLog"") != 0) {
        Wh_Log(L""Custom Safe Mod: Wh_ModInit OK"");
    }
    return TRUE;
}

void Wh_ModUninit(void) {
    Wh_Log(L""Custom Safe Mod: Wh_ModUninit OK"");
}
";

    public WorkshopView(AppState state, Window hostWindow)
    {
        InitializeComponent();
        UploadTab.Host = this;
        CatalogTab.Host = this;
        MiniAppsTab.Host = this;
        CreateTweakTab.Host = this;
        CreateModTab.Host = this;
        AccountTab.Host = this;
        PluginsTab.Host = this;
        _state = state;
        _hostWindow = hostWindow;
        _state.StateUpdated += () => Render(animate: false);
        Loc.LanguageChanged += () => Render(animate: false);
        _state.MiniApps.StateChanged += _ => Dispatcher.BeginInvoke(RefreshMiniAppsAndConsole);
        Loaded += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(CreateModTab.NativeSourceBox.Text))
                CreateModTab.NativeSourceBox.Text = DefaultCppModTemplate;
            Render(animate: true);
        };
    }

    private void OnWorkshopSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (Math.Abs(e.NewSize.Width - _availWidth) > 24)
        {
            _availWidth = e.NewSize.Width;
            double cw = GetCardWidth();
            foreach (FrameworkElement child in CatalogTab.ModsPanel.Children)
                if (child is Border b && b.Width > 0) b.Width = cw;
            foreach (FrameworkElement child in CatalogTab.CustomTweaksPanel.Children)
                if (child is Border b && b.Width > 0) b.Width = cw;
            foreach (FrameworkElement child in MiniAppsTab.MiniAppsListPanel.Children)
                if (child is Border b && b.Width > 0) b.Width = cw;
        }
    }

    private double GetCardWidth()
    {
        double avail = Math.Max(420, _availWidth - 28);
        return avail > 860 ? Math.Floor((avail - 28) / 2.0) : avail - 8;
    }

    private WorkshopMod? SelectedMod =>
        _selectedModId == null ? null : _state.Payload.Memory.Mods.FirstOrDefault(m => m.Id == _selectedModId);

    private void Render(bool animate = true)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(() => Render(animate)); return; }
        if (!IsLoaded) return;
        WsTitleText.Text = Loc.T("ws_title");
        WsSubText.Text = Loc.T("ws_sub");
        AppIcons.SetButtonContent(WsUploadTopBtn, "IconUpload", Loc.T("ws_upload_btn"), 13.5);
        AppIcons.SetButtonContent(WsCreateTopBtn, "IconPlus", Loc.T("ws_create_btn"), 13.5);
        AppIcons.SetButtonContent(TabCatalogBtn, "IconWorkshop", Loc.T("ws_tab_catalog"), 13.5);
        AppIcons.SetButtonContent(TabPluginsBtn, "IconKey", Loc.T("ws_tab_plugins"), 13.5);
        AppIcons.SetButtonContent(TabUploadBtn, "IconUpload", Loc.T("ws_tab_upload"), 13.5);
        AppIcons.SetButtonContent(TabMiniAppsBtn, "IconRocket", Loc.T("ws_tab_miniapps"), 13.5);
        AppIcons.SetButtonContent(TabCreateTweakBtn, "IconSliders", Loc.T("ws_tab_tweak"), 13.5);
        AppIcons.SetButtonContent(TabCreateModBtn, "IconGear", Loc.T("ws_tab_mod"), 13.5);
        AppIcons.SetButtonContent(TabAccountBtn, "IconUser", Loc.T("ws_tab_account"), 13.5);

        UpdateTabButtons();
        UpdateSafeModeVisuals();
        BuildFilterChips();
        BuildModsList(animate);
        BuildCustomTweaksList(animate);
        BuildAccountsList();
        BuildMiniAppsList();
        RefreshPluginsTab();
        PopulateWorkshopTemplates();
        BuildBuiltinPluginCards(animate);

        if (_selectedModId != null)
        {
            if (SelectedMod == null) CloseModDetail();
            else PopulateModDetail(SelectedMod);
        }
    }

    private void UpdateSafeModeVisuals()
    {
        AppIcons.SetButtonContent(SafeModeBtn, "IconShield", _safeMode ? Loc.T("ws_safe_on") : Loc.T("ws_safe_off"), 13.5);
        SafeModeBtn.SetResourceReference(BorderBrushProperty, _safeMode ? "DangerBrush" : "GlassBorderBrush");
        SafeModeBtn.SetResourceReference(ForegroundProperty, _safeMode ? "DangerBrush" : "TextBrush");
        SafeModeBanner.Visibility = _safeMode ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void OnToggleSafeMode(object sender, RoutedEventArgs e)
    {
        _safeMode = !_safeMode;
        var res = await Task.Run(() => WorkshopBridge.SetSafeMode(_safeMode));
        if (_safeMode)
        {
            await Task.Run(NotificationStylerService.Detach);
            foreach (var mod in _state.Payload.Memory.Mods.Where(m => m.Enabled && !string.IsNullOrWhiteSpace(m.DllPath)))
            {
                await Task.Run(() => WorkshopBridge.DetachNativeMod(mod.DllPath));
            }
        }
        UpdateSafeModeVisuals();
        _state.Notify(res.Message, !res.Ok);
    }

    private void SwitchTab(string tab)
    {
        _activeTab = tab;
        CatalogTab.Visibility = tab == "catalog" ? Visibility.Visible : Visibility.Collapsed;
        PluginsTab.Visibility = tab == "plugins" ? Visibility.Visible : Visibility.Collapsed;
        UploadTab.Visibility = tab == "upload" ? Visibility.Visible : Visibility.Collapsed;
        MiniAppsTab.Visibility = tab == "miniapps" ? Visibility.Visible : Visibility.Collapsed;
        CreateTweakTab.Visibility = tab == "tweak" ? Visibility.Visible : Visibility.Collapsed;
        CreateModTab.Visibility = tab == "mod" ? Visibility.Visible : Visibility.Collapsed;
        AccountTab.Visibility = tab == "account" ? Visibility.Visible : Visibility.Collapsed;
        if (tab == "plugins") RefreshPluginsTab();
        UpdateTabButtons();

        FrameworkElement activePanel = tab switch
        {
            "plugins" => PluginsTab,
            "upload" => UploadTab,
            "miniapps" => MiniAppsTab,
            "tweak" => CreateTweakTab,
            "mod" => CreateModTab,
            "account" => AccountTab,
            _ => CatalogTab
        };
        Anim.FadeSlideIn(activePanel, 10, 0, 0.992);
    }

    private void UpdateTabButtons()
    {
        (Button Btn, string Key)[] tabs =
        [
            (TabCatalogBtn, "catalog"),
            (TabPluginsBtn, "plugins"),
            (TabUploadBtn, "upload"),
            (TabMiniAppsBtn, "miniapps"),
            (TabCreateTweakBtn, "tweak"),
            (TabCreateModBtn, "mod"),
            (TabAccountBtn, "account")
        ];
        foreach (var (btn, key) in tabs)
        {
            bool act = _activeTab == key;
            btn.SetResourceReference(BackgroundProperty, act ? "AccentSoftBrush" : "BtnBgBrush");
            btn.SetResourceReference(ForegroundProperty, act ? "AccentBrush" : "TextBrush");
            btn.SetResourceReference(BorderBrushProperty, act ? "AccentBorderBrush" : "BtnBorderBrush");
        }
    }

    private void OnTabCatalog(object sender, RoutedEventArgs e) => SwitchTab("catalog");
    private void OnTabPlugins(object sender, RoutedEventArgs e) => SwitchTab("plugins");
    private void OnTabUpload(object sender, RoutedEventArgs e) => SwitchTab("upload");
    private void OnTabMiniApps(object sender, RoutedEventArgs e) => SwitchTab("miniapps");
    private void OnTabCreateTweak(object sender, RoutedEventArgs e) => SwitchTab("tweak");
    private void OnTabCreateMod(object sender, RoutedEventArgs e) => SwitchTab("mod");
    private void OnTabAccount(object sender, RoutedEventArgs e) => SwitchTab("account");
    private void OnOpenCreateTab(object sender, RoutedEventArgs e) => SwitchTab("mod");

    internal void OnModKindChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || CreateModTab.WinModFields == null || CreateModTab.NativeModFields == null || CreateModTab.AppModFields == null) return;
        CreateModTab.WinModFields.Visibility = CreateModTab.ModTypeWin.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        CreateModTab.NativeModFields.Visibility = CreateModTab.ModTypeNative.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        CreateModTab.AppModFields.Visibility = CreateModTab.ModTypeApp.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void OnInsertCppTemplate(object sender, RoutedEventArgs e) =>
        CreateModTab.NativeSourceBox.Text = DefaultCppModTemplate;

    internal void OnModSearchChanged(object sender, TextChangedEventArgs e) => BuildModsList();

    private void BuildFilterChips()
    {
        CatalogTab.ModFilterChips.Children.Clear();
        (string Key, string Label)[] chips =
        [
            ("all", "Все моды"),
            ("native_mod", "Native C++/DLL"),
            ("windows_mod", "Windows Registry"),
            ("app_mod", "UI App Mods")
        ];
        foreach (var (key, label) in chips)
        {
            bool act = _modFilter == key;
            var btn = new Button
            {
                Content = label,
                Style = (Style)FindResource("GhostBtn"),
                Padding = new Thickness(11, 5, 11, 5),
                FontSize = 11.5,
                Margin = new Thickness(0, 0, 7, 0)
            };
            if (act)
            {
                btn.SetResourceReference(BackgroundProperty, "AccentSoftBrush");
                btn.SetResourceReference(ForegroundProperty, "AccentBrush");
                btn.SetResourceReference(BorderBrushProperty, "AccentBorderBrush");
            }
            else
            {
                btn.SetResourceReference(BackgroundProperty, "BtnBgBrush");
                btn.SetResourceReference(ForegroundProperty, "TextBrush");
                btn.SetResourceReference(BorderBrushProperty, "BtnBorderBrush");
            }
            btn.Click += (_, _) =>
            {
                _modFilter = key;
                BuildFilterChips();
                BuildModsList();
            };
            CatalogTab.ModFilterChips.Children.Add(btn);
        }
    }

    private static bool IsNativeMod(WorkshopMod mod) =>
        mod.Kind == "native_mod" || !string.IsNullOrWhiteSpace(mod.DllPath) || !string.IsNullOrWhiteSpace(mod.SourceCode);

    private void BuildModsList(bool animate = false)
    {
        CatalogTab.ModsPanel.Children.Clear();
        var q = CatalogTab.ModSearchBox?.Text.Trim() ?? "";
        var mods = _state.Payload.Memory.Mods
            .Where(m => _modFilter switch
            {
                "native_mod" => IsNativeMod(m),
                "windows_mod" => m.Kind == "windows_mod" && !IsNativeMod(m),
                "app_mod" => m.Kind == "app_mod",
                _ => true
            })
            .Where(m => string.IsNullOrEmpty(q) ||
                        m.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                        m.Description.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                        m.AuthorName.Contains(q, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (mods.Count == 0)
        {
            var empty = new Border { Width = 468, Padding = new Thickness(18), BorderThickness = new Thickness(1) };
            empty.SetResourceReference(Border.BackgroundProperty, "PanelBrush");
            empty.SetResourceReference(Border.BorderBrushProperty, "GlassBorderBrush");
            empty.SetResourceReference(Border.CornerRadiusProperty, "SmallCornerRadius");
            var tb = new TextBlock { Text = "По выбранному фильтру модов пока нет." };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            empty.Child = tb;
            CatalogTab.ModsPanel.Children.Add(empty);
            return;
        }

        int i = 0;
        double cw = GetCardWidth();
        foreach (var mod in mods)
        {
            bool isNative = IsNativeMod(mod);
            bool isWin = mod.Kind == "windows_mod";
            var card = new Border
            {
                Width = cw,
                Margin = new Thickness(0, 0, 12, 12),
                Padding = new Thickness(16, 14, 16, 14),
                BorderThickness = new Thickness(1)
            };
            card.SetResourceReference(Border.BackgroundProperty, "CardBrush");
            card.SetResourceReference(Border.BorderBrushProperty, mod.Enabled ? "AccentBorderBrush" : "GlassBorderBrush");
            card.SetResourceReference(Border.CornerRadiusProperty, "GlobalCornerRadius");

            var sp = new StackPanel();
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };

            var badges = new StackPanel { Orientation = Orientation.Horizontal };
            if (isNative)
                badges.Children.Add(Badge("NATIVE C++/DLL", "AccentSoftBrush", "AccentBrush"));
            else
                badges.Children.Add(Badge(isWin ? "WINDOWS MOD" : "APP MOD", isWin ? "AccentSoftBrush" : "SuccessSoftBrush", isWin ? "AccentBrush" : "SuccessBrush"));
            badges.Children.Add(Badge($"v{mod.Version}", "PanelBrush", "MutedBrush"));
            badges.Children.Add(Badge(string.IsNullOrWhiteSpace(mod.AuthorName) ? (string.IsNullOrWhiteSpace(mod.Author) ? "Local" : mod.Author) : mod.AuthorName, "PanelBrush", "MutedBrush"));

            var toggle = new AnimatedToggleSwitch { IsChecked = mod.Enabled };
            System.Windows.Automation.AutomationProperties.SetName(toggle, mod.Name);
            DockPanel.SetDock(toggle, Dock.Right);
            toggle.Click += async (_, _) =>
            {
                toggle.IsEnabled = false;
                await ToggleModSmartAsync(mod, toggle.IsChecked == true);
            };

            top.Children.Add(toggle);
            top.Children.Add(badges);

            var title = new TextBlock { Text = mod.Name, FontSize = 14, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 4), TextWrapping = TextWrapping.Wrap };
            var desc = new TextBlock { Text = mod.Description, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, MinHeight = 32, Margin = new Thickness(0, 0, 0, 10) };
            desc.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");

            var bottom = new DockPanel();
            var infoTxt = isNative
                ? $"Цели: {(mod.IncludePatterns.Count > 0 ? string.Join(", ", mod.IncludePatterns) : "DLL не настроена")}"
                : isWin
                    ? $"Операций реестра: {mod.Ops.Count}" + (string.IsNullOrWhiteSpace(mod.ScriptOn) ? "" : " + PowerShell")
                    : $"Модификация UI: акцент {mod.AccentOverride}";
            var info = new TextBlock { Text = infoTxt, FontSize = 10.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 220 };
            info.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");

            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            DockPanel.SetDock(btns, Dock.Right);

            var detailsBtn = new Button { Content = "Открыть", Style = (Style)FindResource("GhostBtn"), Padding = new Thickness(9, 4, 9, 4), FontSize = 10.5, Margin = new Thickness(0, 0, 6, 0) };
            detailsBtn.Click += (_, _) => OpenModDetail(mod);
            btns.Children.Add(detailsBtn);

            var exportBtn = new Button { Content = ".mtsmod", Style = (Style)FindResource("GhostBtn"), Padding = new Thickness(8, 4, 8, 4), FontSize = 10.5, Margin = new Thickness(0, 0, 6, 0) };
            exportBtn.Click += (_, _) => ExportMod(mod);
            btns.Children.Add(exportBtn);

            if (mod.AuthorId != "mts-team")
            {
                var delBtn = new Button { Content = "Удалить", Style = (Style)FindResource("GhostBtn"), Padding = new Thickness(8, 4, 8, 4), FontSize = 10.5 };
                delBtn.Click += async (_, _) =>
                {
                    if (mod.Id == NotificationStylerService.ModId)
                        await Task.Run(NotificationStylerService.DisableAndPersist);
                    else if (!string.IsNullOrWhiteSpace(mod.DllPath))
                        await Task.Run(() => WorkshopBridge.DetachNativeMod(mod.DllPath));
                    await Task.Run(() => CoreBridge.DeleteMod(_state.MemoryPath, mod.Id));
                    await _state.ReloadAsync(_hostWindow, forceTheme: true);
                };
                btns.Children.Add(delBtn);
            }

            bottom.Children.Add(btns);
            bottom.Children.Add(info);

            sp.Children.Add(top);
            sp.Children.Add(title);
            sp.Children.Add(desc);
            sp.Children.Add(bottom);
            card.Child = sp;

            Anim.AttachHoverLift(card);
            if (animate && i < 18) Anim.FadeSlideIn(card, 8, Math.Min(i * 14, 150));
            i++;
            CatalogTab.ModsPanel.Children.Add(card);
        }
    }

    private async Task ToggleModSmartAsync(WorkshopMod mod, bool enable)
    {
        if (IsNativeMod(mod) && enable)
        {
            if (_safeMode)
            {
                _state.Notify("Safe Mode активен — выключите его перед запуском нативного DLL-мода", true);
                await _state.ReloadAsync(_hostWindow);
                return;
            }
            if (string.IsNullOrWhiteSpace(mod.DllPath) && !string.IsNullOrWhiteSpace(mod.SourceCode))
            {
                var comp = await Task.Run(() => NativeModService.CompileModSource(mod.Id, mod.SourceCode));
                if (!comp.Ok)
                {
                    mod.LastError = comp.Message;
                    await Task.Run(() => CoreBridge.SaveMod(_state.MemoryPath, mod));
                    await _state.ReloadAsync(_hostWindow);
                    _state.Notify($"Ошибка компиляции: {comp.Message}", true);
                    return;
                }
                mod.DllPath = comp.DllPath;
                await Task.Run(() => CoreBridge.SaveMod(_state.MemoryPath, mod));
            }
            if (!string.IsNullOrWhiteSpace(mod.DllPath))
            {
                var attach = await Task.Run(() => WorkshopBridge.AttachNativeMod(
                    mod.Id, mod.DllPath, mod.IncludePatterns, mod.ExcludePatterns, mod.SettingsValues));
                mod.LastError = attach.Ok ? "" : (attach.Errors.FirstOrDefault() ?? attach.Message);
                await Task.Run(() => CoreBridge.SaveMod(_state.MemoryPath, mod));
                var tRes = await Task.Run(() => CoreBridge.ToggleMod(_state.MemoryPath, mod.Id, attach.Ok));
                await _state.ReloadAsync(_hostWindow, forceTheme: true);
                _state.Notify($"{attach.Message}", !attach.Ok || !tRes.Ok);
                return;
            }
        }
        else if (IsNativeMod(mod) && !enable)
        {
            if (mod.Id == NotificationStylerService.ModId)
            {
                await Task.Run(NotificationStylerService.DisableAndPersist);
            }
            else if (!string.IsNullOrWhiteSpace(mod.DllPath))
            {
                await Task.Run(() => WorkshopBridge.DetachNativeMod(mod.DllPath));
            }
        }

        var res = await Task.Run(() => CoreBridge.ToggleMod(_state.MemoryPath, mod.Id, enable));
        if (res.RestartExplorer) _state.ExplorerRestartSuggested = true;
        await _state.ReloadAsync(_hostWindow, forceTheme: true);
        _state.Notify(res.Message, !res.Ok);
    }

    // ---- Windhawk-Style Mod Detail Workspace ----
    private void OpenModDetail(WorkshopMod mod)
    {
        _selectedModId = mod.Id;
        CatalogTab.CatalogListContainer.Visibility = Visibility.Collapsed;
        CatalogTab.ModDetailPanel.Visibility = Visibility.Visible;
        PopulateModDetail(mod);
        SwitchDetailSubTab("details");
        Anim.FadeSlideIn(CatalogTab.ModDetailPanel, 10);
    }

    private void CloseModDetail()
    {
        _selectedModId = null;
        CatalogTab.ModDetailPanel.Visibility = Visibility.Collapsed;
        CatalogTab.CatalogListContainer.Visibility = Visibility.Visible;
    }

    internal void OnCloseModDetail(object sender, RoutedEventArgs e) => CloseModDetail();

    private void SwitchDetailSubTab(string sub)
    {
        _activeDetailSubTab = sub;
        CatalogTab.DetailSubDetails.Visibility = sub == "details" ? Visibility.Visible : Visibility.Collapsed;
        CatalogTab.DetailSubSettings.Visibility = sub == "settings" ? Visibility.Visible : Visibility.Collapsed;
        CatalogTab.DetailSubSource.Visibility = sub == "source" ? Visibility.Visible : Visibility.Collapsed;
        CatalogTab.DetailSubLogs.Visibility = sub == "logs" ? Visibility.Visible : Visibility.Collapsed;
        CatalogTab.DetailSubAdvanced.Visibility = sub == "advanced" ? Visibility.Visible : Visibility.Collapsed;

        (Button Btn, string Key)[] tabs =
        [
            (CatalogTab.SubTabDetailsBtn, "details"),
            (CatalogTab.SubTabSettingsBtn, "settings"),
            (CatalogTab.SubTabSourceBtn, "source"),
            (CatalogTab.SubTabLogsBtn, "logs"),
            (CatalogTab.SubTabAdvancedBtn, "advanced")
        ];
        foreach (var (btn, key) in tabs)
        {
            bool act = _activeDetailSubTab == key;
            btn.SetResourceReference(BackgroundProperty, act ? "AccentSoftBrush" : "BtnBgBrush");
            btn.SetResourceReference(ForegroundProperty, act ? "AccentBrush" : "TextBrush");
            btn.SetResourceReference(BorderBrushProperty, act ? "AccentBorderBrush" : "BtnBorderBrush");
        }
    }

    internal void OnDetailSubTabDetails(object sender, RoutedEventArgs e) => SwitchDetailSubTab("details");
    internal void OnDetailSubTabSettings(object sender, RoutedEventArgs e) => SwitchDetailSubTab("settings");
    internal void OnDetailSubTabSource(object sender, RoutedEventArgs e) => SwitchDetailSubTab("source");
    internal void OnDetailSubTabLogs(object sender, RoutedEventArgs e) { SwitchDetailSubTab("logs"); RefreshDetailLogs(); }
    internal void OnDetailSubTabAdvanced(object sender, RoutedEventArgs e) { SwitchDetailSubTab("advanced"); PopulateProcessesCombo(); }

    private void PopulateModDetail(WorkshopMod mod)
    {
        bool isNative = IsNativeMod(mod);
        CatalogTab.DetailTitleText.Text = mod.Name;
        CatalogTab.DetailBadgeText.Text = isNative ? "NATIVE C++/DLL" : mod.Kind == "windows_mod" ? "WINDOWS MOD" : "APP MOD";
        CatalogTab.DetailMetaText.Text = $"v{mod.Version} · Автор: {(string.IsNullOrWhiteSpace(mod.AuthorName) ? mod.Author : mod.AuthorName)} · ID: {mod.Id}";
        CatalogTab.DetailToggleBtn.Content = mod.Enabled ? "Отключить мод" : "Включить мод";
        CatalogTab.DetailCompileBtn.Visibility = (isNative && !string.IsNullOrWhiteSpace(mod.SourceCode)) ? Visibility.Visible : Visibility.Collapsed;

        CatalogTab.DetailDescText.Text = mod.Description;
        CatalogTab.DetailReadmeText.Text = string.IsNullOrWhiteSpace(mod.Readme) ? "Разработчик не добавил подробный README." : mod.Readme;
        CatalogTab.DetailScopeText.Text = isNative
            ? $"DLL: {(string.IsNullOrWhiteSpace(mod.DllPath) ? "ещё не скомпилирована" : mod.DllPath)}\n@include: {(mod.IncludePatterns.Count == 0 ? "—" : string.Join(", ", mod.IncludePatterns))}\n@exclude: {(mod.ExcludePatterns.Count == 0 ? "—" : string.Join(", ", mod.ExcludePatterns))}"
            : mod.Kind == "windows_mod"
                ? $"Ключей реестра: {mod.Ops.Count} · Explorer restart: {(mod.RestartExplorer ? "Да" : "Нет")}"
                : $"UI Override: Accent={mod.AccentOverride}, Title={mod.HeroTitleOverride}, Radius={mod.CornerRadiusOverride?.ToString() ?? "по умолчанию"}";

        if (!string.IsNullOrWhiteSpace(mod.LastError))
        {
            CatalogTab.DetailErrorText.Visibility = Visibility.Visible;
            CatalogTab.DetailErrorText.Text = $"Последняя ошибка: {mod.LastError}";
        }
        else CatalogTab.DetailErrorText.Visibility = Visibility.Collapsed;

        CatalogTab.DetailSourceBox.Text = mod.SourceCode;
        CatalogTab.DetailIncludeBox.Text = string.Join(Environment.NewLine, mod.IncludePatterns);
        CatalogTab.DetailExcludeBox.Text = string.Join(Environment.NewLine, mod.ExcludePatterns);
        CatalogTab.DetailDllPathBox.Text = mod.DllPath;
        CatalogTab.DetailIgnoreFiltersCheck.IsChecked = mod.IgnoreFilterLists;

        BuildDetailYamlForm(mod);
    }

    private void BuildDetailYamlForm(WorkshopMod mod)
    {
        CatalogTab.DetailSettingsFieldsPanel.Children.Clear();
        _yamlInputs.Clear();
        var fields = NativeModService.ParseYamlSettings(mod.SettingsYaml);
        if (fields.Count == 0)
        {
            var msg = new TextBlock { Text = "Этот мод не объявляет секцию // ==WindhawkModSettings== YAML.", FontSize = 12 };
            msg.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            CatalogTab.DetailSettingsFieldsPanel.Children.Add(msg);
            CatalogTab.DetailSaveSettingsBtn.Visibility = Visibility.Collapsed;
            return;
        }
        CatalogTab.DetailSaveSettingsBtn.Visibility = Visibility.Visible;

        foreach (var f in fields)
        {
            var currentVal = mod.SettingsValues.TryGetValue(f.Key, out var sv) ? sv : f.DefaultValue;
            var row = new Border
            {
                Margin = new Thickness(0, 0, 0, 8),
                Padding = new Thickness(12, 10, 12, 10),
                BorderThickness = new Thickness(1)
            };
            row.SetResourceReference(Border.BackgroundProperty, "PanelBrush");
            row.SetResourceReference(Border.BorderBrushProperty, "GlassBorderBrush");
            row.SetResourceReference(Border.CornerRadiusProperty, "SmallCornerRadius");

            var dp = new DockPanel();
            FrameworkElement ctrl;
            if (f.FieldType == "bool")
            {
                var cb = new CheckBox { IsChecked = currentVal.Equals("true", StringComparison.OrdinalIgnoreCase) || currentVal == "1", VerticalAlignment = VerticalAlignment.Center };
                ctrl = cb;
            }
            else if (f.FieldType == "select" && f.Options.Count > 0)
            {
                var combo = new ComboBox { Width = 210, Height = 30 };
                foreach (var (val, lbl) in f.Options)
                {
                    var item = new ComboBoxItem { Content = lbl, Tag = val };
                    combo.Items.Add(item);
                    if (val == currentVal) combo.SelectedItem = item;
                }
                if (combo.SelectedIndex < 0 && combo.Items.Count > 0) combo.SelectedIndex = 0;
                ctrl = combo;
            }
            else
            {
                var tb = new TextBox
                {
                    Width = 220, Height = 30, Padding = new Thickness(8, 4, 8, 4), Text = currentVal,
                    BorderThickness = new Thickness(1)
                };
                tb.SetResourceReference(BackgroundProperty, "CardBrush");
                tb.SetResourceReference(ForegroundProperty, "TextBrush");
                tb.SetResourceReference(BorderBrushProperty, "GlassBorderBrush");
                ctrl = tb;
            }

            DockPanel.SetDock(ctrl, Dock.Right);
            _yamlInputs[f.Key] = ctrl;
            dp.Children.Add(ctrl);

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            info.Children.Add(new TextBlock { Text = f.DisplayName, FontSize = 12.5, FontWeight = FontWeights.SemiBold });
            if (!string.IsNullOrWhiteSpace(f.Description))
            {
                var d = new TextBlock { Text = f.Description, FontSize = 11, TextWrapping = TextWrapping.Wrap };
                d.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
                info.Children.Add(d);
            }
            dp.Children.Add(info);
            row.Child = dp;
            CatalogTab.DetailSettingsFieldsPanel.Children.Add(row);
        }
    }

    internal async void OnToggleSelectedMod(object sender, RoutedEventArgs e)
    {
        if (SelectedMod is { } mod) await ToggleModSmartAsync(mod, !mod.Enabled);
    }

    internal void OnExportSelectedMod(object sender, RoutedEventArgs e)
    {
        if (SelectedMod is { } mod) ExportMod(mod);
    }

    internal async void OnSaveDetailSettings(object sender, RoutedEventArgs e)
    {
        if (SelectedMod is not { } mod) return;
        foreach (var (key, ctrl) in _yamlInputs)
        {
            mod.SettingsValues[key] = ctrl switch
            {
                CheckBox cb => cb.IsChecked == true ? "1" : "0",
                ComboBox cmb => (cmb.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "",
                TextBox tb => tb.Text,
                _ => ""
            };
        }
        var res = await Task.Run(() => CoreBridge.SaveMod(_state.MemoryPath, mod));
        await _state.ReloadAsync(_hostWindow);
        _state.Notify(res.Ok ? "Настройки мода сохранены в memory.mts" : res.Message, !res.Ok);
    }

    internal async void OnSaveDetailSource(object sender, RoutedEventArgs e)
    {
        if (SelectedMod is not { } mod) return;
        mod.SourceCode = CatalogTab.DetailSourceBox.Text;
        var parsed = NativeModService.ParseWindhawkHeader(mod.SourceCode);
        if (!string.IsNullOrWhiteSpace(parsed.Readme)) mod.Readme = parsed.Readme;
        if (!string.IsNullOrWhiteSpace(parsed.SettingsYaml)) mod.SettingsYaml = parsed.SettingsYaml;
        var res = await Task.Run(() => CoreBridge.SaveMod(_state.MemoryPath, mod));
        await _state.ReloadAsync(_hostWindow);
        _state.Notify(res.Message, !res.Ok);
    }

    internal async void OnCompileSelectedMod(object sender, RoutedEventArgs e)
    {
        if (SelectedMod is not { } mod) return;
        mod.SourceCode = CatalogTab.DetailSourceBox.Text;
        CatalogTab.DetailCompilerLogBox.Text = "Компиляция C++ через MSVC/MinGW...";
        var res = await Task.Run(() => NativeModService.CompileModSource(mod.Id, mod.SourceCode));
        CatalogTab.DetailCompilerLogBox.Text = $"{res.Message}\n{res.CompilerLog}";
        if (res.Ok)
        {
            mod.DllPath = res.DllPath;
            mod.LastError = "";
            var val = await Task.Run(() => WorkshopBridge.ValidateModDll(res.DllPath));
            CatalogTab.DetailCompilerLogBox.Text += $"\nPE-проверка: {val.Message} (Exports: {string.Join(", ", val.Exports)})";
            await Task.Run(() => CoreBridge.SaveMod(_state.MemoryPath, mod));
            await _state.ReloadAsync(_hostWindow);
        }
        _state.Notify(res.Message, !res.Ok);
    }

    internal void OnRefreshDetailLogs(object sender, RoutedEventArgs e) => RefreshDetailLogs();

    private async void RefreshDetailLogs()
    {
        if (SelectedMod is not { } mod) return;
        var res = await Task.Run(() => WorkshopBridge.GetNativeModLogs(mod.Id, mod.DllPath));
        CatalogTab.DetailActivePidsText.Text = res.ActivePids.Count == 0
            ? "Активные PID: нет"
            : $"Активные PID ({res.ActivePids.Count}): {string.Join(", ", res.ActivePids)}";
        CatalogTab.DetailLogsBox.Text = res.Logs.Count == 0
            ? "Записей Wh_Log пока нет."
            : string.Join(Environment.NewLine, res.Logs.Select(l => l.Line));
    }

    internal void OnBrowseDetailDll(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "Native DLL (*.dll)|*.dll" };
        if (dlg.ShowDialog() == true) CatalogTab.DetailDllPathBox.Text = dlg.FileName;
    }

    internal async void OnSaveDetailAdvanced(object sender, RoutedEventArgs e)
    {
        if (SelectedMod is not { } mod) return;
        mod.IncludePatterns = CatalogTab.DetailIncludeBox.Text.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).ToList();
        mod.ExcludePatterns = CatalogTab.DetailExcludeBox.Text.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).ToList();
        mod.DllPath = CatalogTab.DetailDllPathBox.Text.Trim();
        mod.IgnoreFilterLists = CatalogTab.DetailIgnoreFiltersCheck.IsChecked == true;
        if (!string.IsNullOrWhiteSpace(mod.DllPath))
        {
            var val = await Task.Run(() => WorkshopBridge.ValidateModDll(mod.DllPath));
            mod.Architecture = val.Arch;
            if (!val.Ok) _state.Notify(val.Message, true);
        }
        var res = await Task.Run(() => CoreBridge.SaveMod(_state.MemoryPath, mod));
        await _state.ReloadAsync(_hostWindow);
        _state.Notify(res.Message, !res.Ok);
    }

    internal void OnRefreshProcessesCombo(object sender, RoutedEventArgs e) => PopulateProcessesCombo();

    private async void PopulateProcessesCombo()
    {
        var procs = await Task.Run(WorkshopBridge.ListProcesses);
        CatalogTab.DetailProcessCombo.Items.Clear();
        foreach (var p in procs.Where(x => !x.IsProtected).OrderBy(x => x.Name).Take(80))
        {
            CatalogTab.DetailProcessCombo.Items.Add(new ComboBoxItem { Content = $"{p.Name} (PID {p.Pid}, {p.Arch})", Tag = p.Pid });
        }
        if (CatalogTab.DetailProcessCombo.Items.Count > 0) CatalogTab.DetailProcessCombo.SelectedIndex = 0;
    }

    internal async void OnAttachTargetPid(object sender, RoutedEventArgs e)
    {
        if (SelectedMod is not { } mod || string.IsNullOrWhiteSpace(mod.DllPath))
        {
            _state.Notify("Сначала укажите или скомпилируйте DLL мода", true);
            return;
        }
        if ((CatalogTab.DetailProcessCombo.SelectedItem as ComboBoxItem)?.Tag is not uint pid) return;
        var res = await Task.Run(() => WorkshopBridge.AttachNativeMod(mod.Id, mod.DllPath, [], [], mod.SettingsValues, pid));
        _state.Notify(res.Message, !res.Ok);
    }

    internal async void OnDetachTargetPid(object sender, RoutedEventArgs e)
    {
        if (SelectedMod is not { } mod || string.IsNullOrWhiteSpace(mod.DllPath)) return;
        if ((CatalogTab.DetailProcessCombo.SelectedItem as ComboBoxItem)?.Tag is not uint pid) return;
        var res = await Task.Run(() => WorkshopBridge.DetachNativeMod(mod.DllPath, pid));
        _state.Notify(res.Message, !res.Ok);
    }

    // ---- Mini-Apps Tab ----
    private void RefreshMiniAppsAndConsole()
    {
        BuildMiniAppsList();
        if (_selectedMiniAppConsoleId != null)
        {
            var logs = _state.MiniApps.GetLogs(_selectedMiniAppConsoleId);
            MiniAppsTab.MiniAppConsoleBox.Text = logs.Count == 0 ? "(Нет вывода в stdout/stderr)" : string.Join(Environment.NewLine, logs);
            MiniAppsTab.MiniAppConsoleBox.ScrollToEnd();
        }
    }

    private void BuildMiniAppsList()
    {
        if (MiniAppsTab.MiniAppsListPanel == null) return;
        MiniAppsTab.MiniAppsListPanel.Children.Clear();
        var apps = _state.Payload.Memory.MiniApps;
        double cw = GetCardWidth();
        if (apps.Count == 0)
        {
            var empty = new Border { Width = cw, Padding = new Thickness(18), BorderThickness = new Thickness(1) };
            empty.SetResourceReference(Border.BackgroundProperty, "PanelBrush");
            empty.SetResourceReference(Border.BorderBrushProperty, "GlassBorderBrush");
            empty.SetResourceReference(Border.CornerRadiusProperty, "SmallCornerRadius");
            var tb = new TextBlock { Text = "Пока не добавлено ни одного мини-приложения. Добавьте .exe, .ps1 или .bat выше." };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            empty.Child = tb;
            MiniAppsTab.MiniAppsListPanel.Children.Add(empty);
            return;
        }

        foreach (var app in apps)
        {
            bool running = _state.MiniApps.IsRunning(app.Id);
            int? pid = _state.MiniApps.GetPid(app.Id);
            var card = new Border { Width = cw, Margin = new Thickness(0, 0, 12, 12), Padding = new Thickness(15), BorderThickness = new Thickness(1) };
            card.SetResourceReference(Border.BackgroundProperty, "CardBrush");
            card.SetResourceReference(Border.BorderBrushProperty, running ? "AccentBorderBrush" : "GlassBorderBrush");
            card.SetResourceReference(Border.CornerRadiusProperty, "GlobalCornerRadius");

            var sp = new StackPanel();
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var badges = new StackPanel { Orientation = Orientation.Horizontal };
            badges.Children.Add(Badge(running ? $"RUNNING PID {pid}" : "STOPPED", running ? "SuccessSoftBrush" : "PanelBrush", running ? "SuccessBrush" : "MutedBrush"));
            badges.Children.Add(Badge(string.IsNullOrWhiteSpace(app.Category) ? "Утилиты" : app.Category, "AccentSoftBrush", "AccentBrush"));
            top.Children.Add(badges);

            var title = new TextBlock { Text = app.Name, FontSize = 14, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 3) };
            var pathTxt = new TextBlock { Text = string.IsNullOrWhiteSpace(app.Description) ? app.ExecutablePath : app.Description, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
            pathTxt.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");

            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            var toggleBtn = new Button
            {
                Style = (Style)FindResource(running ? "GhostBtn" : "PrimaryBtn"),
                Padding = new Thickness(10, 5, 10, 5),
                FontSize = 11,
                Margin = new Thickness(0, 0, 8, 0)
            };
            AppIcons.SetButtonContent(toggleBtn, running ? "IconStop" : "IconPlay", running ? Loc.T("Stop", "Остановить") : Loc.T("Run", "Запустить"), 12, 6);
            toggleBtn.Click += (_, _) =>
            {
                var r = running ? _state.MiniApps.Stop(app.Id) : _state.MiniApps.Start(app);
                _selectedMiniAppConsoleId = app.Id;
                MiniAppsTab.MiniAppConsolePanel.Visibility = Visibility.Visible;
                MiniAppsTab.MiniAppConsoleTitle.Text = $"Консоль: {app.Name}";
                RefreshMiniAppsAndConsole();
                _state.Notify(r.Message, !r.Ok);
            };
            actions.Children.Add(toggleBtn);

            var logBtn = new Button { Style = (Style)FindResource("GhostBtn"), Padding = new Thickness(9, 5, 9, 5), FontSize = 11, Margin = new Thickness(0, 0, 8, 0) };
            AppIcons.SetButtonContent(logBtn, "IconTerminal", Loc.T("Logs", "Логи"), 12, 6);
            logBtn.Click += (_, _) =>
            {
                _selectedMiniAppConsoleId = app.Id;
                MiniAppsTab.MiniAppConsolePanel.Visibility = Visibility.Visible;
                MiniAppsTab.MiniAppConsoleTitle.Text = $"Консоль: {app.Name}";
                RefreshMiniAppsAndConsole();
            };
            actions.Children.Add(logBtn);

            var delBtn = new Button { Content = "Удалить", Style = (Style)FindResource("GhostBtn"), Padding = new Thickness(9, 5, 9, 5), FontSize = 11 };
            delBtn.Click += async (_, _) =>
            {
                _state.MiniApps.Stop(app.Id);
                await Task.Run(() => WorkshopBridge.DeleteMiniApp(_state.MemoryPath, app.Id));
                if (_selectedMiniAppConsoleId == app.Id) MiniAppsTab.MiniAppConsolePanel.Visibility = Visibility.Collapsed;
                await _state.ReloadAsync();
            };
            actions.Children.Add(delBtn);

            sp.Children.Add(top);
            sp.Children.Add(title);
            sp.Children.Add(pathTxt);
            sp.Children.Add(actions);
            card.Child = sp;
            Anim.AttachHoverLift(card);
            MiniAppsTab.MiniAppsListPanel.Children.Add(card);
        }
    }

    internal void OnBrowseMiniAppExe(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "Исполняемые и скрипты (*.exe;*.ps1;*.bat;*.cmd;*.py)|*.exe;*.ps1;*.bat;*.cmd;*.py|Все файлы (*.*)|*.*" };
        if (dlg.ShowDialog() == true)
        {
            MiniAppsTab.MaExePathBox.Text = dlg.FileName;
            if (string.IsNullOrWhiteSpace(MiniAppsTab.MaNameBox.Text))
                MiniAppsTab.MaNameBox.Text = Path.GetFileNameWithoutExtension(dlg.FileName);
        }
    }

    internal async void OnSaveMiniApp(object sender, RoutedEventArgs e)
    {
        var name = MiniAppsTab.MaNameBox.Text.Trim();
        var exe = MiniAppsTab.MaExePathBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(exe))
        {
            _state.Notify("Укажите название и путь к мини-приложению", true);
            return;
        }
        var cfg = new MiniAppConfig
        {
            Id = $"mini-{Guid.NewGuid().ToString("N")[..8]}",
            Name = name,
            Category = string.IsNullOrWhiteSpace(MiniAppsTab.MaCategoryBox.Text) ? "Утилиты" : MiniAppsTab.MaCategoryBox.Text.Trim(),
            Description = MiniAppsTab.MaDescBox.Text.Trim(),
            ExecutablePath = exe,
            Arguments = MiniAppsTab.MaArgsBox.Text.Trim(),
            WorkingDirectory = Path.GetDirectoryName(exe) ?? "",
            RunAsAdmin = MiniAppsTab.MaAdminCheck.IsChecked == true,
            CreatedAt = (ulong)DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        };
        var res = await Task.Run(() => WorkshopBridge.SaveMiniApp(_state.MemoryPath, cfg));
        await _state.ReloadAsync();
        _state.Notify(res.Message, !res.Ok);
        if (res.Ok)
        {
            MiniAppsTab.MaNameBox.Clear();
            MiniAppsTab.MaExePathBox.Clear();
            MiniAppsTab.MaArgsBox.Clear();
            MiniAppsTab.MaDescBox.Clear();
        }
    }

    internal void OnRefreshMiniAppConsole(object sender, RoutedEventArgs e) => RefreshMiniAppsAndConsole();
    internal void OnCloseMiniAppConsole(object sender, RoutedEventArgs e)
    {
        _selectedMiniAppConsoleId = null;
        MiniAppsTab.MiniAppConsolePanel.Visibility = Visibility.Collapsed;
    }

    // ---- Existing Custom Tweaks & Accounts & Import/Export ----
    private void BuildCustomTweaksList(bool animate = false)
    {
        CatalogTab.CustomTweaksPanel.Children.Clear();
        var list = _state.Payload.CustomTweaks;
        double cw = GetCardWidth();
        if (list.Count == 0)
        {
            var empty = new Border { Width = cw, Padding = new Thickness(18), BorderThickness = new Thickness(1) };
            empty.SetResourceReference(Border.BackgroundProperty, "PanelBrush");
            empty.SetResourceReference(Border.BorderBrushProperty, "GlassBorderBrush");
            empty.SetResourceReference(Border.CornerRadiusProperty, "SmallCornerRadius");
            var tb = new TextBlock { Text = "Вы ещё не создали собственных твиков. Перейдите во вкладку «Создать твик»." };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            empty.Child = tb;
            CatalogTab.CustomTweaksPanel.Children.Add(empty);
            return;
        }

        int ctIdx = 0;
        foreach (var ct in list)
        {
            var card = new Border { Width = cw, Margin = new Thickness(0, 0, 12, 12), Padding = new Thickness(15), BorderThickness = new Thickness(1) };
            card.SetResourceReference(Border.BackgroundProperty, "CardBrush");
            card.SetResourceReference(Border.BorderBrushProperty, ct.State == 1 ? "AccentBorderBrush" : "GlassBorderBrush");
            card.SetResourceReference(Border.CornerRadiusProperty, "GlobalCornerRadius");

            var sp = new StackPanel();
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var toggle = new AnimatedToggleSwitch { IsChecked = ct.State == 1 };
            System.Windows.Automation.AutomationProperties.SetName(toggle, ct.Name);
            DockPanel.SetDock(toggle, Dock.Right);
            toggle.Click += async (_, _) => await _state.ApplyTweakAsync(ct.Id, toggle.IsChecked == true);

            top.Children.Add(toggle);
            top.Children.Add(new TextBlock { Text = ct.Name, FontSize = 13.5, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });

            var desc = new TextBlock { Text = $"{ct.Description}  ·  Автор: {ct.AuthorName}", FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
            desc.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");

            var delBtn = new Button { Content = "Удалить", Style = (Style)FindResource("GhostBtn"), Padding = new Thickness(9, 4, 9, 4), FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Right };
            delBtn.Click += async (_, _) =>
            {
                await Task.Run(() => CoreBridge.DeleteCustomTweak(_state.MemoryPath, ct.Id));
                await _state.ReloadAsync();
            };

            sp.Children.Add(top);
            sp.Children.Add(desc);
            sp.Children.Add(delBtn);
            card.Child = sp;
            Anim.AttachHoverLift(card);
            if (animate && ctIdx < 16) Anim.FadeSlideIn(card, 8, Math.Min(ctIdx * 16, 130));
            ctIdx++;
            CatalogTab.CustomTweaksPanel.Children.Add(card);
        }
    }

    private void BuildAccountsList()
    {
        AccountTab.AccountsListPanel.Children.Clear();
        var activeId = _state.Payload.Memory.ActiveAccountId;
        foreach (var acc in _state.Payload.Memory.Accounts)
        {
            bool active = acc.Id == activeId;
            var card = new Border { Width = 290, Margin = new Thickness(0, 0, 10, 10), Padding = new Thickness(13), BorderThickness = new Thickness(1) };
            card.SetResourceReference(Border.BackgroundProperty, "PanelBrush");
            card.SetResourceReference(Border.BorderBrushProperty, active ? "AccentBorderBrush" : "GlassBorderBrush");
            card.SetResourceReference(Border.CornerRadiusProperty, "SmallCornerRadius");

            var dp = new DockPanel();
            var btn = new Button
            {
                Content = active ? "Активен" : "Выбрать",
                IsEnabled = !active,
                Style = (Style)FindResource("GhostBtn"),
                Padding = new Thickness(9, 4, 9, 4),
                FontSize = 10.5
            };
            DockPanel.SetDock(btn, Dock.Right);
            btn.Click += async (_, _) =>
            {
                await Task.Run(() => CoreBridge.SetActiveAccount(_state.MemoryPath, acc.Id));
                await _state.ReloadAsync();
            };

            var info = new StackPanel();
            info.Children.Add(new TextBlock { Text = acc.Username, FontSize = 13, FontWeight = FontWeights.Bold });
            var bio = new TextBlock { Text = string.IsNullOrWhiteSpace(acc.Bio) ? "Локальный разработчик" : acc.Bio, FontSize = 10.5 };
            bio.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            info.Children.Add(bio);

            dp.Children.Add(btn);
            dp.Children.Add(info);
            card.Child = dp;
            AccountTab.AccountsListPanel.Children.Add(card);
        }
    }

    internal async void OnCreateCustomTweak(object sender, RoutedEventArgs e)
    {
        var name = CreateTweakTab.CtNameBox.Text.Trim();
        var path = CreateTweakTab.CtPathBox.Text.Trim();
        var valName = CreateTweakTab.CtValueNameBox.Text.Trim();
        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(path))
        {
            _state.Notify("Укажите название и путь в реестре", true);
            return;
        }

        var acc = _state.ActiveAccount;
        var item = new CustomTweakSnapshot
        {
            Id = $"custom-{Guid.NewGuid().ToString("N")[..8]}",
            AuthorId = acc?.Id ?? "local",
            AuthorName = acc?.Username ?? "Локальный автор",
            Name = name,
            Description = CreateTweakTab.CtDescBox.Text.Trim(),
            Category = (CreateTweakTab.CtCategoryBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Performance",
            Os = (CreateTweakTab.CtOsBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "All",
            Ops =
            [
                new CustomRegistryOp
                {
                    Hive = (CreateTweakTab.CtHiveBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "HKCU",
                    Path = path,
                    ValueName = valName,
                    ValueType = (CreateTweakTab.CtTypeBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "DWORD",
                    OnValue = CreateTweakTab.CtOnBox.Text.Trim(),
                    OffValue = CreateTweakTab.CtOffBox.Text.Trim()
                }
            ]
        };

        var res = await Task.Run(() => CoreBridge.SaveCustomTweak(_state.MemoryPath, item));
        await _state.ReloadAsync();
        _state.Notify(res.Message, !res.Ok);
        if (res.Ok) SwitchTab("catalog");
    }

    internal void OnBrowseCreateDll(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "Native DLL (*.dll)|*.dll" };
        if (dlg.ShowDialog() == true) CreateModTab.NativeDllBox.Text = dlg.FileName;
    }

    internal async void OnCreateMod(object sender, RoutedEventArgs e)
    {
        var name = CreateModTab.ModNameBox.Text.Trim();
        bool isNative = CreateModTab.ModTypeNative.IsChecked == true;
        bool isWin = CreateModTab.ModTypeWin.IsChecked == true;

        var source = isNative ? CreateModTab.NativeSourceBox.Text : "";
        var parsed = isNative ? NativeModService.ParseWindhawkHeader(source) : default;
        if (string.IsNullOrEmpty(name) && isNative && !string.IsNullOrWhiteSpace(parsed.Name))
            name = parsed.Name;

        if (string.IsNullOrEmpty(name))
        {
            _state.Notify("Введите название мода", true);
            return;
        }

        var acc = _state.ActiveAccount;
        var mod = new WorkshopMod
        {
            Id = $"mod-{Guid.NewGuid().ToString("N")[..8]}",
            Kind = isNative ? "native_mod" : isWin ? "windows_mod" : "app_mod",
            AuthorId = acc?.Id ?? "local",
            AuthorName = acc?.Username ?? (string.IsNullOrWhiteSpace(parsed.Author) ? "Локальный автор" : parsed.Author),
            Author = acc?.Username ?? parsed.Author,
            Name = name,
            Version = !string.IsNullOrWhiteSpace(CreateModTab.ModVersionBox.Text) ? CreateModTab.ModVersionBox.Text.Trim() : (string.IsNullOrWhiteSpace(parsed.Version) ? "1.0.0" : parsed.Version),
            Description = !string.IsNullOrWhiteSpace(CreateModTab.ModDescBox.Text) ? CreateModTab.ModDescBox.Text.Trim() : parsed.Description,
            RestartExplorer = isWin && CreateModTab.ModRestartExplorerCheck.IsChecked == true
        };

        if (isNative)
        {
            mod.SourceCode = source;
            mod.Readme = parsed.Readme;
            mod.SettingsYaml = parsed.SettingsYaml;
            mod.IncludePatterns = CreateModTab.NativeIncludeBox.Text.Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim()).ToList();
            if (mod.IncludePatterns.Count == 0 && parsed.Includes.Count > 0)
                mod.IncludePatterns = parsed.Includes;
            mod.ExcludePatterns = parsed.Excludes;

            if (!string.IsNullOrWhiteSpace(CreateModTab.NativeDllBox.Text))
            {
                mod.DllPath = CreateModTab.NativeDllBox.Text.Trim();
                var val = await Task.Run(() => WorkshopBridge.ValidateModDll(mod.DllPath));
                mod.Architecture = val.Arch;
                if (!val.Ok) { _state.Notify(val.Message, true); return; }
            }
            else if (!string.IsNullOrWhiteSpace(source))
            {
                var comp = await Task.Run(() => NativeModService.CompileModSource(mod.Id, source));
                if (!comp.Ok)
                {
                    _state.Notify($"Ошибка компиляции C++: {comp.Message}", true);
                    return;
                }
                mod.DllPath = comp.DllPath;
                mod.Architecture = "x64";
            }
        }
        else if (isWin)
        {
            if (!string.IsNullOrWhiteSpace(CreateModTab.ModRegPathBox.Text))
            {
                mod.Ops.Add(new CustomRegistryOp
                {
                    Hive = (CreateModTab.ModHiveBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "HKCU",
                    Path = CreateModTab.ModRegPathBox.Text.Trim(),
                    ValueName = CreateModTab.ModRegNameBox.Text.Trim(),
                    ValueType = int.TryParse(CreateModTab.ModRegOnBox.Text.Trim(), out _) ? "DWORD" : "SZ",
                    OnValue = CreateModTab.ModRegOnBox.Text.Trim(),
                    OffValue = CreateModTab.ModRegOffBox.Text.Trim()
                });
            }
            mod.ScriptOn = CreateModTab.ModScriptOnBox.Text;
            mod.ScriptOff = CreateModTab.ModScriptOffBox.Text;
        }
        else
        {
            mod.AccentOverride = CreateModTab.AppModAccentBox.Text.Trim();
            mod.HeroTitleOverride = CreateModTab.AppModTitleBox.Text.Trim();
            mod.HeroBadgeOverride = CreateModTab.AppModBadgeBox.Text.Trim();
            if (uint.TryParse(CreateModTab.AppModRadiusBox.Text.Trim(), out var r))
                mod.CornerRadiusOverride = Math.Clamp(r, 0u, 20u);
        }

        var res = await Task.Run(() => CoreBridge.SaveMod(_state.MemoryPath, mod));
        await _state.ReloadAsync(_hostWindow);
        _state.Notify(res.Message, !res.Ok);
        if (res.Ok) SwitchTab("catalog");
    }

    internal async void OnCreateOrLoginAccount(object sender, RoutedEventArgs e)
    {
        var username = AccountTab.AccNameBox.Text.Trim();
        if (username.Length < 2)
        {
            _state.Notify("Никнейм должен содержать минимум 2 символа", true);
            return;
        }

        var hash = AppState.HashPassword(AccountTab.AccPassBox.Password);
        var existing = _state.Payload.Memory.Accounts.FirstOrDefault(a =>
            string.Equals(a.Username, username, StringComparison.OrdinalIgnoreCase));

        if (existing != null)
        {
            if (!string.IsNullOrEmpty(existing.PasswordHash) && existing.PasswordHash != hash)
            {
                _state.Notify("Неверный пароль для существующей локальной учётной записи", true);
                return;
            }
            await Task.Run(() => CoreBridge.SetActiveAccount(_state.MemoryPath, existing.Id));
            await _state.ReloadAsync();
            _state.Notify($"Вы вошли как {existing.Username}");
            return;
        }

        var acc = new LocalAccount
        {
            Id = $"acc-{Guid.NewGuid().ToString("N")[..8]}",
            Username = username,
            Bio = AccountTab.AccBioBox.Text.Trim(),
            PasswordHash = hash,
            AvatarHex = _state.Payload.Memory.Customization.AccentHex
        };
        var res = await Task.Run(() => CoreBridge.SaveAccount(_state.MemoryPath, acc, true));
        await _state.ReloadAsync();
        _state.Notify(res.Message, !res.Ok);
    }

    private void ExportMod(WorkshopMod mod)
    {
        var dlg = new SaveFileDialog
        {
            Filter = "Пакет мода MyTweakerStudio (*.mtsmod)|*.mtsmod",
            FileName = $"{mod.Id}.mtsmod"
        };
        if (dlg.ShowDialog() == true)
        {
            var json = JsonSerializer.Serialize(mod, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(dlg.FileName, json);
            _state.Notify($"Мод экспортирован: {Path.GetFileName(dlg.FileName)}");
        }
    }

    private void OnImportMod(object sender, RoutedEventArgs e)
    {
        SwitchTab("upload");
        OnUploadPickFile(sender, e);
    }

    internal async void OnUploadPickFile(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Filter = "Все поддерживаемые (*.mtp;*.exe;*.ps1;*.bat;*.cmd;*.py;*.cpp;*.dll;*.mtsmod;*.reg)|*.mtp;*.exe;*.ps1;*.bat;*.cmd;*.py;*.cpp;*.dll;*.mtsmod;*.reg|Signed Plugins (*.mtp)|*.mtp|Все файлы (*.*)|*.*"
        };
        if (dlg.ShowDialog() != true) return;

        var path = dlg.FileName;
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == PluginSystemService.PluginExtension)
        {
            var pDlg = new PluginInstallWindow(_state, path) { Owner = _hostWindow };
            if (pDlg.ShowDialog() == true)
            {
                SwitchTab("catalog");
                _state.Notify(pDlg.InstallResult?.Message ?? Loc.T("Plugin installed", "Плагин установлен"));
            }
            return;
        }
        UploadTab.UploadFilePathBox.Text = path;
        UploadTab.UploadConsentCheck.IsChecked = false;
        UploadTab.UploadMetadataSection.Visibility = Visibility.Visible;

        var sec = await Task.Run(() => WorkshopBridge.InspectPackageSecurity(path));
        _pendingSecurityReport = sec;

        string sigStr = sec.IsSigned
            ? (sec.IsSignatureValid ? $"Signed: {sec.SignerSubject}" : $"Untrusted Cert: {sec.SignerSubject}")
            : (Loc.IsEnglish ? "Not digitally signed" : "Цифровая подпись отсутствует");
        UploadTab.UploadSecurityBadgeText.Text = sec.RiskBadge;
        string bgKey = sec.IsSignatureValid ? "SuccessSoftBrush" : (sec.IsSigned ? "DangerSoftBrush" : "WarningSoftBrush");
        string fgKey = sec.IsSignatureValid ? "SuccessBrush" : (sec.IsSigned ? "DangerBrush" : "WarningBrush");
        UploadTab.UploadSecurityBadgeBorder.SetResourceReference(Border.BackgroundProperty, bgKey);
        UploadTab.UploadSecurityBadgeText.SetResourceReference(TextBlock.ForegroundProperty, fgKey);
        UploadTab.UploadSecurityDetailsText.Text =
            $"File: {sec.FileKind} ({Math.Max(1, sec.SizeBytes / 1024.0):F1} KB)\n" +
            $"Signature: {sigStr}\n" +
            $"SHA-256: {sec.Sha256}";

        // Prompt user with sensible pre-filled defaults for Name, Version, Description
        UploadTab.UploadNameBox.Text = Path.GetFileNameWithoutExtension(path);
        UploadTab.UploadVersionBox.Text = "1.0.0";
        UploadTab.UploadDescBox.Text = "";
        UploadTab.UploadExtraBox.Text = "";

        if (ext is ".exe" or ".ps1" or ".bat" or ".cmd" or ".py")
        {
            UploadTab.UploadKindMini.IsChecked = true;
            UploadTab.UploadDescBox.Text = Loc.IsEnglish ? $"Local mini-app ({sec.FileKind})" : $"Локальное мини-приложение ({sec.FileKind})";
        }
        else if (ext == ".cpp")
        {
            UploadTab.UploadKindMod.IsChecked = true;
            var src = await File.ReadAllTextAsync(path);
            var parsed = NativeModService.ParseWindhawkHeader(src);
            if (!string.IsNullOrWhiteSpace(parsed.Name)) UploadTab.UploadNameBox.Text = parsed.Name;
            if (!string.IsNullOrWhiteSpace(parsed.Version)) UploadTab.UploadVersionBox.Text = parsed.Version;
            if (!string.IsNullOrWhiteSpace(parsed.Description)) UploadTab.UploadDescBox.Text = parsed.Description;
            UploadTab.UploadExtraBox.Text = string.Join(", ", parsed.Includes);
        }
        else if (ext == ".dll")
        {
            UploadTab.UploadKindMod.IsChecked = true;
            var val = await Task.Run(() => WorkshopBridge.ValidateModDll(path));
            UploadTab.UploadDescBox.Text = val.Ok
                ? $"Native x64 hook DLL ({val.Message})"
                : $"Warning: {val.Message}";
        }
        else if (ext == ".mtsmod")
        {
            UploadTab.UploadKindMod.IsChecked = true;
            try
            {
                var json = await File.ReadAllTextAsync(path);
                var parsed = JsonSerializer.Deserialize<WorkshopMod>(json);
                if (parsed != null)
                {
                    if (!string.IsNullOrWhiteSpace(parsed.Name)) UploadTab.UploadNameBox.Text = parsed.Name;
                    if (!string.IsNullOrWhiteSpace(parsed.Version)) UploadTab.UploadVersionBox.Text = parsed.Version;
                    UploadTab.UploadDescBox.Text = parsed.Description;
                    UploadTab.UploadExtraBox.Text = string.Join(", ", parsed.IncludePatterns);
                }
            }
            catch { }
        }
        else if (ext == ".reg")
        {
            UploadTab.UploadKindTweak.IsChecked = true;
            UploadTab.UploadDescBox.Text = Loc.IsEnglish ? "Imported Windows registry tweak (.reg)" : "Импортированный твик реестра (.reg)";
        }

        UploadTab.UploadNameBox.Focus();
    }

    internal async void OnUploadConfirmSave(object sender, RoutedEventArgs e)
    {
        var path = UploadTab.UploadFilePathBox.Text.Trim();
        var name = UploadTab.UploadNameBox.Text.Trim();
        var version = string.IsNullOrWhiteSpace(UploadTab.UploadVersionBox.Text) ? "1.0.0" : UploadTab.UploadVersionBox.Text.Trim();
        var desc = UploadTab.UploadDescBox.Text.Trim();

        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            _state.Notify(Loc.IsEnglish ? "Select a valid file first" : "Сначала выберите существующий файл", true);
            return;
        }
        if (string.IsNullOrWhiteSpace(name))
        {
            _state.Notify(Loc.IsEnglish ? "Please enter a name for the uploaded item" : "Укажите название загружаемого объекта", true);
            return;
        }
        if (UploadTab.UploadConsentCheck.IsChecked != true)
        {
            _state.Notify(Loc.IsEnglish ? "Please confirm the safety consent checkbox" : "Подтвердите согласие с проверкой безопасности", true);
            return;
        }
        if (!await _state.EnsureSafetyConsentAsync(Window.GetWindow(this))) return;

        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (UploadTab.UploadKindMini.IsChecked == true)
        {
            var cfg = new MiniAppConfig
            {
                Id = $"mini-{Guid.NewGuid().ToString("N")[..8]}",
                Name = $"{name} (v{version})",
                Description = string.IsNullOrWhiteSpace(desc) ? $"SHA-256: {_pendingSecurityReport?.Sha256[..12]}" : desc,
                ExecutablePath = path,
                Arguments = UploadTab.UploadExtraBox.Text.Trim(),
                WorkingDirectory = Path.GetDirectoryName(path) ?? "",
                Category = "Uploaded",
                CreatedAt = (ulong)DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            };
            var res = await Task.Run(() => WorkshopBridge.SaveMiniApp(_state.MemoryPath, cfg));
            await _state.ReloadAsync();
            _state.Notify(res.Message, !res.Ok);
            if (res.Ok) SwitchTab("miniapps");
            return;
        }

        if (UploadTab.UploadKindTweak.IsChecked == true && ext == ".reg")
        {
            var ops = ParseRegFileOps(await File.ReadAllTextAsync(path));
            if (ops.Count == 0)
            {
                _state.Notify(Loc.IsEnglish ? "No supported DWORD/SZ keys found in .reg file" : "В файле .reg не найдено поддерживаемых ключей DWORD/SZ", true);
                return;
            }
            var acc = _state.ActiveAccount;
            var ct = new CustomTweakSnapshot
            {
                Id = $"custom-{Guid.NewGuid().ToString("N")[..8]}",
                AuthorId = acc?.Id ?? "local",
                AuthorName = acc?.Username ?? "Local",
                Name = $"{name} ({version})",
                Description = desc,
                Category = "Performance",
                Os = "All",
                Ops = ops
            };
            var res = await Task.Run(() => CoreBridge.SaveCustomTweak(_state.MemoryPath, ct));
            await _state.ReloadAsync();
            _state.Notify(res.Message, !res.Ok);
            if (res.Ok) SwitchTab("catalog");
            return;
        }

        // Mod (.mtsmod / .cpp / .dll)
        WorkshopMod? mod = null;
        if (ext == ".dll")
        {
            var val = await Task.Run(() => WorkshopBridge.ValidateModDll(path));
            if (!val.Ok) { _state.Notify(val.Message, true); return; }
            mod = new WorkshopMod
            {
                Id = $"mod-{Guid.NewGuid().ToString("N")[..8]}",
                Kind = "native_mod",
                Name = name,
                Version = version,
                Description = desc,
                AuthorName = _state.ActiveAccount?.Username ?? "Local",
                DllPath = path,
                Architecture = val.Arch,
                IncludePatterns = UploadTab.UploadExtraBox.Text.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).ToList()
            };
        }
        else if (ext == ".cpp")
        {
            var src = await File.ReadAllTextAsync(path);
            var parsed = NativeModService.ParseWindhawkHeader(src);
            var includes = UploadTab.UploadExtraBox.Text.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).ToList();
            if (includes.Count == 0) includes = parsed.Includes;
            mod = new WorkshopMod
            {
                Id = $"mod-{Guid.NewGuid().ToString("N")[..8]}",
                Kind = "native_mod",
                Name = name,
                Version = version,
                Description = desc,
                AuthorName = string.IsNullOrWhiteSpace(parsed.Author) ? (_state.ActiveAccount?.Username ?? "Local") : parsed.Author,
                IncludePatterns = includes,
                ExcludePatterns = parsed.Excludes,
                Readme = parsed.Readme,
                SettingsYaml = parsed.SettingsYaml,
                SourceCode = src
            };
        }
        else if (ext == ".mtsmod")
        {
            mod = JsonSerializer.Deserialize<WorkshopMod>(await File.ReadAllTextAsync(path));
            if (mod != null)
            {
                mod.Name = name;
                mod.Version = version;
                mod.Description = desc;
                mod.Enabled = false;
            }
        }

        if (mod == null)
        {
            _state.Notify(Loc.IsEnglish ? "Unsupported mod format" : "Неподдерживаемый формат файла мода", true);
            return;
        }

        var saveModRes = await Task.Run(() => CoreBridge.SaveMod(_state.MemoryPath, mod));
        await _state.ReloadAsync(_hostWindow);
        _state.Notify(saveModRes.Message, !saveModRes.Ok);
        if (saveModRes.Ok) SwitchTab("catalog");
    }

    private static List<CustomRegistryOp> ParseRegFileOps(string regText)
    {
        var ops = new List<CustomRegistryOp>();
        string curHive = "";
        string curPath = "";
        foreach (var raw in regText.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                var key = line[1..^1];
                if (key.StartsWith("HKEY_CURRENT_USER\\", StringComparison.OrdinalIgnoreCase))
                {
                    curHive = "HKCU";
                    curPath = key["HKEY_CURRENT_USER\\".Length..];
                }
                else if (key.StartsWith("HKEY_LOCAL_MACHINE\\", StringComparison.OrdinalIgnoreCase))
                {
                    curHive = "HKLM";
                    curPath = key["HKEY_LOCAL_MACHINE\\".Length..];
                }
                else
                {
                    curHive = "";
                    curPath = "";
                }
            }
            else if (!string.IsNullOrEmpty(curHive) && line.StartsWith('"'))
            {
                var eq = line.IndexOf('=');
                if (eq <= 1) continue;
                var valName = line[1..eq].Trim().TrimEnd('"');
                var rhs = line[(eq + 1)..].Trim();
                if (rhs.StartsWith("dword:", StringComparison.OrdinalIgnoreCase) &&
                    uint.TryParse(rhs["dword:".Length..], System.Globalization.NumberStyles.HexNumber, null, out var dv))
                {
                    ops.Add(new CustomRegistryOp { Hive = curHive, Path = curPath, ValueName = valName, ValueType = "DWORD", OnValue = dv.ToString(), OffValue = "0" });
                }
                else if (rhs.StartsWith('"') && rhs.EndsWith('"') && rhs.Length >= 2)
                {
                    ops.Add(new CustomRegistryOp { Hive = curHive, Path = curPath, ValueName = valName, ValueType = "SZ", OnValue = rhs[1..^1], OffValue = "" });
                }
            }
        }
        return ops;
    }

    // ---- Signed .mtp Plugin & Author Key Studio ----

    private void RefreshPluginsTab()
    {
        if (PluginsTab.PluginsTabTitleText == null) return;

        PluginsTab.PluginsTabTitleText.Text = Loc.T("Plugins & Official Updates (.mtp)", "Плагины и обновления (.mtp)");
        PluginsTab.PluginsTabSubText.Text = Loc.T(
            "Install verified .mtp plugins and theme/bugfix updates for MyTweakerStudio. Official releases are verified via the embedded Seiiertags public key.",
            "Устанавливайте проверенные плагины, темы и исправления .mtp для MyTweakerStudio. Официальные выпуски автоматически сверяются с ключом Seiiertags.");
        AppIcons.SetButtonContent(PluginsTab.PluginsOpenFileBtn, "IconPackage", Loc.T("Open & Install .mtp...", "Открыть и установить .mtp..."), 13.5);
        AppIcons.SetButtonContent(PluginsTab.PluginBindAssocBtn, "IconLink", Loc.T("Associate .mtp in Windows", "Привязать .mtp к Windows"), 13);
        AppIcons.SetButtonContent(PluginsTab.PluginExportKeyBtn, "IconUpload", Loc.T("Export .mtkey", "Экспорт .mtkey"), 12.5, 6);
        AppIcons.SetButtonContent(PluginsTab.PluginImportKeyBtn, "IconDownload", Loc.T("Import .mtkey", "Импорт .mtkey"), 12.5, 6);
        AppIcons.SetButtonContent(PluginsTab.PluginGenKeyBtn, "IconGear", Loc.T("Generate Key", "Создать ключ"), 12.5, 6);
        PluginsTab.PluginBuilderHeadingText.Text = Loc.T("Build & Sign Official .mtp Package", "Сборка и цифровая подпись пакета .mtp");
        PluginsTab.PluginNameLabel.Text = Loc.T("Plugin / Update Name *", "Название плагина / обновления *");
        PluginsTab.PluginVerLabel.Text = Loc.T("Version *", "Версия *");
        PluginsTab.PluginAuthorLabel.Text = Loc.T("Author *", "Автор *");
        PluginsTab.PluginDescLabel.Text = Loc.T("Description *", "Описание плагина *");
        PluginsTab.PluginChangelogLabel.Text = Loc.T("Changelog / Fixes", "Список изменений (Changelog)");
        PluginsTab.PluginIncludeLabel.Text = Loc.T("Select items from your memory.mts to include:", "Какие элементы из вашей memory.mts упаковать в плагин:");
        AppIcons.SetButtonContent(PluginsTab.PluginBuildSignBtn, "IconKey", Loc.T("Sign & Save .mtp", "Подписать и сохранить .mtp"), 13.5);
        PluginsTab.PluginSignHintText.Text = Loc.T(
            "Private key is unlocked in memory via Windows DPAPI only on this PC and is never embedded in MyTweakerStudio.",
            "Приватный ключ расшифровывается в памяти через Windows DPAPI только на вашем ПК и никогда не встраивается в MyTweakerStudio.");

        var officialFp = PluginSystemService.GetOfficialPublicKeyFingerprint();
        bool hasPriv = PluginSystemService.HasLocalAuthorPrivateKey();
        bool matchesOfficial = PluginSystemService.LocalKeyMatchesOfficial();
        var localFp = PluginSystemService.ComputePublicKeyFingerprint(PluginSystemService.GetLocalPublicKeyBase64());

        // Strict release protection: hide signing, key export/import, and key generation UI on all end-user machines!
        PluginsTab.PluginGenKeyBtn.Visibility = Visibility.Collapsed;
        PluginsTab.PluginImportKeyBtn.Visibility = Visibility.Collapsed;
        PluginsTab.PluginExportKeyBtn.Visibility = (hasPriv && matchesOfficial) ? Visibility.Visible : Visibility.Collapsed;
        PluginsTab.PluginAuthorStudioPanel.Visibility = (hasPriv && matchesOfficial) ? Visibility.Visible : Visibility.Collapsed;

        if (hasPriv && matchesOfficial)
        {
            PluginsTab.PluginKeyHeadlineText.Text = Loc.T(
                $"Official Author Studio Active (Seiiertags) — {localFp}",
                $"Режим официального автора активен (Seiiertags) — {localFp}");
            PluginsTab.PluginKeyHeadlineText.SetResourceReference(TextBlock.ForegroundProperty, "SuccessBrush");
            PluginsTab.PluginKeyDetailText.Text = Loc.T(
                $"Your PC holds the DPAPI-protected private key matching the embedded app key ({officialFp}).",
                $"На этом ПК найден ваш DPAPI-приватный ключ, совпадающий со встроенным публичным ({officialFp}).");
            PluginsTab.PluginBuildSignBtn.IsEnabled = true;
        }
        else
        {
            PluginsTab.PluginKeyHeadlineText.Text = Loc.T(
                $"Official Signature Verification Enabled — {officialFp}",
                $"Проверка официальной подписи активна — {officialFp}");
            PluginsTab.PluginKeyHeadlineText.SetResourceReference(TextBlock.ForegroundProperty, "SuccessBrush");
            PluginsTab.PluginKeyDetailText.Text = Loc.T(
                $"Official .mtp plugins and updates from Seiiertags are verified against the embedded public key ({officialFp}).",
                $"Официальные плагины и обновления .mtp от Seiiertags проверяются встроенным публичным ключом ({officialFp}).");
            PluginsTab.PluginBuildSignBtn.IsEnabled = false;
        }

        PluginsTab.PluginExportKeyBtn.IsEnabled = hasPriv && matchesOfficial;
        bool assocOk = PluginSystemService.IsMtpFileAssociationRegistered();
        PluginsTab.PluginAssocStatusText.Text = assocOk
            ? Loc.T("Windows association (.mtp): Registered (double-click opens Plugin Installer)", "Ассоциация в Windows (.mtp): Активна (двойной клик запускает установщик)")
            : Loc.T("Windows association (.mtp): Not registered yet", "Ассоциация в Windows (.mtp): Пока не привязана");

        RefreshNotificationStylerPanel();

        var mem = _state.Payload.Memory;
        int customTweaks = mem.CustomTweaks.Count;
        int userMods = mem.Mods.Count(m => m.AuthorId != "mts-team");
        int profiles = mem.CustomProfiles.Count;
        int apps = mem.MiniApps.Count;

        PluginsTab.PluginIncTweaksCheck.Content = Loc.T($"Custom tweaks ({customTweaks})", $"Кастомные твики ({customTweaks})");
        PluginsTab.PluginIncModsCheck.Content = Loc.T($"User mods ({userMods})", $"Пользовательские моды ({userMods})");
        PluginsTab.PluginIncProfilesCheck.Content = Loc.T($"Automation profiles ({profiles})", $"Профили автоматизации ({profiles})");
        PluginsTab.PluginIncMiniAppsCheck.Content = Loc.T($"Mini-Apps ({apps})", $"Мини-приложения ({apps})");

        if (_state.ActiveAccount != null && PluginsTab.PluginOutAuthorBox.Text == "MyTweakerStudio Author")
        {
            PluginsTab.PluginOutAuthorBox.Text = _state.ActiveAccount.Username;
        }
    }

    internal void OnOpenMtpFileClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = Loc.T("Open Signed Plugin (.mtp)", "Открыть подписанный плагин (.mtp)"),
            Filter = "MyTweakerStudio Plugin (*.mtp)|*.mtp|All files (*.*)|*.*"
        };
        if (dlg.ShowDialog() != true) return;

        var pDlg = new PluginInstallWindow(_state, dlg.FileName) { Owner = _hostWindow };
        if (pDlg.ShowDialog() == true)
        {
            _state.Notify(pDlg.InstallResult?.Message ?? Loc.T("Plugin installed", "Плагин установлен"));
            SwitchTab("catalog");
        }
    }

    internal void OnRegisterMtpAssocClick(object sender, RoutedEventArgs e)
    {
        bool ok = PluginSystemService.RegisterMtpFileAssociation();
        RefreshPluginsTab();
        _state.Notify(
            ok ? Loc.T("Windows .mtp file association registered.", "Ассоциация .mtp в Windows успешно настроена.")
               : Loc.T("Could not register .mtp file association.", "Не удалось привязать расширение .mtp."),
            !ok);
    }

    internal void OnGenerateDevKeyClick(object sender, RoutedEventArgs e)
    {
        if (PluginSystemService.HasLocalAuthorPrivateKey())
        {
            var confirm = MessageBox.Show(
                Loc.T("Replace the existing local signing key with a new developer keypair? You can export a backup first.", "Заменить текущий локальный ключ на новую пару разработчика? Сначала лучше сделать экспорт .mtkey."),
                "MyTweakerStudio", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes) return;
        }

        var (_, fp) = PluginSystemService.GenerateDeveloperKeyPair(overwrite: true);
        RefreshPluginsTab();
        _state.Notify(Loc.T($"Developer ECDSA P-256 key generated ({fp}).", $"Создан ключ разработчика ECDSA P-256 ({fp})."));
    }

    internal void OnExportAuthorKeyClick(object sender, RoutedEventArgs e)
    {
        var pass = PromptPassword(
            Loc.T("Export Encrypted Author Key (.mtkey)", "Экспорт зашифрованного ключа (.mtkey)"),
            Loc.T("Enter a strong passphrase (min 6 chars) to encrypt the private key backup:", "Введите пароль (минимум 6 символов) для шифрования резервной копии ключа:"));
        if (string.IsNullOrEmpty(pass)) return;

        var dlg = new SaveFileDialog
        {
            Filter = "MyTweakerStudio Author Key (*.mtkey)|*.mtkey",
            FileName = $"author_key_{PluginSystemService.ComputePublicKeyFingerprint(PluginSystemService.GetLocalPublicKeyBase64())}.mtkey"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            PluginSystemService.ExportEncryptedKeyBackup(dlg.FileName, pass);
            _state.Notify(Loc.T("Encrypted private key exported cleanly.", "Приватный ключ зашифрован и экспортирован."));
        }
        catch (Exception ex)
        {
            _state.Notify(ex.Message, true);
        }
    }

    internal void OnImportAuthorKeyClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "MyTweakerStudio Author Key (*.mtkey)|*.mtkey" };
        if (dlg.ShowDialog() != true) return;

        var pass = PromptPassword(
            Loc.T("Import Author Key (.mtkey)", "Импорт ключа автора (.mtkey)"),
            Loc.T("Enter the backup passphrase:", "Введите пароль от файла .mtkey:"));
        if (string.IsNullOrEmpty(pass)) return;

        try
        {
            var fp = PluginSystemService.ImportEncryptedKeyBackup(dlg.FileName, pass);
            RefreshPluginsTab();
            _state.Notify(Loc.T($"Imported signing key ({fp}).", $"Импортирован ключ подписи ({fp})."));
        }
        catch (Exception ex)
        {
            _state.Notify(Loc.T($"Import failed: {ex.Message}", $"Ошибка импорта: {ex.Message}"), true);
        }
    }

    internal void OnBuildSignedMtpClick(object sender, RoutedEventArgs e)
    {
        if (!PluginSystemService.HasLocalAuthorPrivateKey())
        {
            _state.Notify(Loc.T("No private signing key found on this PC.", "На этом ПК не найден приватный ключ подписи."), true);
            return;
        }

        var name = PluginsTab.PluginOutNameBox.Text.Trim();
        var version = PluginsTab.PluginOutVersionBox.Text.Trim();
        var author = PluginsTab.PluginOutAuthorBox.Text.Trim();
        var desc = PluginsTab.PluginOutDescBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(version) || string.IsNullOrWhiteSpace(desc))
        {
            _state.Notify(Loc.T("Please fill Name, Version and Description.", "Заполните название, версию и описание плагина."), true);
            return;
        }

        var mem = _state.Payload.Memory;
        var payload = new MtpPluginPayload
        {
            CustomTweaks = PluginsTab.PluginIncTweaksCheck.IsChecked == true ? [.. mem.CustomTweaks] : [],
            Mods = PluginsTab.PluginIncModsCheck.IsChecked == true ? [.. mem.Mods.Where(m => m.AuthorId != "mts-team")] : [],
            CustomProfiles = PluginsTab.PluginIncProfilesCheck.IsChecked == true ? [.. mem.CustomProfiles] : [],
            MiniApps = PluginsTab.PluginIncMiniAppsCheck.IsChecked == true ? [.. mem.MiniApps] : []
        };

        if (payload.CustomTweaks.Count == 0 && payload.Mods.Count == 0 && payload.CustomProfiles.Count == 0 && payload.MiniApps.Count == 0)
        {
            var confirmEmpty = MessageBox.Show(
                Loc.T("No custom tweaks/mods/profiles selected. Create a metadata/changelog release .mtp anyway?", "Не выбраны кастомные твики, моды или профили. Всё равно собрать тестовый .mtp пакет?"),
                "MyTweakerStudio", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (confirmEmpty != MessageBoxResult.Yes) return;
        }

        var saveDlg = new SaveFileDialog
        {
            Filter = "MyTweakerStudio Signed Plugin (*.mtp)|*.mtp",
            FileName = $"{name.ToLowerInvariant().Replace(' ', '_')}_v{version}.mtp"
        };
        if (saveDlg.ShowDialog() != true) return;

        try
        {
            var pkg = PluginSystemService.CreateSignedPackage(
                name, version, author, desc, payload, PluginsTab.PluginOutChangelogBox.Text.Trim());
            PluginSystemService.SavePackageToFile(saveDlg.FileName, pkg);
            var verify = PluginSystemService.VerifyFile(saveDlg.FileName);
            _state.Notify(Loc.T(
                $"Signed .mtp saved ({verify.Headline}).",
                $"Подписанный плагин .mtp сохранён ({verify.Headline})."));
        }
        catch (Exception ex)
        {
            _state.Notify(ex.Message, true);
        }
    }

    private string? PromptPassword(string title, string caption)
    {
        var win = new Window
        {
            Title = title,
            Width = 420,
            Height = 195,
            Owner = _hostWindow,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            Background = (System.Windows.Media.Brush)FindResource("BgBrush"),
            Foreground = (System.Windows.Media.Brush)FindResource("TextBrush")
        };
        var sp = new StackPanel { Margin = new Thickness(18) };
        sp.Children.Add(new TextBlock { Text = caption, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
        var pwd = new PasswordBox
        {
            Height = 34,
            Padding = new Thickness(10, 6, 10, 6),
            Background = (System.Windows.Media.Brush)FindResource("PanelBrush"),
            Foreground = (System.Windows.Media.Brush)FindResource("TextBrush")
        };
        sp.Children.Add(pwd);
        var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var cancel = new Button { Content = Loc.T("Cancel", "Отмена"), Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 0, 8, 0), Style = (Style)FindResource("GhostBtn") };
        var ok = new Button { Content = "OK", Padding = new Thickness(18, 7, 18, 7), Style = (Style)FindResource("PrimaryBtn") };
        cancel.Click += (_, _) => { win.DialogResult = false; win.Close(); };
        ok.Click += (_, _) => { win.DialogResult = true; win.Close(); };
        btns.Children.Add(cancel);
        btns.Children.Add(ok);
        sp.Children.Add(btns);
        win.Content = sp;
        return win.ShowDialog() == true ? pwd.Password : null;
    }

    private bool _loadingNotifUi;
    private string _selectedNotifPresetId = "liquid-glass";

    private void RefreshNotificationStylerPanel()
    {
        if (PluginsTab.NotifStylerStudioBorder == null) return;
        _loadingNotifUi = true;
        try
        {
            PluginsTab.NotifStylerTitleText.Text = Loc.T("Windows 11 Notification Center Styler", "Стилизация Центра уведомлений Windows 11");
            PluginsTab.NotifStylerSubText.Text = Loc.T(
                "One-click translucent Acrylic/Glass styling for Control Center & Notifications (ShellHost / ShellExperienceHost).",
                "Автоматическая настройка прозрачности, блюра и скругления Центра уведомлений (ShellHost / ShellExperienceHost) в 1 клик.");
            PluginsTab.NotifAutostartCheck.Content = Loc.T("Auto-start at Windows logon (tray)", "Автозапуск при входе в Windows (трей)");
            PluginsTab.NotifStylerLockedHint.Text = Loc.T(
                "Install the official \"Seiiertags Notification Styler\" plugin (.mtp 1.3.2+) to unlock 1-click presets & autostart.",
                "Для активации установите официальный плагин «Seiiertags Notification Styler» (.mtp 1.3.2+).");
            AppIcons.SetButtonContent(PluginsTab.NotifApplyBtn, "IconSpark", Loc.T("Apply to Notifications", "Применить к уведомлениям"), 13.5);
            AppIcons.SetButtonContent(PluginsTab.NotifDisableBtn, "IconBan", Loc.T("Disable Style", "Отключить стиль"), 13);

            bool unlocked = _state.Payload.Memory.Mods.Any(m => m.Id == NotificationStylerService.ModId)
                || NotificationStylerService.IsStylerEnabledInMemoryOrRegistry(_state.Payload.Memory);

            PluginsTab.NotifStylerLockedRow.Visibility = unlocked ? Visibility.Collapsed : Visibility.Visible;
            PluginsTab.NotifStylerControlsPanel.Visibility = unlocked ? Visibility.Visible : Visibility.Collapsed;
            PluginsTab.NotifAutostartCheck.IsChecked = StartupService.IsAutostartEnabled();
            PluginsTab.NotifAutostartCheck.IsEnabled = unlocked;

            var cfg = NotificationStylerService.LoadConfig();
            _selectedNotifPresetId = string.IsNullOrWhiteSpace(cfg.PresetId) ? "liquid-glass" : cfg.PresetId;
            PluginsTab.NotifOpacitySlider.Value = Math.Clamp(cfg.OpacityPercent, 15, 95);
            PluginsTab.NotifRadiusSlider.Value = Math.Clamp(cfg.CornerRadius, 0, 24);
            UpdateNotifSliderLabels();

            PluginsTab.NotifPresetButtonsPanel.Children.Clear();
            foreach (var preset in NotificationStylerService.Presets)
            {
                bool active = preset.Id == _selectedNotifPresetId;
                var btn = new Button
                {
                    Content = preset.Name,
                    ToolTip = preset.Description,
                    Style = (Style)FindResource("GhostBtn"),
                    Padding = new Thickness(11, 6, 11, 6),
                    Margin = new Thickness(0, 0, 8, 8)
                };
                btn.SetResourceReference(BackgroundProperty, active ? "AccentSoftBrush" : "BtnBgBrush");
                btn.SetResourceReference(ForegroundProperty, active ? "AccentBrush" : "TextBrush");
                btn.SetResourceReference(BorderBrushProperty, active ? "AccentBorderBrush" : "BtnBorderBrush");
                btn.Click += (_, _) =>
                {
                    _selectedNotifPresetId = preset.Id;
                    _loadingNotifUi = true;
                    PluginsTab.NotifOpacitySlider.Value = preset.DefaultOpacity;
                    PluginsTab.NotifRadiusSlider.Value = preset.DefaultRadius;
                    UpdateNotifSliderLabels();
                    _loadingNotifUi = false;
                    ApplyCurrentNotifPreset(forceReattach: true);
                };
                PluginsTab.NotifPresetButtonsPanel.Children.Add(btn);
            }

            PluginsTab.NotifStylerStatusText.Text = cfg.Enabled
                ? Loc.T($"Active preset: {_selectedNotifPresetId}", $"Активный пресет: {_selectedNotifPresetId}")
                : Loc.T("Styler is currently disabled.", "Стилизатор сейчас отключён.");
        }
        finally
        {
            _loadingNotifUi = false;
        }
    }

    private void UpdateNotifSliderLabels()
    {
        if (PluginsTab.NotifOpacityLabel == null || PluginsTab.NotifRadiusLabel == null) return;
        int op = (int)PluginsTab.NotifOpacitySlider.Value;
        int rad = (int)PluginsTab.NotifRadiusSlider.Value;
        PluginsTab.NotifOpacityLabel.Text = Loc.T($"Glass opacity: {op}%", $"Прозрачность стекла: {op}%");
        PluginsTab.NotifRadiusLabel.Text = Loc.T($"Corner radius: {rad} px", $"Скругление углов: {rad} px");
    }

    internal void OnNotifSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_loadingNotifUi) UpdateNotifSliderLabels();
    }

    internal void OnNotifAutostartChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingNotifUi) return;
        bool enable = PluginsTab.NotifAutostartCheck.IsChecked == true;
        var (ok, msg) = StartupService.SetWindowsAutostart(enable);
        _state.Notify(msg, !ok);
    }

    internal async void OnApplyNotifStylerClick(object sender, RoutedEventArgs e)
    {
        ApplyCurrentNotifPreset(forceReattach: true);
        await Task.CompletedTask;
    }

    private async void ApplyCurrentNotifPreset(bool forceReattach)
    {
        var preset = NotificationStylerService.Presets.FirstOrDefault(p => p.Id == _selectedNotifPresetId)
            ?? NotificationStylerService.Presets[0];
        var cfg = new NotificationStylerSettings
        {
            Enabled = true,
            PresetId = preset.Id,
            OpacityPercent = (int)PluginsTab.NotifOpacitySlider.Value,
            CornerRadius = (int)PluginsTab.NotifRadiusSlider.Value,
            BackdropType = preset.BackdropType,
            TintHex = preset.TintHex,
            AccentHex = preset.AccentHex,
            BorderHex = preset.BorderHex
        };

        var res = await Task.Run(() => NotificationStylerService.ApplyNow(cfg, forceReattach));
        var mod = _state.Payload.Memory.Mods.FirstOrDefault(m => m.Id == NotificationStylerService.ModId);
        if (mod != null && !mod.Enabled)
        {
            await Task.Run(() => CoreBridge.ToggleMod(_state.MemoryPath, mod.Id, true));
            await _state.ReloadAsync(_hostWindow);
        }
        RefreshNotificationStylerPanel();
        _state.Notify(res.Message, !res.Ok);
    }

    internal async void OnDisableNotifStylerClick(object sender, RoutedEventArgs e)
    {
        var cfg = NotificationStylerService.LoadConfig();
        cfg.Enabled = false;
        await Task.Run(() =>
        {
            NotificationStylerService.SaveConfig(cfg);
            NotificationStylerService.Detach();
        });
        var mod = _state.Payload.Memory.Mods.FirstOrDefault(m => m.Id == NotificationStylerService.ModId);
        if (mod != null && mod.Enabled)
        {
            await Task.Run(() => CoreBridge.ToggleMod(_state.MemoryPath, mod.Id, false));
            await _state.ReloadAsync(_hostWindow);
        }
        RefreshNotificationStylerPanel();
        _state.Notify(Loc.T("Notification Center Styler disabled.", "Стилизатор Центра уведомлений отключён."));
    }

    // ---- Expanded Templates (Tweaks, Mods, Plugins) + 1-Click Verified .mtp Store ----

    private bool _templatesBuilt;

    private void PopulateWorkshopTemplates()
    {
        if (_templatesBuilt || CreateTweakTab.CtTemplatesPanel == null) return;
        _templatesBuilt = true;

        // 8 Custom Tweak Starter Templates
        (string IconKey, string Label, string Name, string Cat, string Os, string Desc, string Hive, string Path, string ValName, string Type, string OnVal, string OffVal)[] tweakTemplates =
        [
            ("IconGamepad", "MPO Fix (NVIDIA/AMD)", "Отключить MPO видеодрайвера", "Performance", "All", "Устраняет микрофризы, чёрные экраны и скачки frame-time в играх и браузере.", "HKLM", @"SOFTWARE\Microsoft\Windows\Dwm", "OverlayTestMode", "DWORD", "5", "0"),
            ("IconBolt", "Win32Priority 0x26", "Игровой квант планировщика CPU (0x26)", "Performance", "All", "Короткие кванты с высоким приоритетом переднего плана для снижения input lag.", "HKLM", @"SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation", "DWORD", "38", "2"),
            ("IconMonitor", "Классическое меню Win11", "Классическое контекстное меню Windows 11", "Explorer", "Win11", "Возвращает полное меню ПКМ без пункта «Показать дополнительные параметры».", "HKCU", @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32", "", "SZ", "", ""),
            ("IconGauge", "Мгновенное меню", "Ускорение всплытия меню (MenuShowDelay = 20)", "Appearance", "All", "Убирает задержку открытия контекстных меню и подменю до 20 мс.", "HKCU", @"Control Panel\Desktop", "MenuShowDelay", "SZ", "20", "400"),
            ("IconSearch", "Убрать Bing из Пуск", "Отключить веб-поиск Bing в меню «Пуск»", "Privacy", "All", "Поиск открывается мгновенно только по локальным файлам и программам.", "HKCU", @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", "DWORD", "1", "0"),
            ("IconMemory", "USB без засыпания", "Запретить отключение USB для мыши/аудио", "Performance", "All", "Отключает USB Selective Suspend для 1000+ Hz мышек и USB-ЦАП.", "HKLM", @"SYSTEM\CurrentControlSet\Services\USB", "DisableSelectiveSuspend", "DWORD", "1", "0"),
            ("IconGlobe", "Кэш DNS без ошибок", "Не кэшировать сбои DNS (MaxNegativeCacheTtl = 0)", "Network", "All", "Ускоряет повторные подключения при кратковременном обрыве DNS.", "HKLM", @"SYSTEM\CurrentControlSet\Services\Dnscache\Parameters", "MaxNegativeCacheTtl", "DWORD", "0", "5"),
            ("IconFolder", "Компактный Проводник", "Включить компактный режим в Проводнике Win11", "Explorer", "Win11", "Уменьшает отступы между строками файлов и папок в Проводнике.", "HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "UseCompactMode", "DWORD", "1", "0")
        ];

        CreateTweakTab.CtTemplatesPanel.Children.Clear();
        foreach (var t in tweakTemplates)
        {
            var item = t;
            var b = new Button { Style = (Style)FindResource("GhostBtn"), Padding = new Thickness(10, 5, 10, 5), FontSize = 11, Margin = new Thickness(0, 0, 8, 6) };
            AppIcons.SetButtonContent(b, item.IconKey, item.Label, 12.5, 6);
            b.Click += (_, _) =>
            {
                CreateTweakTab.CtNameBox.Text = item.Name;
                CreateTweakTab.CtDescBox.Text = item.Desc;
                CreateTweakTab.CtHiveBox.SelectedIndex = item.Hive == "HKLM" ? 1 : 0;
                CreateTweakTab.CtPathBox.Text = item.Path;
                CreateTweakTab.CtValueNameBox.Text = item.ValName;
                CreateTweakTab.CtTypeBox.SelectedIndex = item.Type == "SZ" ? 1 : 0;
                CreateTweakTab.CtOnBox.Text = item.OnVal;
                CreateTweakTab.CtOffBox.Text = item.OffVal;
                for (int i = 0; i < CreateTweakTab.CtCategoryBox.Items.Count; i++)
                {
                    if ((CreateTweakTab.CtCategoryBox.Items[i] as ComboBoxItem)?.Tag?.ToString() == item.Cat)
                    {
                        CreateTweakTab.CtCategoryBox.SelectedIndex = i;
                        break;
                    }
                }
                for (int i = 0; i < CreateTweakTab.CtOsBox.Items.Count; i++)
                {
                    if ((CreateTweakTab.CtOsBox.Items[i] as ComboBoxItem)?.Tag?.ToString() == item.Os)
                    {
                        CreateTweakTab.CtOsBox.SelectedIndex = i;
                        break;
                    }
                }
                _state.Notify(Loc.T($"Template loaded: {item.Name}", $"Загружен шаблон: {item.Name}"));
            };
            CreateTweakTab.CtTemplatesPanel.Children.Add(b);
        }

        // 6 Mod Starter Templates (Windows Registry/PS, C++ Native Hooks, UI App Skins)
        CreateModTab.ModTemplatesPanel.Children.Clear();
        (string IconKey, string Label, string Mode, string Name, string Desc, string Include, string Hive, string Path, string Val, string OnV, string OffV, string ScriptOn, string ScriptOff, string CppCode, string Accent, string Title, string Badge)[] modTemplates =
        [
            ("IconTaskbar", "Панель задач слева (Win11)", "win", "Taskbar Align Left", "Перемещает кнопку «Пуск» и иконки панели задач к левому краю в Windows 11.", "", "HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAl", "0", "1", "", "", "", "", "", ""),
            ("IconGamepad", "Игровой скрипт + Flush DNS", "win", "Gaming Pre-Launch Cleaner", "Перед запуском игр очищает DNS-кэш и ставит максимальную схему питания.", "", "HKCU", @"Software\MyTweakerStudio\Mods\GameClean", "Enabled", "1", "0", "ipconfig /flushdns | Out-Null; powercfg /setactive 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c | Out-Null", "", "", "", "", ""),
            ("IconCode", "C++ Timer & Perf Logger", "cpp", "High-Res Kernel Probe Hook", "Демонстрационный C++ мод для перехвата и логирования системного времени в процессе.", "notepad.exe", "", "", "", "", "", "", "",
             DefaultCppModTemplate, "", "", ""),
            ("IconShield", "C++ No-Beep Silence Hook", "cpp", "Silence MessageBeep Hook", "Перехватывает вызовы MessageBeep в выбранных процессах, отключая системные писки.", "notepad.exe", "", "", "", "", "", "", "",
             "// ==WindhawkMod==\n// @id silence-beep\n// @name Silence MessageBeep Hook\n// @version 1.0.0\n// @include notepad.exe\n// ==/WindhawkMod==\n#define WTS_MOD_DEFINE_ENGINE_EXPORTS\n#include \"wts_mod_sdk.h\"\ntypedef BOOL (WINAPI *Beep_t)(UINT);\nstatic Beep_t origBeep = NULL;\nBOOL WINAPI HookBeep(UINT t){ Wh_Log(L\"Blocked MessageBeep(%u)\", t); return TRUE; }\nBOOL Wh_ModInit(void){ Wh_SetFunctionHook((void*)MessageBeep, (void*)HookBeep, (void**)&origBeep); return TRUE; }\nvoid Wh_ModAfterInit(void){}\nvoid Wh_ModSettingsChanged(void){}\nvoid Wh_ModBeforeUninit(void){}\nvoid Wh_ModUninit(void){}", "", "", ""),
            ("IconPalette", "UI Скин: Cyber Neon Cyan", "app", "Cyber Neon Cyan Skin", "Преображает интерфейс MyTweakerStudio: неоново-бирюзовый акцент и острые углы.", "", "", "", "", "", "", "", "", "", "#00F5D4", "Cyber Tweaker Edition", "CYBER NEON HUD"),
            ("IconSpark", "UI Скин: Crimson Velvet", "app", "Crimson Velvet Skin", "Красный киберспортивный скин интерфейса MyTweakerStudio со скруглением 16px.", "", "", "", "", "", "", "", "", "", "#FF4F79", "Pro Latency Studio", "LOW-LATENCY HUD")
        ];

        foreach (var m in modTemplates)
        {
            var item = m;
            var b = new Button { Style = (Style)FindResource("GhostBtn"), Padding = new Thickness(10, 5, 10, 5), FontSize = 11, Margin = new Thickness(0, 0, 8, 6) };
            AppIcons.SetButtonContent(b, item.IconKey, item.Label, 12.5, 6);
            b.Click += (_, _) =>
            {
                CreateModTab.ModNameBox.Text = item.Name;
                CreateModTab.ModDescBox.Text = item.Desc;
                CreateModTab.ModVersionBox.Text = "1.0.0";
                if (item.Mode == "win")
                {
                    CreateModTab.ModTypeWin.IsChecked = true;
                    CreateModTab.ModHiveBox.SelectedIndex = item.Hive == "HKLM" ? 1 : 0;
                    CreateModTab.ModRegPathBox.Text = item.Path;
                    CreateModTab.ModRegNameBox.Text = item.Val;
                    CreateModTab.ModRegOnBox.Text = item.OnV;
                    CreateModTab.ModRegOffBox.Text = item.OffV;
                    CreateModTab.ModScriptOnBox.Text = item.ScriptOn;
                    CreateModTab.ModScriptOffBox.Text = item.ScriptOff;
                }
                else if (item.Mode == "cpp")
                {
                    CreateModTab.ModTypeNative.IsChecked = true;
                    CreateModTab.NativeIncludeBox.Text = item.Include;
                    CreateModTab.NativeSourceBox.Text = item.CppCode;
                }
                else
                {
                    CreateModTab.ModTypeApp.IsChecked = true;
                    CreateModTab.AppModAccentBox.Text = item.Accent;
                    CreateModTab.AppModRadiusBox.Text = "16";
                    CreateModTab.AppModTitleBox.Text = item.Title;
                    CreateModTab.AppModBadgeBox.Text = item.Badge;
                }
                _state.Notify(Loc.T($"Mod template loaded: {item.Name}", $"Загружен шаблон мода: {item.Name}"));
            };
            CreateModTab.ModTemplatesPanel.Children.Add(b);
        }

        // 4 Plugin Builder Templates
        if (PluginsTab.PluginTemplatesPanel != null)
        {
            PluginsTab.PluginTemplatesPanel.Children.Clear();
            (string IconKey, string Label, string Name, string Ver, string Desc, string Log)[] pTemplates =
            [
                ("IconRocket", "Driver Boost Pack", "GPU & CPU Low-Latency Pack", "1.4.0", "Набор драйверных твиков для устранения микрофризов и снижения задержек ввода.", "• Отключение MPO, Win32PrioritySeparation 0x26, DistributeTimers"),
                ("IconSpark", "Glass Notifications", "Seiiertags Notification Center Styler", "1.4.0", "Автоматическая стилизация Центра уведомлений Windows 11 (Liquid Glass + автозапуск).", "• Пресет Liquid Glass и фоновый трей при входе в Windows"),
                ("IconPalette", "UI Theme Bundle", "Seiiertags Signature Theme Pack", "1.1.0", "Добавляет авторскую палитру и HUD-оформление прямо внутрь MyTweakerStudio.", "• Новая цветовая схема и скругление карточек"),
                ("IconLock", "Privacy Guard", "Telemetry & Bloat Shield Pack", "1.2.0", "Пакет твиков приватности: отключение телеметрии, рекламного ID и Bing-поиска.", "• Чистый профиль приватности без фонового шума Windows")
            ];
            foreach (var pt in pTemplates)
            {
                var item = pt;
                var b = new Button { Style = (Style)FindResource("GhostBtn"), Padding = new Thickness(10, 5, 10, 5), FontSize = 11, Margin = new Thickness(0, 0, 8, 6) };
                AppIcons.SetButtonContent(b, item.IconKey, item.Label, 12.5, 6);
                b.Click += (_, _) =>
                {
                    PluginsTab.PluginOutNameBox.Text = item.Name;
                    PluginsTab.PluginOutVersionBox.Text = item.Ver;
                    PluginsTab.PluginOutDescBox.Text = item.Desc;
                    PluginsTab.PluginOutChangelogBox.Text = item.Log;
                };
                PluginsTab.PluginTemplatesPanel.Children.Add(b);
            }
        }
    }

    private void BuildBuiltinPluginCards(bool animate = false)
    {
        if (PluginsTab.BuiltinPluginsPanel == null) return;
        PluginsTab.BuiltinPluginsPanel.Children.Clear();

        var modules = new (string Id, string IconKey, string Name, string Desc, Action InstallAction)[]
        {
            (
                NotificationStylerService.ModId,
                "IconSpark",
                "Windows 11 Notification Center Styler",
                "Жидкое стекло (Liquid Glass) и акрил для Центра уведомлений + тихий автозапуск в трее при каждом старте Windows.",
                () => InstallBuiltinSafeModule(
                    NotificationStylerService.ModId,
                    "Windows 11 Notification Center Styler",
                    "1.4.0",
                    "Автоматическая XAML/DWM стилизация Центра уведомлений Windows 11 (Liquid Glass) + автозапуск при старте ОС.",
                    new MtpPluginPayload
                    {
                        EnableAutostart = true,
                        NotificationStyler = new NotificationStylerSettings { Enabled = true, PresetId = "liquid-glass", OpacityPercent = 52, CornerRadius = 16, BackdropType = 3 },
                        Mods = [new WorkshopMod { Id = NotificationStylerService.ModId, Kind = "native_cpp", AuthorId = "seiiertags-official", AuthorName = "Seiiertags", Author = "Seiiertags", Name = "Windows 11 Notification Center Styler", Version = "1.4.0", Enabled = true, Description = "Стилизация Центра уведомлений Windows 11 в 1 клик.", IncludePatterns = ["ShellHost.exe", "ShellExperienceHost.exe"] }]
                    })
            ),
            (
                "builtin.driver.lowlatency",
                "IconRocket",
                "Driver GPU/CPU Anti-Stutter Boost",
                "Включает набор драйверных твиков против микрофризов (MPO Fix, Win32Priority 0x26, DistributeTimers, USB Poll, TdrDelay).",
                () => InstallBuiltinSafeModule(
                    "builtin.driver.lowlatency",
                    "Driver GPU/CPU Anti-Stutter Boost",
                    "1.4.0",
                    "Автоматически применяет драйверные твики GPU/CPU для минимального инпут-лага и убирает микрофризы.",
                    new MtpPluginPayload
                    {
                        EnableTweakIds = ["drv-gpu-mpo-off", "drv-win32-priority-sep", "drv-kernel-distribute-timers", "drv-usb-selective-suspend-off", "drv-mmcss-audio-priority"],
                        CustomProfiles = [new CustomProfile { Id = "prof.drv.boost", Name = "Драйверный Boost (GPU/CPU)", Description = "Встроенный профиль низких задержек", TweakIds = ["drv-gpu-mpo-off", "drv-win32-priority-sep", "drv-kernel-distribute-timers", "drv-gpu-tdr-delay", "drv-usb-selective-suspend-off", "drv-mmcss-audio-priority"] }]
                    })
            ),
            (
                "seiiertags.theme.midnight_rose",
                "IconPalette",
                "Midnight Rose Theme Pack",
                "Авторская тёмная тема «Midnight Rose» для MyTweakerStudio с неоново-розовыми акцентами (#FF4FA3).",
                () => InstallBuiltinSafeModule(
                    "seiiertags.theme.midnight_rose",
                    "Midnight Rose Theme Pack",
                    "1.4.0",
                    "Сливово-ночная авторская тема с розовым акцентом и обновлённым HUD.",
                    new MtpPluginPayload
                    {
                        Mods = [new WorkshopMod
                        {
                            Id = "seiiertags.theme.midnight_rose", Kind = "app_mod", AuthorId = "seiiertags-official", AuthorName = "Seiiertags", Author = "Seiiertags",
                            Name = "Midnight Rose Theme (Seiiertags)", Version = "1.4.0", Description = "Сливово-ночная тема с розовым акцентом.",
                            Enabled = true, AccentOverride = "#FF4FA3", ThemeOverride = "obsidian-violet", CornerRadiusOverride = 14,
                            HeroTitleOverride = "MyTweakerStudio • Midnight Rose", HeroBadgeOverride = "SEIIERTAGS EDITION • MIDNIGHT ROSE",
                            SettingsValues = new Dictionary<string, string> { ["bg_hex"] = "#130B18", ["side_hex"] = "#1A0E22", ["panel_hex"] = "#22132D", ["card_hex"] = "#291736", ["border_hex"] = "#4E2B66", ["text_hex"] = "#FDF2FA", ["muted_hex"] = "#C8A4C9", ["is_light"] = "false" }
                        }]
                    })
            ),
            (
                "builtin.privacy.guard",
                "IconShield",
                "Preset Guard + Telemetry Shield",
                "Включает постоянную защиту пресетов (твики больше не слетают после перезагрузки/обновлений) и профиль приватности.",
                () => InstallBuiltinSafeModule(
                    "builtin.privacy.guard",
                    "Preset Guard + Telemetry Shield",
                    "1.4.0",
                    "Активирует авто-защиту активных твиков и чистый профиль без телеметрии Windows.",
                    new MtpPluginPayload
                    {
                        EnableAutostart = true,
                        EnableTweakIds = ["telemetry-minimal", "advertising-id-off", "bing-start-search-off"],
                        CustomProfiles = [new CustomProfile { Id = "prof.privacy.shield", Name = "Приватность без телеметрии", Description = "Отключение телеметрии, рекламного ID и веб-поиска Bing.", TweakIds = ["telemetry-minimal", "advertising-id-off", "bing-start-search-off"] }]
                    })
            )
        };

        int idx = 0;
        foreach (var m in modules)
        {
            var mod = m;
            bool installed = _state.Payload.Memory.Mods.Any(x => x.Id == mod.Id)
                || _state.Payload.Memory.CustomProfiles.Any(x => mod.Id.StartsWith("builtin.") && x.Id.Contains(mod.Id.Split('.').Last(), StringComparison.OrdinalIgnoreCase));

            var card = new Border
            {
                Width = 310,
                Margin = new Thickness(0, 0, 10, 10),
                Padding = new Thickness(14, 12, 14, 12),
                BorderThickness = new Thickness(1)
            };
            card.SetResourceReference(Border.BackgroundProperty, "CardBrush");
            card.SetResourceReference(Border.BorderBrushProperty, installed ? "SuccessBrush" : "GlassBorderBrush");
            card.SetResourceReference(Border.CornerRadiusProperty, "SmallCornerRadius");

            var sp = new StackPanel();
            var titleGrid = new Grid();
            titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var iconBadge = new Border
            {
                Width = 26,
                Height = 26,
                Margin = new Thickness(0, 0, 8, 0),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                VerticalAlignment = VerticalAlignment.Center
            };
            iconBadge.SetResourceReference(Border.BackgroundProperty, installed ? "SuccessSoftBrush" : "AccentSoftBrush");
            iconBadge.SetResourceReference(Border.BorderBrushProperty, installed ? "SuccessBrush" : "AccentBorderBrush");
            var iconPath = AppIcons.Create(mod.IconKey, 13.5, installed ? "SuccessBrush" : "AccentBrush");
            iconPath.HorizontalAlignment = HorizontalAlignment.Center;
            iconPath.VerticalAlignment = VerticalAlignment.Center;
            iconBadge.Child = iconPath;
            titleGrid.Children.Add(iconBadge);

            var titleText = new TextBlock { Text = mod.Name, FontSize = 13, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(titleText, 1);
            titleGrid.Children.Add(titleText);
            sp.Children.Add(titleGrid);

            var desc = new TextBlock { Text = mod.Desc, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 10) };
            desc.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            sp.Children.Add(desc);

            var btn = new Button
            {
                Style = (Style)FindResource(installed ? "GhostBtn" : "PrimaryBtn"),
                Padding = new Thickness(10, 6, 10, 6),
                FontSize = 11.5
            };
            AppIcons.SetButtonContent(
                btn,
                installed ? "IconCheck" : "IconBolt",
                installed ? Loc.T("Re-install / Verify", "Установлен (Перепроверить)") : Loc.T("Install in 1 Click (Verified)", "Проверить и установить в 1 клик"),
                13,
                6);
            btn.Click += (_, _) => mod.InstallAction();
            sp.Children.Add(btn);
            card.Child = sp;
            Anim.AttachHoverLift(card, -2);
            if (animate) Anim.FadeSlideIn(card, 8, Math.Min(idx * 24, 120));
            idx++;
            PluginsTab.BuiltinPluginsPanel.Children.Add(card);
        }
    }

    private async void InstallBuiltinSafeModule(string id, string name, string ver, string desc, MtpPluginPayload payload)
    {
        var pkg = new MtpPluginPackage
        {
            Format = MtpPluginPackage.FormatVersion,
            Id = id,
            Name = name,
            Version = ver,
            Author = "Seiiertags",
            Description = desc,
            MinAppVersion = PluginSystemService.CurrentAppVersion,
            Payload = payload
        };
        var audit = PluginSystemService.AuditPackageSecurity(pkg, new MtpVerificationResult
        {
            Status = MtpSignatureStatus.OfficialAuthor,
            IsSignatureMathematicallyValid = true,
            IsOfficialAuthor = true,
            IsSafeToInstall = true,
            OfficialFingerprint = PluginSystemService.GetOfficialPublicKeyFingerprint(),
            SignerFingerprint = PluginSystemService.GetOfficialPublicKeyFingerprint(),
            Headline = Loc.T("Built-in Official Module (Pre-verified)", "Встроенный официальный модуль (проверен)")
        });

        var confirmMsg = Loc.T(
            $"Module: {name} v{ver}\nSecurity Pre-Check: [{audit.OverallBadge}]\n{string.Join("\n", audit.ChecklistItems)}\n\nInstall now?",
            $"Модуль: {name} v{ver}\nПроверка безопасности: [{audit.OverallBadge}]\n{string.Join("\n", audit.ChecklistItems)}\n\nУстановить в 1 клик?");
        if (MessageBox.Show(confirmMsg, Loc.T("1-Click Safe Plugin Install", "Безопасная установка модуля"), MessageBoxButton.YesNo, MessageBoxImage.Information) != MessageBoxResult.Yes)
            return;

        // Direct verified internal installation via CoreBridge/Services
        if (payload.NotificationStyler != null)
            _ = await Task.Run(() => NotificationStylerService.ApplyNow(payload.NotificationStyler, forceReattach: true));
        foreach (var mod in payload.Mods)
        {
            if (mod.Id == NotificationStylerService.ModId && NotificationStylerService.EnsureDllExtracted(out var sDll))
                mod.DllPath = sDll;
            await Task.Run(() => CoreBridge.SaveMod(_state.MemoryPath, mod));
        }
        foreach (var tw in payload.CustomTweaks)
            await Task.Run(() => CoreBridge.SaveCustomTweak(_state.MemoryPath, tw));
        foreach (var pr in payload.CustomProfiles)
            await Task.Run(() => CoreBridge.SaveCustomProfile(_state.MemoryPath, pr));
        if (payload.EnableTweakIds.Count > 0)
            await Task.Run(() => CoreBridge.ApplyBatch(_state.MemoryPath, payload.EnableTweakIds, true, name));
        if (payload.EnableAutostart)
        {
            _ = StartupService.SetWindowsAutostart(true);
            await Task.Run(() => CoreBridge.SetAutoReapply(_state.MemoryPath, true));
        }
        await _state.ReloadAsync(_hostWindow, forceTheme: true);
        _state.Notify(Loc.T($"Module \"{name}\" installed cleanly!", $"Модуль «{name}» успешно установлен!"));
    }

    private static Border Badge(string text, string bgKey, string fgKey)
    {
        var b = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(7, 2.5, 7, 2.5), Margin = new Thickness(0, 0, 6, 0) };
        b.SetResourceReference(Border.BackgroundProperty, bgKey);
        var tb = new TextBlock { Text = text, FontSize = 9.5, FontWeight = FontWeights.Bold };
        tb.SetResourceReference(TextBlock.ForegroundProperty, fgKey);
        b.Child = tb;
        return b;
    }
}
