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
        Template = BuildTemplate();
        Checked += (_, _) => AnimateState(true);
        Unchecked += (_, _) => AnimateState(false);
        Loaded += (_, _) =>
        {
            SyncImmediate(IsChecked == true);
            ThemeManager.ThemeApplied += OnThemeApplied;
        };
        Unloaded += (_, _) => ThemeManager.ThemeApplied -= OnThemeApplied;
    }

    private void OnThemeApplied()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(OnThemeApplied); return; }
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

    private void SyncImmediate(bool on)
    {
        if (_track == null || _thumbTransform == null) return;
        _thumbTransform.BeginAnimation(TranslateTransform.XProperty, null);
        _thumbTransform.X = on ? 21 : 0;
        var accent = GetAccent();
        _track.Background = new SolidColorBrush(on ? accent : Color.FromArgb(90, 72, 82, 102));
        _track.BorderBrush = new SolidColorBrush(on ? accent : Color.FromArgb(120, 110, 120, 140));
    }

    private void AnimateState(bool on)
    {
        if (_track == null || _thumbTransform == null) return;
        double mult = ThemeManager.AnimationMultiplier;
        if (mult <= 0.01)
        {
            SyncImmediate(on);
            return;
        }

        var dur = TimeSpan.FromMilliseconds(200 * mult);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        var slide = new DoubleAnimation(on ? 21 : 0, dur) { EasingFunction = ease };
        Timeline.SetDesiredFrameRate(slide, 120);
        _thumbTransform.BeginAnimation(TranslateTransform.XProperty, slide);

        var accent = GetAccent();
        var targetBg = on ? accent : Color.FromArgb(90, 72, 82, 102);
        var currentBg = (_track.Background as SolidColorBrush)?.Color ?? targetBg;
        var bgBrush = new SolidColorBrush(currentBg);
        _track.Background = bgBrush;
        var bgAnim = new ColorAnimation(targetBg, dur) { EasingFunction = ease };
        Timeline.SetDesiredFrameRate(bgAnim, 120);
        bgBrush.BeginAnimation(SolidColorBrush.ColorProperty, bgAnim);

        _track.BorderBrush = new SolidColorBrush(on ? accent : Color.FromArgb(120, 110, 120, 140));
    }
}
