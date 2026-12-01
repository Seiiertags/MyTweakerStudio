using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WinTweakStudio.Models;
using WinTweakStudio.Services;
using WinTweakStudio.Themes;

namespace WinTweakStudio.Views;

public partial class CustomizationView : UserControl
{
    private readonly AppState _state;
    private readonly Window _hostWindow;
    private bool _binding;
    private CancellationTokenSource? _sliderDebounce;

    private static readonly string[] SwatchColors =
    [
        "#A58BFF", "#38BDF8", "#34D399", "#FB7185", "#FBBF24", "#818CF8", "#2DD4BF", "#F97316"
    ];

    public CustomizationView(AppState state, Window hostWindow)
    {
        InitializeComponent();
        _state = state;
        _hostWindow = hostWindow;
        _state.StateUpdated += () => Dispatcher.Invoke(SyncFromState);
        Loc.LanguageChanged += () => Dispatcher.Invoke(SyncFromState);
        Loaded += (_, _) => SyncFromState();
    }

    private AppCustomization Current => _state.Payload.Memory.Customization;

    private void SyncFromState()
    {
        _binding = true;
        var c = Current;
        HexInput.Text = c.AccentHex;
        OpacitySlider.Value = c.CardOpacity;
        OpacityLbl.Text = $"{c.CardOpacity}%";
        RadiusSlider.Value = c.CornerRadius;
        RadiusLbl.Text = $"{c.CornerRadius} px";

        BgMica.IsChecked = c.Backdrop == "mica";
        BgAcrylic.IsChecked = c.Backdrop == "acrylic";
        BgSolid.IsChecked = c.Backdrop == "solid";

        AnimSmooth.IsChecked = c.AnimationSpeed == "smooth";
        AnimFast.IsChecked = c.AnimationSpeed == "fast";
        AnimOff.IsChecked = c.AnimationSpeed == "off";

        LayoutGrid.IsChecked = c.CardLayout != "list";
        LayoutList.IsChecked = c.CardLayout == "list";

        CompactCheck.IsChecked = c.Density == "compact";
        PortableCheck.IsChecked = c.PortableMemory;

        LangAuto.IsChecked = c.Language != "ru" && c.Language != "en";
        LangRu.IsChecked = c.Language == "ru";
        LangEn.IsChecked = c.Language == "en";

        TitleText.Text = Loc.T("custom_title");
        SubTitleText.Text = Loc.T("custom_sub");
        ResetBtn.Content = Loc.T("custom_reset");
        ThemesHdr.Text = Loc.T("custom_themes");
        AccentHdr.Text = Loc.T("custom_accent");
        HexLbl.Text = Loc.T("custom_hex");
        HexApplyBtn.Content = Loc.T("custom_apply");
        WindowMatHdr.Text = Loc.T("custom_window_mat");
        BgSolid.Content = Loc.IsEnglish ? "Solid" : "Сплошной";
        OpacityTitleLbl.Text = Loc.T("custom_opacity");
        RadiusTitleLbl.Text = Loc.T("custom_radius");
        RightPanelHdr.Text = Loc.T("custom_anim_net");
        LangLbl.Text = Loc.T("custom_lang_lbl");
        LangAuto.Content = Loc.T("lang_auto");
        AnimSpeedLbl.Text = Loc.T("custom_anim_speed");
        AnimSmooth.Content = Loc.T("anim_smooth");
        AnimFast.Content = Loc.T("anim_fast");
        AnimOff.Content = Loc.T("anim_off");
        LayoutLbl.Text = Loc.T("custom_layout");
        LayoutGrid.Content = Loc.T("layout_grid");
        LayoutList.Content = Loc.T("layout_list");
        CompactCheck.Content = Loc.T("custom_compact");
        PortableCheck.Content = Loc.T("custom_portable");

        var overridingMods = _state.Payload.Memory.Mods
            .Where(m => m.Enabled && m.Kind == "app_mod" &&
                        (!string.IsNullOrWhiteSpace(m.ThemeOverride) || !string.IsNullOrWhiteSpace(m.AccentOverride)))
            .ToList();
        if (overridingMods.Count > 0)
        {
            ModOverrideBanner.Visibility = Visibility.Visible;
            ModOverrideText.Text = $"Мод «{string.Join(", ", overridingMods.Select(m => m.Name))}» сейчас переопределяет тему/акцент. Вы можете отключить его здесь или в Мастерской.";
        }
        else
        {
            ModOverrideBanner.Visibility = Visibility.Collapsed;
        }

        BuildThemeCards(c.ThemeId);
        BuildAccentSwatches(c.AccentHex);
        _binding = false;
    }

    private void BuildThemeCards(string activeTheme)
    {
        ThemesPanel.Children.Clear();
        foreach (var preset in ThemeManager.Presets)
        {
            bool active = preset.Id == activeTheme;
            var card = new Border
            {
                Width = 172,
                Margin = new Thickness(0, 0, 10, 10),
                Padding = new Thickness(12),
                Cursor = System.Windows.Input.Cursors.Hand,
                Background = new SolidColorBrush(ThemeManager.ParseColor(preset.CardHex, Colors.Black)),
                BorderBrush = new SolidColorBrush(active
                    ? ThemeManager.ParseColor(preset.DefaultAccentHex, Colors.MediumPurple)
                    : ThemeManager.ParseColor(preset.BorderHex, Colors.Gray)),
                BorderThickness = new Thickness(active ? 2 : 1)
            };
            card.SetResourceReference(Border.CornerRadiusProperty, "SmallCornerRadius");

            var sp = new StackPanel();
            var bar = new Border
            {
                Height = 6,
                CornerRadius = new CornerRadius(3),
                Background = new SolidColorBrush(ThemeManager.ParseColor(preset.DefaultAccentHex, Colors.MediumPurple)),
                Margin = new Thickness(0, 0, 0, 8)
            };
            var lbl = new TextBlock
            {
                Text = preset.Name,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(ThemeManager.ParseColor(preset.TextHex, Colors.White))
            };
            sp.Children.Add(bar);
            sp.Children.Add(lbl);
            card.Child = sp;

            card.MouseLeftButtonUp += async (_, _) =>
            {
                var next = Clone(Current);
                next.ThemeId = preset.Id;
                next.AccentHex = preset.DefaultAccentHex;
                await ApplyAndSaveAsync(next);
            };
            Anim.AttachHoverLift(card, -2);
            ThemesPanel.Children.Add(card);
        }
    }

    private void BuildAccentSwatches(string activeHex)
    {
        AccentsPanel.Children.Clear();
        foreach (var hex in SwatchColors)
        {
            bool active = string.Equals(hex, activeHex, StringComparison.OrdinalIgnoreCase);
            var dot = new Border
            {
                Width = 28,
                Height = 28,
                CornerRadius = new CornerRadius(14),
                Margin = new Thickness(0, 0, 8, 0),
                Cursor = System.Windows.Input.Cursors.Hand,
                Background = new SolidColorBrush(ThemeManager.ParseColor(hex, Colors.MediumPurple)),
                BorderBrush = Brushes.White,
                BorderThickness = new Thickness(active ? 2.5 : 0)
            };
            dot.MouseLeftButtonUp += async (_, _) =>
            {
                var next = Clone(Current);
                next.AccentHex = hex;
                await ApplyAndSaveAsync(next);
            };
            AccentsPanel.Children.Add(dot);
        }
    }

    private async void OnApplyCustomHex(object sender, RoutedEventArgs e)
    {
        var hex = HexInput.Text.Trim();
        if (!hex.StartsWith('#')) hex = "#" + hex;
        if (hex.Length is not (7 or 9))
        {
            _state.Notify("Введите HEX-цвет в формате #RRGGBB", true);
            return;
        }
        var next = Clone(Current);
        next.AccentHex = hex.ToUpperInvariant();
        await ApplyAndSaveAsync(next);
    }

    private async void OnOptionChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _binding) return;
        await ApplyFromControlsAsync();
    }

    private async void OnSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded || _binding || OpacityLbl == null || RadiusLbl == null) return;
        OpacityLbl.Text = $"{(int)OpacitySlider.Value}%";
        RadiusLbl.Text = $"{(int)RadiusSlider.Value} px";

        var preview = BuildFromControls();
        ThemeManager.Apply(preview, _hostWindow, _state.Payload.Memory.Mods, force: true);

        _sliderDebounce?.Cancel();
        var cts = _sliderDebounce = new CancellationTokenSource();
        try
        {
            await Task.Delay(180, cts.Token);
            await _state.SaveCustomizationAsync(preview, _hostWindow);
        }
        catch (TaskCanceledException) { }
    }

    private AppCustomization BuildFromControls()
    {
        var next = Clone(Current);
        next.Backdrop = BgAcrylic.IsChecked == true ? "acrylic" : BgSolid.IsChecked == true ? "solid" : "mica";
        next.AnimationSpeed = AnimFast.IsChecked == true ? "fast" : AnimOff.IsChecked == true ? "off" : "smooth";
        next.CardLayout = LayoutList.IsChecked == true ? "list" : "grid";
        next.Density = CompactCheck.IsChecked == true ? "compact" : "comfortable";
        next.CardOpacity = (int)OpacitySlider.Value;
        next.CornerRadius = (int)RadiusSlider.Value;
        next.PortableMemory = PortableCheck.IsChecked == true;
        next.Language = LangRu.IsChecked == true ? "ru" : LangEn.IsChecked == true ? "en" : "auto";
        return next;
    }

    private async Task ApplyFromControlsAsync() =>
        await ApplyAndSaveAsync(BuildFromControls());

    private async Task ApplyAndSaveAsync(AppCustomization next)
    {
        await _state.SaveCustomizationAsync(next, _hostWindow);
        SyncFromState();
    }

    private async void OnResetStyle(object sender, RoutedEventArgs e)
    {
        await ApplyAndSaveAsync(new AppCustomization());
        _state.Notify("Стиль приложения сброшен на стандартный");
    }

    private async void OnDisableOverridingMods(object sender, RoutedEventArgs e)
    {
        var overridingMods = _state.Payload.Memory.Mods
            .Where(m => m.Enabled && m.Kind == "app_mod" &&
                        (!string.IsNullOrWhiteSpace(m.ThemeOverride) || !string.IsNullOrWhiteSpace(m.AccentOverride)))
            .Select(m => m.Id)
            .ToList();
        foreach (var id in overridingMods)
        {
            await Task.Run(() => CoreBridge.ToggleMod(_state.MemoryPath, id, false));
        }
        await _state.ReloadAsync(_hostWindow, forceTheme: true);
        _state.Notify("UI-моды темы отключены, применена выбранная тема");
    }

    private static AppCustomization Clone(AppCustomization c) => new()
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
}
