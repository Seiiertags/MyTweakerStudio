using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using WinTweakStudio.Themes;

namespace WinTweakStudio.Controls;

public sealed class AnimatedToggleSwitch : ToggleButton
{
    private Border? _track;
    private Border? _thumb;
    private TranslateTransform? _thumbTransform;

    static AnimatedToggleSwitch()
    {
        DefaultStyleKeyProperty.OverrideMetadata(
            typeof(AnimatedToggleSwitch),
            new FrameworkPropertyMetadata(typeof(AnimatedToggleSwitch)));
    }

    public AnimatedToggleSwitch()
    {
        Width = 46;
        Height = 25;
        Cursor = System.Windows.Input.Cursors.Hand;
        FocusVisualStyle = null;
        Template = BuildTemplate();
        Checked += (_, _) => AnimateState(true);
        Unchecked += (_, _) => AnimateState(false);
        IsEnabledChanged += (_, _) => UpdateDisabledAndFocusVisuals();
        IsKeyboardFocusedChanged += (_, _) => UpdateDisabledAndFocusVisuals();
        Loaded += (_, _) =>
        {
            SyncImmediate(IsChecked == true);
            ThemeManager.ThemeApplied += OnThemeApplied;
        };
        Unloaded += (_, _) => ThemeManager.ThemeApplied -= OnThemeApplied;
    }

    private void OnThemeApplied()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(OnThemeApplied); return; }
        SyncImmediate(IsChecked == true);
    }

    private ControlTemplate BuildTemplate()
    {
        var template = new ControlTemplate(typeof(AnimatedToggleSwitch));
        var track = new FrameworkElementFactory(typeof(Border), "PART_Track");
        track.SetValue(Border.CornerRadiusProperty, new CornerRadius(12.5));
        track.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        track.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(90, 82, 92, 112)));
        track.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromArgb(120, 120, 130, 150)));

        var thumb = new FrameworkElementFactory(typeof(Border), "PART_Thumb");
        thumb.SetValue(FrameworkElement.WidthProperty, 19.0);
        thumb.SetValue(FrameworkElement.HeightProperty, 19.0);
        thumb.SetValue(Border.CornerRadiusProperty, new CornerRadius(9.5));
        thumb.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        thumb.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        thumb.SetValue(FrameworkElement.MarginProperty, new Thickness(2.5, 0, 0, 0));
        thumb.SetValue(Border.BackgroundProperty, Brushes.White);

        track.AppendChild(thumb);
        template.VisualTree = track;
        return template;
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _track = GetTemplateChild("PART_Track") as Border;
        _thumb = GetTemplateChild("PART_Thumb") as Border;
        if (_thumb != null)
        {
            _thumbTransform = new TranslateTransform(0, 0);
            _thumb.RenderTransform = _thumbTransform;
        }
        SyncImmediate(IsChecked == true);
    }

    private Color GetAccent()
    {
        if (Application.Current?.Resources["AccentBrush"] is SolidColorBrush sb)
            return sb.Color;
        return Color.FromRgb(165, 139, 255);
    }

    private Color GetOffTrackBg()
    {
        if (Application.Current?.Resources["BorderBrushKey"] is SolidColorBrush border &&
            Application.Current?.Resources["MutedBrush"] is SolidColorBrush muted)
        {
            byte r = (byte)(border.Color.R + (muted.Color.R - border.Color.R) * 0.35);
            byte g = (byte)(border.Color.G + (muted.Color.G - border.Color.G) * 0.35);
            byte b = (byte)(border.Color.B + (muted.Color.B - border.Color.B) * 0.35);
            return Color.FromArgb(190, r, g, b);
        }
        return Color.FromArgb(130, 82, 92, 112);
    }

    private Color GetOffTrackBorder()
    {
        if (Application.Current?.Resources["MutedBrush"] is SolidColorBrush muted)
            return Color.FromArgb(150, muted.Color.R, muted.Color.G, muted.Color.B);
        return Color.FromArgb(140, 110, 120, 140);
    }

    private Color GetFocusBorder()
    {
        if (Application.Current?.Resources["TextBrush"] is SolidColorBrush text)
            return text.Color;
        return Colors.White;
    }

    private void UpdateDisabledAndFocusVisuals()
    {
        if (_track == null) return;
        _track.Opacity = IsEnabled ? 1.0 : 0.45;
        bool on = IsChecked == true;
        _track.BorderBrush = new SolidColorBrush(
            IsKeyboardFocused ? GetFocusBorder() : (on ? GetAccent() : GetOffTrackBorder()));
        _track.BorderThickness = new Thickness(IsKeyboardFocused ? 1.5 : 1);
    }

    private void SyncImmediate(bool on)
    {
        if (_track == null || _thumbTransform == null) return;
        _thumbTransform.BeginAnimation(TranslateTransform.XProperty, null);
        _thumbTransform.X = on ? 20 : 0;
        var accent = GetAccent();
        _track.Background = new SolidColorBrush(on ? accent : GetOffTrackBg());
        UpdateDisabledAndFocusVisuals();
    }

    private void AnimateState(bool on)
    {
        if (_track == null || _thumbTransform == null) return;
        double mult = ThemeManager.AnimationMultiplier;
        if (mult <= 0.01 || !IsLoaded || !IsVisible)
        {
            SyncImmediate(on);
            return;
        }

        var dur = TimeSpan.FromMilliseconds(200 * mult);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        var slide = new DoubleAnimation(on ? 20 : 0, dur) { EasingFunction = ease };
        Timeline.SetDesiredFrameRate(slide, 120);
        _thumbTransform.BeginAnimation(TranslateTransform.XProperty, slide);

        var accent = GetAccent();
        var targetBg = on ? accent : GetOffTrackBg();
        var currentBg = (_track.Background as SolidColorBrush)?.Color ?? targetBg;
        var bgBrush = new SolidColorBrush(currentBg);
        _track.Background = bgBrush;
        var bgAnim = new ColorAnimation(targetBg, dur) { EasingFunction = ease };
        Timeline.SetDesiredFrameRate(bgAnim, 120);
        bgBrush.BeginAnimation(SolidColorBrush.ColorProperty, bgAnim);

        UpdateDisabledAndFocusVisuals();
    }
}
