using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WinTweakStudio.Controls;
using WinTweakStudio.Models;
using WinTweakStudio.Services;
using WinTweakStudio.Themes;

namespace WinTweakStudio.Views;

public partial class CustomizationView : UserControl
{
    private readonly AppState _state;
    private readonly Window _hostWindow;
    private bool _binding;
    private int _syncVersion;
    private CancellationTokenSource? _sliderDebounce;
    private AppCustomization? _pendingSliderPreview;
    private int _lastSliderOpacity = -1;
    private int _lastSliderRadius = -1;

    private static readonly string[] SwatchColors =
    [
        "#A58BFF", "#38BDF8", "#34D399", "#FB7185", "#FBBF24", "#818CF8", "#2DD4BF", "#F97316", "#F5C451", "#E63946"
    ];

    public CustomizationView(AppState state, Window hostWindow)
    {
        InitializeComponent();
        _state = state;
        _hostWindow = hostWindow;
        _state.StateUpdated += () => Dispatcher.Invoke(SyncFromState);
        Loc.LanguageChanged += () => Dispatcher.Invoke(SyncFromState);
        Loaded += (_, _) => SyncFromState();
        Unloaded += async (_, _) => await FlushPendingSliderAsync();
    }

    private AppCustomization Current => _state.Payload.Memory.Customization;

    private void SyncFromState()
    {
        _syncVersion++;
        _binding = true;
        try
        {
            var c = Current;
            HexInput.Text = c.AccentHex;
            OpacitySlider.Value = c.CardOpacity;
            OpacityLbl.Text = $"{c.CardOpacity}%";
            RadiusSlider.Value = c.CornerRadius;
            RadiusLbl.Text = $"{c.CornerRadius} px";
            _lastSliderOpacity = c.CardOpacity;
            _lastSliderRadius = c.CornerRadius;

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
            AppIcons.SetButtonContent(ResetBtn, "IconRevert", Loc.T("custom_reset"), 13, 6);
            ThemesHdr.Text = Loc.T("custom_themes");
            AccentHdr.Text = Loc.T("custom_accent");
            HexLbl.Text = Loc.T("custom_hex");
            HexApplyBtn.Content = Loc.T("custom_apply");
            WindowMatHdr.Text = Loc.T("custom_geometry_hdr");
            BackdropLbl.Text = Loc.T("custom_backdrop_lbl");
            BgSolid.Content = Loc.T("custom_backdrop_solid");
            OpacityTitleLbl.Text = Loc.T("custom_opacity");
            RadiusTitleLbl.Text = Loc.T("custom_radius");
            RightPanelHdr.Text = Loc.T("custom_behavior_hdr");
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
            PortableHdrLbl.Text = Loc.T("custom_portable_hdr");
            PortableCheck.Content = Loc.T("custom_portable");
            PortableHintText.Text = Loc.T("custom_portable_hint");

            ModOverrideTitle.Text = Loc.T("custom_mod_title");
            DisableModBtn.Content = Loc.T("custom_mod_disable");

            AutomationProperties.SetName(OpacitySlider, Loc.T("custom_opacity"));
            AutomationProperties.SetName(RadiusSlider, Loc.T("custom_radius"));
            AutomationProperties.SetName(HexInput, Loc.T("custom_hex"));

            var overridingMods = ThemeManager.GetOverridingAppMods(_state.Payload.Memory.Mods);
            if (overridingMods.Count > 0)
            {
                ModOverrideBanner.Visibility = Visibility.Visible;
                ModOverrideText.Text = string.Format(
                    Loc.T("custom_mod_desc_fmt"),
                    string.Join(", ", overridingMods.Select(m => m.Name)));
            }
            else
            {
                ModOverrideBanner.Visibility = Visibility.Collapsed;
            }

            var activePreset = ThemeManager.Presets.FirstOrDefault(p => p.Id == c.ThemeId) ?? ThemeManager.Presets[0];
            ActiveThemeSummary.Text = $"{Loc.T("custom_active_tag")}: {activePreset.Name}";

            BuildThemeCards(activePreset.Id);
            BuildAccentSwatches(c.AccentHex);
            UpdateHexPreviewVisual(HexInput.Text, isSubmitValidation: false);
        }
        finally
        {
            _binding = false;
        }
    }

    private void BuildThemeCards(string activeTheme)
    {
        ThemesPanel.Children.Clear();
        foreach (var preset in ThemeManager.Presets)
        {
            bool active = preset.Id == activeTheme;
            var cardBg = FrozenBrush(ThemeManager.ParseColor(preset.CardHex, Colors.Black));
            var sideBg = FrozenBrush(ThemeManager.ParseColor(preset.SideHex, Colors.Black));
            var accentBrush = FrozenBrush(ThemeManager.ParseColor(preset.DefaultAccentHex, Colors.MediumPurple));
            var defaultBorder = FrozenBrush(ThemeManager.ParseColor(preset.BorderHex, Colors.Gray));
            var textBrush = FrozenBrush(ThemeManager.ParseColor(preset.TextHex, Colors.White));
            var mutedBrush = FrozenBrush(ThemeManager.ParseColor(preset.MutedHex, Colors.LightGray));

            var btn = new Button
            {
                Width = 163,
                Margin = new Thickness(0, 0, 10, 10),
                Padding = new Thickness(12, 11, 12, 11),
                Cursor = Cursors.Hand,
                FocusVisualStyle = null,
                Background = cardBg,
                BorderBrush = active ? accentBrush : defaultBorder,
                BorderThickness = new Thickness(active ? 2 : 1),
                ToolTip = $"{preset.Name} ({preset.DefaultAccentHex})",
                Template = BuildThemeCardTemplate(accentBrush)
            };
            AutomationProperties.SetName(btn, active ? $"{preset.Name} ({Loc.T("custom_active_tag")})" : preset.Name);

            var sp = new StackPanel();

            var topBar = new Grid { Margin = new Thickness(0, 0, 0, 9) };
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var swatchesRow = new Border
            {
                Height = 14,
                CornerRadius = new CornerRadius(5),
                Background = sideBg,
                Padding = new Thickness(3),
                VerticalAlignment = VerticalAlignment.Center
            };
            if (preset.Id == "new-year")
            {
                var holidayStrip = new Grid { Height = 6 };
                holidayStrip.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
                holidayStrip.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var goldBar = new Border { CornerRadius = new CornerRadius(3, 0, 0, 3), Background = accentBrush };
                var rubyBar = new Border { CornerRadius = new CornerRadius(0, 3, 3, 0), Background = FrozenBrush(Color.FromRgb(0xE6, 0x39, 0x46)) };
                Grid.SetColumn(rubyBar, 1);
                holidayStrip.Children.Add(goldBar);
                holidayStrip.Children.Add(rubyBar);
                swatchesRow.Child = holidayStrip;
            }
            else
            {
                var accentStrip = new Border
                {
                    Height = 6,
                    CornerRadius = new CornerRadius(3),
                    Background = accentBrush
                };
                swatchesRow.Child = accentStrip;
            }
            Grid.SetColumn(swatchesRow, 0);
            topBar.Children.Add(swatchesRow);

            if (active)
            {
                var checkBadge = new Border
                {
                    Margin = new Thickness(8, 0, 0, 0),
                    Padding = new Thickness(6, 1, 6, 1),
                    CornerRadius = new CornerRadius(5),
                    Background = accentBrush,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var checkFg = FrozenBrush(GetContrastForeground(ThemeManager.ParseColor(preset.DefaultAccentHex, Colors.MediumPurple)));
                var checkPath = AppIcons.Create("IconCheck", 10, strokeThickness: 2.2);
                checkPath.Stroke = checkFg;
                checkBadge.Child = checkPath;
                Grid.SetColumn(checkBadge, 1);
                topBar.Children.Add(checkBadge);
            }

            var lbl = new TextBlock
            {
                Text = preset.Name,
                FontSize = 12.5,
                FontWeight = active ? FontWeights.Bold : FontWeights.SemiBold,
                Foreground = textBrush,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            UIElement titleRow = lbl;
            if (preset.Id == "new-year")
            {
                var holidayRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var snowIcon = AppIcons.Create("IconSnowflake", 12, strokeThickness: 1.7);
                snowIcon.Stroke = accentBrush;
                snowIcon.Margin = new Thickness(0, 0, 5, 0);
                holidayRow.Children.Add(snowIcon);
                holidayRow.Children.Add(lbl);
                titleRow = holidayRow;
            }
            var modeLbl = new TextBlock
            {
                Text = preset.Id == "new-year"
                    ? Loc.T("Holiday palette", "Новогодняя палитра")
                    : (preset.IsLight ? Loc.T("Light palette", "Светлая палитра") : Loc.T("Dark palette", "Тёмная палитра")),
                FontSize = 10.5,
                Foreground = mutedBrush,
                Margin = new Thickness(0, 2, 0, 0)
            };

            sp.Children.Add(topBar);
            sp.Children.Add(titleRow);
            sp.Children.Add(modeLbl);
            btn.Content = sp;

            btn.Click += async (_, _) =>
            {
                var next = Clone(Current);
                next.ThemeId = preset.Id;
                next.AccentHex = preset.DefaultAccentHex;
                await ApplyAndSaveAsync(next);
                NotifyOverrideIfActive();
            };
            Anim.AttachHoverLift(btn, -2);
            ThemesPanel.Children.Add(btn);
        }
    }

    private static ControlTemplate BuildThemeCardTemplate(Brush hoverBorder)
    {
        var template = new ControlTemplate(typeof(Button));
        var bd = new FrameworkElementFactory(typeof(Border), "bd");
        bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        bd.SetResourceReference(Border.CornerRadiusProperty, "SmallCornerRadius");

        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
        cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Stretch);
        bd.AppendChild(cp);

        template.VisualTree = bd;

        var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hoverTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, hoverBorder, "bd"));
        template.Triggers.Add(hoverTrigger);

        var focusTrigger = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
        focusTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, hoverBorder, "bd"));
        focusTrigger.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(2), "bd"));
        template.Triggers.Add(focusTrigger);

        return template;
    }

    private void BuildAccentSwatches(string activeHex)
    {
        AccentsPanel.Children.Clear();
        bool normalizedOk = ThemeManager.TryNormalizeHexColor(activeHex, out var normActive);

        foreach (var hex in SwatchColors)
        {
            bool active = string.Equals(hex, normalizedOk ? normActive : activeHex, StringComparison.OrdinalIgnoreCase);
            var swatchColor = ThemeManager.ParseColor(hex, Colors.MediumPurple);
            var swatchBrush = FrozenBrush(swatchColor);
            var checkBrush = FrozenBrush(GetContrastForeground(swatchColor));

            var btn = new Button
            {
                Width = 30,
                Height = 30,
                Margin = new Thickness(0, 0, 8, 4),
                Cursor = Cursors.Hand,
                FocusVisualStyle = null,
                Background = swatchBrush,
                ToolTip = hex,
                Template = BuildSwatchTemplate(active)
            };
            AutomationProperties.SetName(btn, active ? $"{hex} ({Loc.T("custom_active_tag")})" : hex);

            if (active)
            {
                var checkPath = AppIcons.Create("IconCheck", 12, strokeThickness: 2.2);
                checkPath.Stroke = checkBrush;
                btn.Content = checkPath;
            }

            btn.Click += async (_, _) =>
            {
                var next = Clone(Current);
                next.AccentHex = hex;
                await ApplyAndSaveAsync(next);
                NotifyOverrideIfActive();
            };
            AccentsPanel.Children.Add(btn);
        }
    }

    private static ControlTemplate BuildSwatchTemplate(bool active)
    {
        var template = new ControlTemplate(typeof(Button));
        var ring = new FrameworkElementFactory(typeof(Border), "ring");
        ring.SetValue(Border.CornerRadiusProperty, new CornerRadius(15));
        ring.SetValue(Border.PaddingProperty, new Thickness(2));
        ring.SetValue(Border.BorderThicknessProperty, new Thickness(active ? 2 : 1.5));
        if (active)
        {
            ring.SetResourceReference(Border.BorderBrushProperty, "TextBrush");
        }
        else
        {
            ring.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
        }

        var dot = new FrameworkElementFactory(typeof(Border), "dot");
        dot.SetValue(Border.CornerRadiusProperty, new CornerRadius(12));
        dot.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        dot.AppendChild(cp);

        ring.AppendChild(dot);
        template.VisualTree = ring;

        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("MutedBrush"), "ring"));
        if (!active) template.Triggers.Add(hover);

        var focus = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
        focus.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("TextBrush"), "ring"));
        template.Triggers.Add(focus);

        return template;
    }

    private void OnHexInputChanged(object sender, TextChangedEventArgs e)
    {
        if (_binding) return;
        UpdateHexPreviewVisual(HexInput.Text, isSubmitValidation: false);
    }

    private void OnHexInputKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            OnApplyCustomHex(sender, e);
        }
    }

    private void UpdateHexPreviewVisual(string? rawText, bool isSubmitValidation)
    {
        if (HexPreviewDot == null || HexErrorText == null || HexInput == null) return;

        bool isPreset = SwatchColors.Any(s => string.Equals(s, Current.AccentHex, StringComparison.OrdinalIgnoreCase));
        if (ThemeManager.TryNormalizeHexColor(rawText, out var normalized))
        {
            var color = ThemeManager.ParseColor(normalized, Colors.MediumPurple);
            HexPreviewDot.Background = FrozenBrush(color);
            bool customActive = !isPreset && string.Equals(normalized, Current.AccentHex, StringComparison.OrdinalIgnoreCase);
            HexPreviewRing.SetResourceReference(Border.BorderBrushProperty, customActive ? "TextBrush" : "GlassBorderBrush");
            HexPreviewCheck.Stroke = FrozenBrush(GetContrastForeground(color));
            HexPreviewCheck.Visibility = customActive ? Visibility.Visible : Visibility.Collapsed;
            HexInput.SetResourceReference(Border.BorderBrushProperty, "GlassBorderBrush");
            HexErrorText.Visibility = Visibility.Collapsed;
            HexErrorText.Text = string.Empty;
        }
        else
        {
            HexPreviewDot.SetResourceReference(Border.BackgroundProperty, "PanelBrush");
            HexPreviewRing.SetResourceReference(Border.BorderBrushProperty, "GlassBorderBrush");
            HexPreviewCheck.Visibility = Visibility.Collapsed;

            bool showErr = isSubmitValidation || !string.IsNullOrWhiteSpace(rawText);
            if (showErr)
            {
                HexInput.SetResourceReference(Border.BorderBrushProperty, "DangerBrush");
                HexErrorText.Text = Loc.T("custom_hex_invalid");
                HexErrorText.Visibility = Visibility.Visible;
            }
            else
            {
                HexInput.SetResourceReference(Border.BorderBrushProperty, "GlassBorderBrush");
                HexErrorText.Visibility = Visibility.Collapsed;
            }
        }
    }

    private async void OnApplyCustomHex(object sender, RoutedEventArgs e)
    {
        if (!ThemeManager.TryNormalizeHexColor(HexInput.Text, out var normalized))
        {
            UpdateHexPreviewVisual(HexInput.Text, isSubmitValidation: true);
            _state.Notify(Loc.T("custom_hex_invalid"), true);
            HexInput.Focus();
            HexInput.SelectAll();
            return;
        }

        var next = Clone(Current);
        next.AccentHex = normalized;
        await ApplyAndSaveAsync(next);

        var overridingMods = ThemeManager.GetOverridingAppMods(_state.Payload.Memory.Mods);
        if (overridingMods.Count > 0)
        {
            _state.Notify(string.Format(Loc.T("custom_hex_saved_override"), normalized, overridingMods[0].Name));
        }
    }

    private async void OnOptionChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _binding) return;
        await ApplyFromControlsAsync();
    }

    private async void OnSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded || _binding || OpacityLbl == null || RadiusLbl == null) return;
        int op = (int)Math.Round(OpacitySlider.Value);
        int rad = (int)Math.Round(RadiusSlider.Value);
        if (op == _lastSliderOpacity && rad == _lastSliderRadius) return;
        _lastSliderOpacity = op;
        _lastSliderRadius = rad;

        OpacityLbl.Text = $"{op}%";
        RadiusLbl.Text = $"{rad} px";

        var preview = BuildFromControls();
        _pendingSliderPreview = preview;
        ThemeManager.Apply(preview, _hostWindow, _state.Payload.Memory.Mods, force: false);

        _sliderDebounce?.Cancel();
        var cts = _sliderDebounce = new CancellationTokenSource();
        try
        {
            await Task.Delay(180, cts.Token);
            await CommitSliderPreviewAsync(preview);
        }
        catch (TaskCanceledException) { }
    }

    private async Task CommitSliderPreviewAsync(AppCustomization preview)
    {
        if (!ReferenceEquals(_pendingSliderPreview, preview)) return;
        _pendingSliderPreview = null;
        if (!await _state.SaveCustomizationAsync(preview, _hostWindow))
        {
            ThemeManager.Apply(Current, _hostWindow, _state.Payload.Memory.Mods, force: true);
            SyncFromState();
        }
    }

    private async Task FlushPendingSliderAsync()
    {
        _sliderDebounce?.Cancel();
        var pending = _pendingSliderPreview;
        if (pending != null)
        {
            await CommitSliderPreviewAsync(pending);
        }
    }

    private void CancelPendingSlider()
    {
        _sliderDebounce?.Cancel();
        _pendingSliderPreview = null;
    }

    private AppCustomization BuildFromControls()
    {
        var next = Clone(Current);
        next.Backdrop = BgAcrylic.IsChecked == true ? "acrylic" : BgSolid.IsChecked == true ? "solid" : "mica";
        next.AnimationSpeed = AnimFast.IsChecked == true ? "fast" : AnimOff.IsChecked == true ? "off" : "smooth";
        next.CardLayout = LayoutList.IsChecked == true ? "list" : "grid";
        next.Density = CompactCheck.IsChecked == true ? "compact" : "comfortable";
        next.CardOpacity = (int)Math.Round(OpacitySlider.Value);
        next.CornerRadius = (int)Math.Round(RadiusSlider.Value);
        next.PortableMemory = PortableCheck.IsChecked == true;
        next.Language = LangRu.IsChecked == true ? "ru" : LangEn.IsChecked == true ? "en" : "auto";
        return next;
    }

    private async Task ApplyFromControlsAsync() =>
        await ApplyAndSaveAsync(BuildFromControls());

    private async Task ApplyAndSaveAsync(AppCustomization next)
    {
        CancelPendingSlider();
        int before = _syncVersion;
        await _state.SaveCustomizationAsync(next, _hostWindow);
        if (_syncVersion == before) SyncFromState();
    }

    private void NotifyOverrideIfActive()
    {
        var overridingMods = ThemeManager.GetOverridingAppMods(_state.Payload.Memory.Mods);
        if (overridingMods.Count > 0)
        {
            _state.Notify(string.Format(Loc.T("custom_saved_override"), overridingMods[0].Name));
        }
    }

    private async void OnResetStyle(object sender, RoutedEventArgs e)
    {
        CancelPendingSlider();
        var defaults = new AppCustomization
        {
            PortableMemory = Current.PortableMemory,
            Language = Current.Language,
            EulaAccepted = Current.EulaAccepted
        };
        if (await _state.SaveCustomizationAsync(defaults, _hostWindow))
        {
            var overridingMods = ThemeManager.GetOverridingAppMods(_state.Payload.Memory.Mods);
            _state.Notify(overridingMods.Count > 0
                ? string.Format(Loc.T("custom_reset_override"), overridingMods[0].Name)
                : Loc.T("custom_reset_done"));
        }
        SyncFromState();
    }

    private async void OnDisableOverridingMods(object sender, RoutedEventArgs e)
    {
        CancelPendingSlider();
        var overridingMods = ThemeManager.GetOverridingAppMods(_state.Payload.Memory.Mods)
            .Select(m => m.Id)
            .ToList();
        foreach (var id in overridingMods)
        {
            await Task.Run(() => CoreBridge.ToggleMod(_state.MemoryPath, id, false));
        }
        await _state.ReloadAsync(_hostWindow, forceTheme: true);
        _state.Notify(Loc.T("custom_mods_disabled"));
    }

    private static SolidColorBrush FrozenBrush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static Color GetContrastForeground(Color bg)
    {
        double lum = (0.299 * bg.R + 0.587 * bg.G + 0.114 * bg.B) / 255.0;
        return lum > 0.62 ? Color.FromRgb(12, 16, 24) : Colors.White;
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
