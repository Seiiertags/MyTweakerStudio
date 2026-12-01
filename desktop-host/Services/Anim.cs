using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using WinTweakStudio.Themes;

namespace WinTweakStudio.Services;

public static class Anim
{
    private static TransformGroup EnsureTransformGroup(UIElement element, double initY = 0, double initScale = 1.0)
    {
        if (element.RenderTransform is TransformGroup existing &&
            existing.Children.Count >= 2 &&
            existing.Children[0] is TranslateTransform &&
            existing.Children[1] is ScaleTransform &&
            !existing.IsFrozen)
        {
            return existing;
        }

        var tg = new TransformGroup();
        tg.Children.Add(new TranslateTransform(0, initY));
        tg.Children.Add(new ScaleTransform(initScale, initScale));
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.RenderTransform = tg;
        return tg;
    }

    public static void FadeSlideIn(FrameworkElement element, double offsetY = 14, int delayMs = 0, double fromScale = 0.988)
    {
        double mult = ThemeManager.AnimationMultiplier;
        var tg = EnsureTransformGroup(element, 0, 1.0);
        var translate = (TranslateTransform)tg.Children[0];
        var scale = (ScaleTransform)tg.Children[1];

        if (mult <= 0.01)
        {
            ClearAndSettle(element, translate, scale);
            return;
        }

        void StartStoryboard()
        {
            double curMult = ThemeManager.AnimationMultiplier;
            if (curMult <= 0.01)
            {
                ClearAndSettle(element, translate, scale);
                return;
            }

            translate.BeginAnimation(TranslateTransform.YProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            element.BeginAnimation(UIElement.OpacityProperty, null);

            translate.Y = offsetY;
            scale.ScaleX = fromScale;
            scale.ScaleY = fromScale;
            element.Opacity = 0;

            var dur = TimeSpan.FromMilliseconds(280 * curMult);
            var begin = TimeSpan.FromMilliseconds(Math.Min(delayMs, 180) * curMult);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

            var fade = new DoubleAnimation(0, 1, dur) { BeginTime = begin, EasingFunction = ease };
            var slide = new DoubleAnimation(offsetY, 0, dur) { BeginTime = begin, EasingFunction = ease };
            var sx = new DoubleAnimation(fromScale, 1.0, dur) { BeginTime = begin, EasingFunction = ease };
            var sy = new DoubleAnimation(fromScale, 1.0, dur) { BeginTime = begin, EasingFunction = ease };

            Timeline.SetDesiredFrameRate(fade, 120);
            Timeline.SetDesiredFrameRate(slide, 120);
            Timeline.SetDesiredFrameRate(sx, 120);
            Timeline.SetDesiredFrameRate(sy, 120);

            element.BeginAnimation(UIElement.OpacityProperty, fade);
            translate.BeginAnimation(TranslateTransform.YProperty, slide);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, sx);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, sy);
        }

        if (!element.IsLoaded)
        {
            // Wait until WPF mounts & measures the element so frames are never skipped on cold layout
            element.Opacity = 0;
            void OnLoaded(object? _, RoutedEventArgs __)
            {
                element.Loaded -= OnLoaded;
                StartStoryboard();
            }
            element.Loaded += OnLoaded;
        }
        else
        {
            StartStoryboard();
        }
    }

    private static void ClearAndSettle(UIElement element, TranslateTransform translate, ScaleTransform scale)
    {
        element.BeginAnimation(UIElement.OpacityProperty, null);
        translate.BeginAnimation(TranslateTransform.YProperty, null);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        element.Opacity = 1;
        translate.Y = 0;
        scale.ScaleX = 1;
        scale.ScaleY = 1;
    }

    public static void AttachHoverLift(FrameworkElement card, double liftY = -2.5, double hoverScale = 1.006)
    {
        if (Equals(card.Tag, "hover-attached")) return;
        card.Tag = "hover-attached";

        var tg = EnsureTransformGroup(card, 0, 1.0);
        var translate = (TranslateTransform)tg.Children[0];
        var scale = (ScaleTransform)tg.Children[1];

        card.MouseEnter += (_, _) =>
        {
            double mult = ThemeManager.AnimationMultiplier;
            if (mult <= 0.01) return;
            var dur = TimeSpan.FromMilliseconds(160 * mult);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var a = new DoubleAnimation(liftY, dur) { EasingFunction = ease };
            var sx = new DoubleAnimation(hoverScale, dur) { EasingFunction = ease };
            var sy = new DoubleAnimation(hoverScale, dur) { EasingFunction = ease };
            Timeline.SetDesiredFrameRate(a, 120);
            Timeline.SetDesiredFrameRate(sx, 120);
            Timeline.SetDesiredFrameRate(sy, 120);
            translate.BeginAnimation(TranslateTransform.YProperty, a);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, sx);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, sy);
        };

        card.MouseLeave += (_, _) =>
        {
            double mult = ThemeManager.AnimationMultiplier;
            if (mult <= 0.01)
            {
                translate.BeginAnimation(TranslateTransform.YProperty, null);
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                translate.Y = 0;
                scale.ScaleX = 1.0;
                scale.ScaleY = 1.0;
                return;
            }
            var dur = TimeSpan.FromMilliseconds(180 * mult);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var a = new DoubleAnimation(0, dur) { EasingFunction = ease };
            var sx = new DoubleAnimation(1.0, dur) { EasingFunction = ease };
            var sy = new DoubleAnimation(1.0, dur) { EasingFunction = ease };
            Timeline.SetDesiredFrameRate(a, 120);
            Timeline.SetDesiredFrameRate(sx, 120);
            Timeline.SetDesiredFrameRate(sy, 120);
            translate.BeginAnimation(TranslateTransform.YProperty, a);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, sx);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, sy);
        };
    }

    public static void StartPulse(UIElement element, double minOpacity = 0.45, double maxOpacity = 1.0, int ms = 1800)
    {
        double mult = ThemeManager.AnimationMultiplier;
        if (mult <= 0.01)
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Opacity = maxOpacity;
            return;
        }
        var anim = new DoubleAnimation(minOpacity, maxOpacity, TimeSpan.FromMilliseconds(ms * mult))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        Timeline.SetDesiredFrameRate(anim, 60);
        element.BeginAnimation(UIElement.OpacityProperty, anim);
    }

    public static void StopPulse(UIElement element, double opacity = 1.0)
    {
        element.BeginAnimation(UIElement.OpacityProperty, null);
        element.Opacity = opacity;
    }

    public static void AnimateProgress(ProgressBar bar, double toValue, int ms = 260)
    {
        double mult = ThemeManager.AnimationMultiplier;
        if (mult <= 0.01)
        {
            bar.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty, null);
            bar.Value = toValue;
            return;
        }
        var anim = new DoubleAnimation(toValue, TimeSpan.FromMilliseconds(ms * mult))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Timeline.SetDesiredFrameRate(anim, 120);
        bar.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty, anim);
    }
}
