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
        _state = state;
        _hostWindow = hostWindow;
        _state.StateUpdated += Render;
        Loc.LanguageChanged += Render;
        _state.MiniApps.StateChanged += _ => Dispatcher.BeginInvoke(RefreshMiniAppsAndConsole);
        Loaded += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(NativeSourceBox.Text))
                NativeSourceBox.Text = DefaultCppModTemplate;
            Render();
        };
    }

    private void OnWorkshopSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (Math.Abs(e.NewSize.Width - _availWidth) > 24)
        {
            _availWidth = e.NewSize.Width;
            BuildModsList();
            BuildCustomTweaksList();
            BuildMiniAppsList();
        }
    }

    private double GetCardWidth()
    {
        double avail = Math.Max(420, _availWidth - 28);
        return avail > 860 ? Math.Floor((avail - 28) / 2.0) : avail - 8;
    }

    private WorkshopMod? SelectedMod =>
        _selectedModId == null ? null : _state.Payload.Memory.Mods.FirstOrDefault(m => m.Id == _selectedModId);

    private void Render()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(Render); return; }
        WsTitleText.Text = Loc.T("ws_title");
        WsSubText.Text = Loc.T("ws_sub");
        WsUploadTopBtn.Content = Loc.T("ws_upload_btn");
        WsCreateTopBtn.Content = Loc.T("ws_create_btn");
        TabCatalogBtn.Content = Loc.T("ws_tab_catalog");
        TabPluginsBtn.Content = Loc.T("🔑 Plugins (.mtp)", "🔑 Плагины (.mtp)");
        TabUploadBtn.Content = Loc.T("ws_tab_upload");
        TabMiniAppsBtn.Content = Loc.T("ws_tab_miniapps");
        TabCreateTweakBtn.Content = Loc.T("ws_tab_tweak");
        TabCreateModBtn.Content = Loc.T("ws_tab_mod");
        TabAccountBtn.Content = Loc.T("ws_tab_account");

        UpdateTabButtons();
        UpdateSafeModeVisuals();
        BuildFilterChips();
        BuildModsList();
        BuildCustomTweaksList();
        BuildAccountsList();
        BuildMiniAppsList();
        RefreshPluginsTab();

        if (_selectedModId != null)
        {
            if (SelectedMod == null) CloseModDetail();
            else PopulateModDetail(SelectedMod);
        }
    }

    private void UpdateSafeModeVisuals()
    {
        SafeModeBtn.Content = _safeMode ? Loc.T("ws_safe_on") : Loc.T("ws_safe_off");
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
            btn.SetResourceReference(BackgroundProperty, act ? "AccentSoftBrush" : "PanelBrush");
            btn.SetResourceReference(ForegroundProperty, act ? "AccentBrush" : "TextBrush");
            btn.SetResourceReference(BorderBrushProperty, act ? "AccentBorderBrush" : "GlassBorderBrush");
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

    private void OnModKindChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || WinModFields == null || NativeModFields == null || AppModFields == null) return;
        WinModFields.Visibility = ModTypeWin.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        NativeModFields.Visibility = ModTypeNative.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        AppModFields.Visibility = ModTypeApp.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnInsertCppTemplate(object sender, RoutedEventArgs e) =>
        NativeSourceBox.Text = DefaultCppModTemplate;

    private void OnModSearchChanged(object sender, TextChangedEventArgs e) => BuildModsList();

    private void BuildFilterChips()
    {
        ModFilterChips.Children.Clear();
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
            btn.Click += (_, _) =>
            {
                _modFilter = key;
                BuildFilterChips();
                BuildModsList();
            };
            ModFilterChips.Children.Add(btn);
        }
    }

    private static bool IsNativeMod(WorkshopMod mod) =>
        mod.Kind == "native_mod" || !string.IsNullOrWhiteSpace(mod.DllPath) || !string.IsNullOrWhiteSpace(mod.SourceCode);

    private void BuildModsList()
    {
        ModsPanel.Children.Clear();
        var q = ModSearchBox?.Text.Trim() ?? "";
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
            ModsPanel.Children.Add(empty);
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
                    if (!string.IsNullOrWhiteSpace(mod.DllPath))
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
            if (i < 10) Anim.FadeSlideIn(card, 8, i * 14);
            i++;
            ModsPanel.Children.Add(card);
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
        else if (IsNativeMod(mod) && !enable && !string.IsNullOrWhiteSpace(mod.DllPath))
        {
            await Task.Run(() => WorkshopBridge.DetachNativeMod(mod.DllPath));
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
        CatalogListContainer.Visibility = Visibility.Collapsed;
        ModDetailPanel.Visibility = Visibility.Visible;
        PopulateModDetail(mod);
        SwitchDetailSubTab("details");
        Anim.FadeSlideIn(ModDetailPanel, 10);
    }

    private void CloseModDetail()
    {
        _selectedModId = null;
        ModDetailPanel.Visibility = Visibility.Collapsed;
        CatalogListContainer.Visibility = Visibility.Visible;
    }

    private void OnCloseModDetail(object sender, RoutedEventArgs e) => CloseModDetail();

    private void SwitchDetailSubTab(string sub)
    {
        _activeDetailSubTab = sub;
        DetailSubDetails.Visibility = sub == "details" ? Visibility.Visible : Visibility.Collapsed;
        DetailSubSettings.Visibility = sub == "settings" ? Visibility.Visible : Visibility.Collapsed;
        DetailSubSource.Visibility = sub == "source" ? Visibility.Visible : Visibility.Collapsed;
        DetailSubLogs.Visibility = sub == "logs" ? Visibility.Visible : Visibility.Collapsed;
        DetailSubAdvanced.Visibility = sub == "advanced" ? Visibility.Visible : Visibility.Collapsed;

        (Button Btn, string Key)[] tabs =
        [
            (SubTabDetailsBtn, "details"),
            (SubTabSettingsBtn, "settings"),
            (SubTabSourceBtn, "source"),
            (SubTabLogsBtn, "logs"),
            (SubTabAdvancedBtn, "advanced")
        ];
        foreach (var (btn, key) in tabs)
        {
            bool act = _activeDetailSubTab == key;
            btn.SetResourceReference(BackgroundProperty, act ? "AccentSoftBrush" : "PanelBrush");
            btn.SetResourceReference(ForegroundProperty, act ? "AccentBrush" : "TextBrush");
            btn.SetResourceReference(BorderBrushProperty, act ? "AccentBorderBrush" : "GlassBorderBrush");
        }
    }

    private void OnDetailSubTabDetails(object sender, RoutedEventArgs e) => SwitchDetailSubTab("details");
    private void OnDetailSubTabSettings(object sender, RoutedEventArgs e) => SwitchDetailSubTab("settings");
    private void OnDetailSubTabSource(object sender, RoutedEventArgs e) => SwitchDetailSubTab("source");
    private void OnDetailSubTabLogs(object sender, RoutedEventArgs e) { SwitchDetailSubTab("logs"); RefreshDetailLogs(); }
    private void OnDetailSubTabAdvanced(object sender, RoutedEventArgs e) { SwitchDetailSubTab("advanced"); PopulateProcessesCombo(); }

    private void PopulateModDetail(WorkshopMod mod)
    {
        bool isNative = IsNativeMod(mod);
        DetailTitleText.Text = mod.Name;
        DetailBadgeText.Text = isNative ? "NATIVE C++/DLL" : mod.Kind == "windows_mod" ? "WINDOWS MOD" : "APP MOD";
        DetailMetaText.Text = $"v{mod.Version} · Автор: {(string.IsNullOrWhiteSpace(mod.AuthorName) ? mod.Author : mod.AuthorName)} · ID: {mod.Id}";
        DetailToggleBtn.Content = mod.Enabled ? "Отключить мод" : "Включить мод";
        DetailCompileBtn.Visibility = (isNative && !string.IsNullOrWhiteSpace(mod.SourceCode)) ? Visibility.Visible : Visibility.Collapsed;

        DetailDescText.Text = mod.Description;
        DetailReadmeText.Text = string.IsNullOrWhiteSpace(mod.Readme) ? "Разработчик не добавил подробный README." : mod.Readme;
        DetailScopeText.Text = isNative
            ? $"DLL: {(string.IsNullOrWhiteSpace(mod.DllPath) ? "ещё не скомпилирована" : mod.DllPath)}\n@include: {(mod.IncludePatterns.Count == 0 ? "—" : string.Join(", ", mod.IncludePatterns))}\n@exclude: {(mod.ExcludePatterns.Count == 0 ? "—" : string.Join(", ", mod.ExcludePatterns))}"
            : mod.Kind == "windows_mod"
                ? $"Ключей реестра: {mod.Ops.Count} · Explorer restart: {(mod.RestartExplorer ? "Да" : "Нет")}"
                : $"UI Override: Accent={mod.AccentOverride}, Title={mod.HeroTitleOverride}, Radius={mod.CornerRadiusOverride?.ToString() ?? "по умолчанию"}";

        if (!string.IsNullOrWhiteSpace(mod.LastError))
        {
            DetailErrorText.Visibility = Visibility.Visible;
            DetailErrorText.Text = $"Последняя ошибка: {mod.LastError}";
        }
        else DetailErrorText.Visibility = Visibility.Collapsed;

        DetailSourceBox.Text = mod.SourceCode;
        DetailIncludeBox.Text = string.Join(Environment.NewLine, mod.IncludePatterns);
        DetailExcludeBox.Text = string.Join(Environment.NewLine, mod.ExcludePatterns);
        DetailDllPathBox.Text = mod.DllPath;
        DetailIgnoreFiltersCheck.IsChecked = mod.IgnoreFilterLists;

        BuildDetailYamlForm(mod);
    }

    private void BuildDetailYamlForm(WorkshopMod mod)
    {
        DetailSettingsFieldsPanel.Children.Clear();
        _yamlInputs.Clear();
        var fields = NativeModService.ParseYamlSettings(mod.SettingsYaml);
        if (fields.Count == 0)
        {
            var msg = new TextBlock { Text = "Этот мод не объявляет секцию // ==WindhawkModSettings== YAML.", FontSize = 12 };
            msg.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            DetailSettingsFieldsPanel.Children.Add(msg);
            DetailSaveSettingsBtn.Visibility = Visibility.Collapsed;
            return;
        }
        DetailSaveSettingsBtn.Visibility = Visibility.Visible;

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
            DetailSettingsFieldsPanel.Children.Add(row);
        }
    }

    private async void OnToggleSelectedMod(object sender, RoutedEventArgs e)
    {
        if (SelectedMod is { } mod) await ToggleModSmartAsync(mod, !mod.Enabled);
    }

    private void OnExportSelectedMod(object sender, RoutedEventArgs e)
    {
        if (SelectedMod is { } mod) ExportMod(mod);
    }

    private async void OnSaveDetailSettings(object sender, RoutedEventArgs e)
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

    private async void OnSaveDetailSource(object sender, RoutedEventArgs e)
    {
        if (SelectedMod is not { } mod) return;
        mod.SourceCode = DetailSourceBox.Text;
        var parsed = NativeModService.ParseWindhawkHeader(mod.SourceCode);
        if (!string.IsNullOrWhiteSpace(parsed.Readme)) mod.Readme = parsed.Readme;
        if (!string.IsNullOrWhiteSpace(parsed.SettingsYaml)) mod.SettingsYaml = parsed.SettingsYaml;
        var res = await Task.Run(() => CoreBridge.SaveMod(_state.MemoryPath, mod));
        await _state.ReloadAsync(_hostWindow);
        _state.Notify(res.Message, !res.Ok);
    }

    private async void OnCompileSelectedMod(object sender, RoutedEventArgs e)
    {
        if (SelectedMod is not { } mod) return;
        mod.SourceCode = DetailSourceBox.Text;
        DetailCompilerLogBox.Text = "Компиляция C++ через MSVC/MinGW...";
        var res = await Task.Run(() => NativeModService.CompileModSource(mod.Id, mod.SourceCode));
        DetailCompilerLogBox.Text = $"{res.Message}\n{res.CompilerLog}";
        if (res.Ok)
        {
            mod.DllPath = res.DllPath;
            mod.LastError = "";
            var val = await Task.Run(() => WorkshopBridge.ValidateModDll(res.DllPath));
            DetailCompilerLogBox.Text += $"\nPE-проверка: {val.Message} (Exports: {string.Join(", ", val.Exports)})";
            await Task.Run(() => CoreBridge.SaveMod(_state.MemoryPath, mod));
            await _state.ReloadAsync(_hostWindow);
        }
        _state.Notify(res.Message, !res.Ok);
    }

    private void OnRefreshDetailLogs(object sender, RoutedEventArgs e) => RefreshDetailLogs();

    private async void RefreshDetailLogs()
    {
        if (SelectedMod is not { } mod) return;
        var res = await Task.Run(() => WorkshopBridge.GetNativeModLogs(mod.Id, mod.DllPath));
        DetailActivePidsText.Text = res.ActivePids.Count == 0
            ? "Активные PID: нет"
            : $"Активные PID ({res.ActivePids.Count}): {string.Join(", ", res.ActivePids)}";
        DetailLogsBox.Text = res.Logs.Count == 0
            ? "Записей Wh_Log пока нет."
            : string.Join(Environment.NewLine, res.Logs.Select(l => l.Line));
    }

    private void OnBrowseDetailDll(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "Native DLL (*.dll)|*.dll" };
        if (dlg.ShowDialog() == true) DetailDllPathBox.Text = dlg.FileName;
    }

    private async void OnSaveDetailAdvanced(object sender, RoutedEventArgs e)
    {
        if (SelectedMod is not { } mod) return;
        mod.IncludePatterns = DetailIncludeBox.Text.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).ToList();
        mod.ExcludePatterns = DetailExcludeBox.Text.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).ToList();
        mod.DllPath = DetailDllPathBox.Text.Trim();
        mod.IgnoreFilterLists = DetailIgnoreFiltersCheck.IsChecked == true;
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

    private void OnRefreshProcessesCombo(object sender, RoutedEventArgs e) => PopulateProcessesCombo();

    private async void PopulateProcessesCombo()
    {
        var procs = await Task.Run(WorkshopBridge.ListProcesses);
        DetailProcessCombo.Items.Clear();
        foreach (var p in procs.Where(x => !x.IsProtected).OrderBy(x => x.Name).Take(80))
        {
            DetailProcessCombo.Items.Add(new ComboBoxItem { Content = $"{p.Name} (PID {p.Pid}, {p.Arch})", Tag = p.Pid });
        }
        if (DetailProcessCombo.Items.Count > 0) DetailProcessCombo.SelectedIndex = 0;
    }

    private async void OnAttachTargetPid(object sender, RoutedEventArgs e)
    {
        if (SelectedMod is not { } mod || string.IsNullOrWhiteSpace(mod.DllPath))
        {
            _state.Notify("Сначала укажите или скомпилируйте DLL мода", true);
            return;
        }
        if ((DetailProcessCombo.SelectedItem as ComboBoxItem)?.Tag is not uint pid) return;
        var res = await Task.Run(() => WorkshopBridge.AttachNativeMod(mod.Id, mod.DllPath, [], [], mod.SettingsValues, pid));
        _state.Notify(res.Message, !res.Ok);
    }

    private async void OnDetachTargetPid(object sender, RoutedEventArgs e)
    {
        if (SelectedMod is not { } mod || string.IsNullOrWhiteSpace(mod.DllPath)) return;
        if ((DetailProcessCombo.SelectedItem as ComboBoxItem)?.Tag is not uint pid) return;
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
            MiniAppConsoleBox.Text = logs.Count == 0 ? "(Нет вывода в stdout/stderr)" : string.Join(Environment.NewLine, logs);
            MiniAppConsoleBox.ScrollToEnd();
        }
    }

    private void BuildMiniAppsList()
    {
        if (MiniAppsListPanel == null) return;
        MiniAppsListPanel.Children.Clear();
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
            MiniAppsListPanel.Children.Add(empty);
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
                Content = running ? "■ Остановить" : "▶ Запустить",
                Style = (Style)FindResource(running ? "GhostBtn" : "PrimaryBtn"),
                Padding = new Thickness(10, 5, 10, 5),
                FontSize = 11,
                Margin = new Thickness(0, 0, 8, 0)
            };
            toggleBtn.Click += (_, _) =>
            {
                var r = running ? _state.MiniApps.Stop(app.Id) : _state.MiniApps.Start(app);
                _selectedMiniAppConsoleId = app.Id;
                MiniAppConsolePanel.Visibility = Visibility.Visible;
                MiniAppConsoleTitle.Text = $"Консоль: {app.Name}";
                RefreshMiniAppsAndConsole();
                _state.Notify(r.Message, !r.Ok);
            };
            actions.Children.Add(toggleBtn);

            var logBtn = new Button { Content = "📄 Логи", Style = (Style)FindResource("GhostBtn"), Padding = new Thickness(9, 5, 9, 5), FontSize = 11, Margin = new Thickness(0, 0, 8, 0) };
            logBtn.Click += (_, _) =>
            {
                _selectedMiniAppConsoleId = app.Id;
                MiniAppConsolePanel.Visibility = Visibility.Visible;
                MiniAppConsoleTitle.Text = $"Консоль: {app.Name}";
                RefreshMiniAppsAndConsole();
            };
            actions.Children.Add(logBtn);

            var delBtn = new Button { Content = "Удалить", Style = (Style)FindResource("GhostBtn"), Padding = new Thickness(9, 5, 9, 5), FontSize = 11 };
            delBtn.Click += async (_, _) =>
            {
                _state.MiniApps.Stop(app.Id);
                await Task.Run(() => WorkshopBridge.DeleteMiniApp(_state.MemoryPath, app.Id));
                if (_selectedMiniAppConsoleId == app.Id) MiniAppConsolePanel.Visibility = Visibility.Collapsed;
                await _state.ReloadAsync();
            };
            actions.Children.Add(delBtn);

            sp.Children.Add(top);
            sp.Children.Add(title);
            sp.Children.Add(pathTxt);
            sp.Children.Add(actions);
            card.Child = sp;
            Anim.AttachHoverLift(card);
            MiniAppsListPanel.Children.Add(card);
        }
    }

    private void OnBrowseMiniAppExe(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "Исполняемые и скрипты (*.exe;*.ps1;*.bat;*.cmd;*.py)|*.exe;*.ps1;*.bat;*.cmd;*.py|Все файлы (*.*)|*.*" };
        if (dlg.ShowDialog() == true)
        {
            MaExePathBox.Text = dlg.FileName;
            if (string.IsNullOrWhiteSpace(MaNameBox.Text))
                MaNameBox.Text = Path.GetFileNameWithoutExtension(dlg.FileName);
        }
    }

    private async void OnSaveMiniApp(object sender, RoutedEventArgs e)
    {
        var name = MaNameBox.Text.Trim();
        var exe = MaExePathBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(exe))
        {
            _state.Notify("Укажите название и путь к мини-приложению", true);
            return;
        }
        var cfg = new MiniAppConfig
        {
            Id = $"mini-{Guid.NewGuid().ToString("N")[..8]}",
            Name = name,
            Category = string.IsNullOrWhiteSpace(MaCategoryBox.Text) ? "Утилиты" : MaCategoryBox.Text.Trim(),
            Description = MaDescBox.Text.Trim(),
            ExecutablePath = exe,
            Arguments = MaArgsBox.Text.Trim(),
            WorkingDirectory = Path.GetDirectoryName(exe) ?? "",
            RunAsAdmin = MaAdminCheck.IsChecked == true,
            CreatedAt = (ulong)DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        };
        var res = await Task.Run(() => WorkshopBridge.SaveMiniApp(_state.MemoryPath, cfg));
        await _state.ReloadAsync();
        _state.Notify(res.Message, !res.Ok);
        if (res.Ok)
        {
            MaNameBox.Clear();
            MaExePathBox.Clear();
            MaArgsBox.Clear();
            MaDescBox.Clear();
        }
    }

    private void OnRefreshMiniAppConsole(object sender, RoutedEventArgs e) => RefreshMiniAppsAndConsole();
    private void OnCloseMiniAppConsole(object sender, RoutedEventArgs e)
    {
        _selectedMiniAppConsoleId = null;
        MiniAppConsolePanel.Visibility = Visibility.Collapsed;
    }

    // ---- Existing Custom Tweaks & Accounts & Import/Export ----
    private void BuildCustomTweaksList()
    {
        CustomTweaksPanel.Children.Clear();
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
            CustomTweaksPanel.Children.Add(empty);
            return;
        }

        foreach (var ct in list)
        {
            var card = new Border { Width = cw, Margin = new Thickness(0, 0, 12, 12), Padding = new Thickness(15), BorderThickness = new Thickness(1) };
            card.SetResourceReference(Border.BackgroundProperty, "CardBrush");
            card.SetResourceReference(Border.BorderBrushProperty, ct.State == 1 ? "AccentBorderBrush" : "GlassBorderBrush");
            card.SetResourceReference(Border.CornerRadiusProperty, "GlobalCornerRadius");

            var sp = new StackPanel();
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var toggle = new AnimatedToggleSwitch { IsChecked = ct.State == 1 };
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
            CustomTweaksPanel.Children.Add(card);
        }
    }

    private void BuildAccountsList()
    {
        AccountsListPanel.Children.Clear();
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
            AccountsListPanel.Children.Add(card);
        }
    }

    private async void OnCreateCustomTweak(object sender, RoutedEventArgs e)
    {
        var name = CtNameBox.Text.Trim();
        var path = CtPathBox.Text.Trim();
        var valName = CtValueNameBox.Text.Trim();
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
            Description = CtDescBox.Text.Trim(),
            Category = (CtCategoryBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Performance",
            Os = (CtOsBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "All",
            Ops =
            [
                new CustomRegistryOp
                {
                    Hive = (CtHiveBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "HKCU",
                    Path = path,
                    ValueName = valName,
                    ValueType = (CtTypeBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "DWORD",
                    OnValue = CtOnBox.Text.Trim(),
                    OffValue = CtOffBox.Text.Trim()
                }
            ]
        };

        var res = await Task.Run(() => CoreBridge.SaveCustomTweak(_state.MemoryPath, item));
        await _state.ReloadAsync();
        _state.Notify(res.Message, !res.Ok);
        if (res.Ok) SwitchTab("catalog");
    }

    private void OnBrowseCreateDll(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "Native DLL (*.dll)|*.dll" };
        if (dlg.ShowDialog() == true) NativeDllBox.Text = dlg.FileName;
    }

    private async void OnCreateMod(object sender, RoutedEventArgs e)
    {
        var name = ModNameBox.Text.Trim();
        bool isNative = ModTypeNative.IsChecked == true;
        bool isWin = ModTypeWin.IsChecked == true;

        var source = isNative ? NativeSourceBox.Text : "";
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
            Version = !string.IsNullOrWhiteSpace(ModVersionBox.Text) ? ModVersionBox.Text.Trim() : (string.IsNullOrWhiteSpace(parsed.Version) ? "1.0.0" : parsed.Version),
            Description = !string.IsNullOrWhiteSpace(ModDescBox.Text) ? ModDescBox.Text.Trim() : parsed.Description,
            RestartExplorer = isWin && ModRestartExplorerCheck.IsChecked == true
        };

        if (isNative)
        {
            mod.SourceCode = source;
            mod.Readme = parsed.Readme;
            mod.SettingsYaml = parsed.SettingsYaml;
            mod.IncludePatterns = NativeIncludeBox.Text.Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim()).ToList();
            if (mod.IncludePatterns.Count == 0 && parsed.Includes.Count > 0)
                mod.IncludePatterns = parsed.Includes;
            mod.ExcludePatterns = parsed.Excludes;

            if (!string.IsNullOrWhiteSpace(NativeDllBox.Text))
            {
                mod.DllPath = NativeDllBox.Text.Trim();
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
            if (!string.IsNullOrWhiteSpace(ModRegPathBox.Text))
            {
                mod.Ops.Add(new CustomRegistryOp
                {
                    Hive = (ModHiveBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "HKCU",
                    Path = ModRegPathBox.Text.Trim(),
                    ValueName = ModRegNameBox.Text.Trim(),
                    ValueType = int.TryParse(ModRegOnBox.Text.Trim(), out _) ? "DWORD" : "SZ",
                    OnValue = ModRegOnBox.Text.Trim(),
                    OffValue = ModRegOffBox.Text.Trim()
                });
            }
            mod.ScriptOn = ModScriptOnBox.Text;
            mod.ScriptOff = ModScriptOffBox.Text;
        }
        else
        {
            mod.AccentOverride = AppModAccentBox.Text.Trim();
            mod.HeroTitleOverride = AppModTitleBox.Text.Trim();
            mod.HeroBadgeOverride = AppModBadgeBox.Text.Trim();
            if (uint.TryParse(AppModRadiusBox.Text.Trim(), out var r))
                mod.CornerRadiusOverride = Math.Clamp(r, 0u, 20u);
        }

        var res = await Task.Run(() => CoreBridge.SaveMod(_state.MemoryPath, mod));
        await _state.ReloadAsync(_hostWindow);
        _state.Notify(res.Message, !res.Ok);
        if (res.Ok) SwitchTab("catalog");
    }

    private async void OnCreateOrLoginAccount(object sender, RoutedEventArgs e)
    {
        var username = AccNameBox.Text.Trim();
        if (username.Length < 2)
        {
            _state.Notify("Никнейм должен содержать минимум 2 символа", true);
            return;
        }

        var hash = AppState.HashPassword(AccPassBox.Password);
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
            Bio = AccBioBox.Text.Trim(),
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

    private async void OnUploadPickFile(object sender, RoutedEventArgs e)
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
        UploadFilePathBox.Text = path;
        UploadConsentCheck.IsChecked = false;
        UploadMetadataSection.Visibility = Visibility.Visible;

        var sec = await Task.Run(() => WorkshopBridge.InspectPackageSecurity(path));
        _pendingSecurityReport = sec;

        string sigStr = sec.IsSigned
            ? (sec.IsSignatureValid ? $"Signed: {sec.SignerSubject}" : $"Untrusted Cert: {sec.SignerSubject}")
            : (Loc.IsEnglish ? "Not digitally signed" : "Цифровая подпись отсутствует");
        UploadSecurityBadgeText.Text = sec.RiskBadge;
        string bgKey = sec.IsSignatureValid ? "SuccessSoftBrush" : (sec.IsSigned ? "DangerSoftBrush" : "WarningSoftBrush");
        string fgKey = sec.IsSignatureValid ? "SuccessBrush" : (sec.IsSigned ? "DangerBrush" : "WarningBrush");
        UploadSecurityBadgeBorder.SetResourceReference(Border.BackgroundProperty, bgKey);
        UploadSecurityBadgeText.SetResourceReference(TextBlock.ForegroundProperty, fgKey);
        UploadSecurityDetailsText.Text =
            $"File: {sec.FileKind} ({Math.Max(1, sec.SizeBytes / 1024.0):F1} KB)\n" +
            $"Signature: {sigStr}\n" +
            $"SHA-256: {sec.Sha256}";

        // Prompt user with sensible pre-filled defaults for Name, Version, Description
        UploadNameBox.Text = Path.GetFileNameWithoutExtension(path);
        UploadVersionBox.Text = "1.0.0";
        UploadDescBox.Text = "";
        UploadExtraBox.Text = "";

        if (ext is ".exe" or ".ps1" or ".bat" or ".cmd" or ".py")
        {
            UploadKindMini.IsChecked = true;
            UploadDescBox.Text = Loc.IsEnglish ? $"Local mini-app ({sec.FileKind})" : $"Локальное мини-приложение ({sec.FileKind})";
        }
        else if (ext == ".cpp")
        {
            UploadKindMod.IsChecked = true;
            var src = await File.ReadAllTextAsync(path);
            var parsed = NativeModService.ParseWindhawkHeader(src);
            if (!string.IsNullOrWhiteSpace(parsed.Name)) UploadNameBox.Text = parsed.Name;
            if (!string.IsNullOrWhiteSpace(parsed.Version)) UploadVersionBox.Text = parsed.Version;
            if (!string.IsNullOrWhiteSpace(parsed.Description)) UploadDescBox.Text = parsed.Description;
            UploadExtraBox.Text = string.Join(", ", parsed.Includes);
        }
        else if (ext == ".dll")
        {
            UploadKindMod.IsChecked = true;
            var val = await Task.Run(() => WorkshopBridge.ValidateModDll(path));
            UploadDescBox.Text = val.Ok
                ? $"Native x64 hook DLL ({val.Message})"
                : $"Warning: {val.Message}";
        }
        else if (ext == ".mtsmod")
        {
            UploadKindMod.IsChecked = true;
            try
            {
                var json = await File.ReadAllTextAsync(path);
                var parsed = JsonSerializer.Deserialize<WorkshopMod>(json);
                if (parsed != null)
                {
                    if (!string.IsNullOrWhiteSpace(parsed.Name)) UploadNameBox.Text = parsed.Name;
                    if (!string.IsNullOrWhiteSpace(parsed.Version)) UploadVersionBox.Text = parsed.Version;
                    UploadDescBox.Text = parsed.Description;
                    UploadExtraBox.Text = string.Join(", ", parsed.IncludePatterns);
                }
            }
            catch { }
        }
        else if (ext == ".reg")
        {
            UploadKindTweak.IsChecked = true;
            UploadDescBox.Text = Loc.IsEnglish ? "Imported Windows registry tweak (.reg)" : "Импортированный твик реестра (.reg)";
        }

        UploadNameBox.Focus();
    }

    private async void OnUploadConfirmSave(object sender, RoutedEventArgs e)
    {
        var path = UploadFilePathBox.Text.Trim();
        var name = UploadNameBox.Text.Trim();
        var version = string.IsNullOrWhiteSpace(UploadVersionBox.Text) ? "1.0.0" : UploadVersionBox.Text.Trim();
        var desc = UploadDescBox.Text.Trim();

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
        if (UploadConsentCheck.IsChecked != true)
        {
            _state.Notify(Loc.IsEnglish ? "Please confirm the safety consent checkbox" : "Подтвердите согласие с проверкой безопасности", true);
            return;
        }
        if (!await _state.EnsureSafetyConsentAsync(Window.GetWindow(this))) return;

        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (UploadKindMini.IsChecked == true)
        {
            var cfg = new MiniAppConfig
            {
                Id = $"mini-{Guid.NewGuid().ToString("N")[..8]}",
                Name = $"{name} (v{version})",
                Description = string.IsNullOrWhiteSpace(desc) ? $"SHA-256: {_pendingSecurityReport?.Sha256[..12]}" : desc,
                ExecutablePath = path,
                Arguments = UploadExtraBox.Text.Trim(),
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

        if (UploadKindTweak.IsChecked == true && ext == ".reg")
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
                IncludePatterns = UploadExtraBox.Text.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).ToList()
            };
        }
        else if (ext == ".cpp")
        {
            var src = await File.ReadAllTextAsync(path);
            var parsed = NativeModService.ParseWindhawkHeader(src);
            var includes = UploadExtraBox.Text.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).ToList();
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
        if (PluginsTabTitleText == null) return;

        PluginsTabTitleText.Text = Loc.T("Plugins & Official Updates (.mtp)", "Плагины и обновления (.mtp)");
        PluginsTabSubText.Text = Loc.T(
            "Install verified .mtp plugins and theme/bugfix updates for MyTweakerStudio. Official releases are verified via the embedded Seiiertags public key.",
            "Устанавливайте проверенные плагины, темы и исправления .mtp для MyTweakerStudio. Официальные выпуски автоматически сверяются с ключом Seiiertags.");
        PluginsOpenFileBtn.Content = Loc.T("📦 Open & Install .mtp...", "📦 Открыть и установить .mtp...");
        PluginBindAssocBtn.Content = Loc.T("🔗 Associate .mtp in Windows", "🔗 Привязать .mtp к Windows");
        PluginExportKeyBtn.Content = Loc.T("📤 Export .mtkey", "📤 Экспорт .mtkey");
        PluginImportKeyBtn.Content = Loc.T("📥 Import .mtkey", "📥 Импорт .mtkey");
        PluginGenKeyBtn.Content = Loc.T("⚙ Generate Key", "⚙ Создать ключ");
        PluginBuilderHeadingText.Text = Loc.T("Build & Sign Official .mtp Package", "Сборка и цифровая подпись пакета .mtp");
        PluginNameLabel.Text = Loc.T("Plugin / Update Name *", "Название плагина / обновления *");
        PluginVerLabel.Text = Loc.T("Version *", "Версия *");
        PluginAuthorLabel.Text = Loc.T("Author *", "Автор *");
        PluginDescLabel.Text = Loc.T("Description *", "Описание плагина *");
        PluginChangelogLabel.Text = Loc.T("Changelog / Fixes", "Список изменений (Changelog)");
        PluginIncludeLabel.Text = Loc.T("Select items from your memory.mts to include:", "Какие элементы из вашей memory.mts упаковать в плагин:");
        PluginBuildSignBtn.Content = Loc.T("✍ Sign & Save .mtp", "✍ Подписать и сохранить .mtp");
        PluginSignHintText.Text = Loc.T(
            "Private key is unlocked in memory via Windows DPAPI only on this PC and is never embedded in MyTweakerStudio.",
            "Приватный ключ расшифровывается в памяти через Windows DPAPI только на вашем ПК и никогда не встраивается в MyTweakerStudio.");

        var officialFp = PluginSystemService.GetOfficialPublicKeyFingerprint();
        bool hasPriv = PluginSystemService.HasLocalAuthorPrivateKey();
        bool matchesOfficial = PluginSystemService.LocalKeyMatchesOfficial();
        var localFp = PluginSystemService.ComputePublicKeyFingerprint(PluginSystemService.GetLocalPublicKeyBase64());

        // Strict release protection: hide signing, key export/import, and key generation UI on all end-user machines!
        PluginGenKeyBtn.Visibility = Visibility.Collapsed;
        PluginImportKeyBtn.Visibility = Visibility.Collapsed;
        PluginExportKeyBtn.Visibility = (hasPriv && matchesOfficial) ? Visibility.Visible : Visibility.Collapsed;
        PluginAuthorStudioPanel.Visibility = (hasPriv && matchesOfficial) ? Visibility.Visible : Visibility.Collapsed;

        if (hasPriv && matchesOfficial)
        {
            PluginKeyHeadlineText.Text = Loc.T(
                $"✓ Official Author Studio Active (Seiiertags) — {localFp}",
                $"✓ Режим официального автора активен (Seiiertags) — {localFp}");
            PluginKeyHeadlineText.SetResourceReference(TextBlock.ForegroundProperty, "SuccessBrush");
            PluginKeyDetailText.Text = Loc.T(
                $"Your PC holds the DPAPI-protected private key matching the embedded app key ({officialFp}).",
                $"На этом ПК найден ваш DPAPI-приватный ключ, совпадающий со встроенным публичным ({officialFp}).");
            PluginBuildSignBtn.IsEnabled = true;
        }
        else
        {
            PluginKeyHeadlineText.Text = Loc.T(
                $"✓ Official Signature Verification Enabled — {officialFp}",
                $"✓ Проверка официальной подписи активна — {officialFp}");
            PluginKeyHeadlineText.SetResourceReference(TextBlock.ForegroundProperty, "SuccessBrush");
            PluginKeyDetailText.Text = Loc.T(
                $"Official .mtp plugins and updates from Seiiertags are verified against the embedded public key ({officialFp}).",
                $"Официальные плагины и обновления .mtp от Seiiertags проверяются встроенным публичным ключом ({officialFp}).");
            PluginBuildSignBtn.IsEnabled = false;
        }

        PluginExportKeyBtn.IsEnabled = hasPriv && matchesOfficial;
        bool assocOk = PluginSystemService.IsMtpFileAssociationRegistered();
        PluginAssocStatusText.Text = assocOk
            ? Loc.T("Windows association (.mtp): ✓ Registered (double-click opens Plugin Installer)", "Ассоциация в Windows (.mtp): ✓ Активна (двойной клик запускает установщик)")
            : Loc.T("Windows association (.mtp): Not registered yet", "Ассоциация в Windows (.mtp): Пока не привязана");

        RefreshNotificationStylerPanel();

        var mem = _state.Payload.Memory;
        int customTweaks = mem.CustomTweaks.Count;
        int userMods = mem.Mods.Count(m => m.AuthorId != "mts-team");
        int profiles = mem.CustomProfiles.Count;
        int apps = mem.MiniApps.Count;

        PluginIncTweaksCheck.Content = Loc.T($"Custom tweaks ({customTweaks})", $"Кастомные твики ({customTweaks})");
        PluginIncModsCheck.Content = Loc.T($"User mods ({userMods})", $"Пользовательские моды ({userMods})");
        PluginIncProfilesCheck.Content = Loc.T($"Automation profiles ({profiles})", $"Профили автоматизации ({profiles})");
        PluginIncMiniAppsCheck.Content = Loc.T($"Mini-Apps ({apps})", $"Мини-приложения ({apps})");

        if (_state.ActiveAccount != null && PluginOutAuthorBox.Text == "MyTweakerStudio Author")
        {
            PluginOutAuthorBox.Text = _state.ActiveAccount.Username;
        }
    }

    private void OnOpenMtpFileClick(object sender, RoutedEventArgs e)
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

    private void OnRegisterMtpAssocClick(object sender, RoutedEventArgs e)
    {
        bool ok = PluginSystemService.RegisterMtpFileAssociation();
        RefreshPluginsTab();
        _state.Notify(
            ok ? Loc.T("Windows .mtp file association registered.", "Ассоциация .mtp в Windows успешно настроена.")
               : Loc.T("Could not register .mtp file association.", "Не удалось привязать расширение .mtp."),
            !ok);
    }

    private void OnGenerateDevKeyClick(object sender, RoutedEventArgs e)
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

    private void OnExportAuthorKeyClick(object sender, RoutedEventArgs e)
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

    private void OnImportAuthorKeyClick(object sender, RoutedEventArgs e)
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

    private void OnBuildSignedMtpClick(object sender, RoutedEventArgs e)
    {
        if (!PluginSystemService.HasLocalAuthorPrivateKey())
        {
            _state.Notify(Loc.T("No private signing key found on this PC.", "На этом ПК не найден приватный ключ подписи."), true);
            return;
        }

        var name = PluginOutNameBox.Text.Trim();
        var version = PluginOutVersionBox.Text.Trim();
        var author = PluginOutAuthorBox.Text.Trim();
        var desc = PluginOutDescBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(version) || string.IsNullOrWhiteSpace(desc))
        {
            _state.Notify(Loc.T("Please fill Name, Version and Description.", "Заполните название, версию и описание плагина."), true);
            return;
        }

        var mem = _state.Payload.Memory;
        var payload = new MtpPluginPayload
        {
            CustomTweaks = PluginIncTweaksCheck.IsChecked == true ? [.. mem.CustomTweaks] : [],
            Mods = PluginIncModsCheck.IsChecked == true ? [.. mem.Mods.Where(m => m.AuthorId != "mts-team")] : [],
            CustomProfiles = PluginIncProfilesCheck.IsChecked == true ? [.. mem.CustomProfiles] : [],
            MiniApps = PluginIncMiniAppsCheck.IsChecked == true ? [.. mem.MiniApps] : []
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
                name, version, author, desc, payload, PluginOutChangelogBox.Text.Trim());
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
            Background = (System.Windows.Media.Brush)FindResource("BgBrush")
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
        if (NotifStylerStudioBorder == null) return;
        _loadingNotifUi = true;
        try
        {
            NotifStylerTitleText.Text = Loc.T("✨ Windows 11 Notification Center Styler", "✨ Стилизация Центра уведомлений Windows 11");
            NotifStylerSubText.Text = Loc.T(
                "One-click translucent Acrylic/Glass styling for Control Center & Notifications (ShellHost / ShellExperienceHost).",
                "Автоматическая настройка прозрачности, блюра и скругления Центра уведомлений (ShellHost / ShellExperienceHost) в 1 клик.");
            NotifAutostartCheck.Content = Loc.T("Auto-start at Windows logon (tray)", "Автозапуск при входе в Windows (трей)");
            NotifStylerLockedHint.Text = Loc.T(
                "🔒 Install the official \"Seiiertags Notification Styler\" plugin (.mtp 1.3.2+) to unlock 1-click presets & autostart.",
                "🔒 Для активации установите официальный плагин «Seiiertags Notification Styler» (.mtp 1.3.2+).");
            NotifApplyBtn.Content = Loc.T("✨ Apply to Notifications", "✨ Применить к уведомлениям");
            NotifDisableBtn.Content = Loc.T("Disable Style", "Отключить стиль");

            bool unlocked = _state.Payload.Memory.Mods.Any(m => m.Id == NotificationStylerService.ModId)
                || NotificationStylerService.IsStylerEnabledInMemoryOrRegistry(_state.Payload.Memory);

            NotifStylerLockedHint.Visibility = unlocked ? Visibility.Collapsed : Visibility.Visible;
            NotifStylerControlsPanel.Visibility = unlocked ? Visibility.Visible : Visibility.Collapsed;
            NotifAutostartCheck.IsChecked = StartupService.IsAutostartEnabled();
            NotifAutostartCheck.IsEnabled = unlocked;

            var cfg = NotificationStylerService.LoadConfig();
            _selectedNotifPresetId = string.IsNullOrWhiteSpace(cfg.PresetId) ? "liquid-glass" : cfg.PresetId;
            NotifOpacitySlider.Value = Math.Clamp(cfg.OpacityPercent, 15, 95);
            NotifRadiusSlider.Value = Math.Clamp(cfg.CornerRadius, 0, 24);
            UpdateNotifSliderLabels();

            NotifPresetButtonsPanel.Children.Clear();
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
                btn.SetResourceReference(BackgroundProperty, active ? "AccentSoftBrush" : "CardBrush");
                btn.SetResourceReference(ForegroundProperty, active ? "AccentBrush" : "TextBrush");
                btn.SetResourceReference(BorderBrushProperty, active ? "AccentBorderBrush" : "GlassBorderBrush");
                btn.Click += (_, _) =>
                {
                    _selectedNotifPresetId = preset.Id;
                    _loadingNotifUi = true;
                    NotifOpacitySlider.Value = preset.DefaultOpacity;
                    NotifRadiusSlider.Value = preset.DefaultRadius;
                    UpdateNotifSliderLabels();
                    _loadingNotifUi = false;
                    ApplyCurrentNotifPreset(forceReattach: true);
                };
                NotifPresetButtonsPanel.Children.Add(btn);
            }

            NotifStylerStatusText.Text = cfg.Enabled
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
        if (NotifOpacityLabel == null || NotifRadiusLabel == null) return;
        int op = (int)NotifOpacitySlider.Value;
        int rad = (int)NotifRadiusSlider.Value;
        NotifOpacityLabel.Text = Loc.T($"Glass opacity: {op}%", $"Прозрачность стекла: {op}%");
        NotifRadiusLabel.Text = Loc.T($"Corner radius: {rad} px", $"Скругление углов: {rad} px");
    }

    private void OnNotifSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_loadingNotifUi) UpdateNotifSliderLabels();
    }

    private void OnNotifAutostartChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingNotifUi) return;
        bool enable = NotifAutostartCheck.IsChecked == true;
        var (ok, msg) = StartupService.SetWindowsAutostart(enable);
        _state.Notify(msg, !ok);
    }

    private async void OnApplyNotifStylerClick(object sender, RoutedEventArgs e)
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
            OpacityPercent = (int)NotifOpacitySlider.Value,
            CornerRadius = (int)NotifRadiusSlider.Value,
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

    private async void OnDisableNotifStylerClick(object sender, RoutedEventArgs e)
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
