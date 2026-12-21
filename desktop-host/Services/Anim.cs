using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using WinTweakStudio.Themes;

namespace WinTweakStudio.Services;

public static class Anim
{
    private sealed class FadeState
    {
        public int Generation;
        public RoutedEventHandler? LoadedHandler;
        public RoutedEventHandler? UnloadedHandler;
        public DependencyPropertyChangedEventHandler? VisibleHandler;
    }

    private sealed class HoverState
    {
        public bool Attached;
        public bool IsMouseOver;
        public double LiftY;
        public double HoverScale;
        public TranslateTransform? HoverTranslate;
        public ScaleTransform? HoverScaleTransform;
    }

    private sealed class PulseState
    {
        public bool Active;
        public double MinOpacity;
        public double MaxOpacity;
        public int DurationMs;
        public RoutedEventHandler? UnloadedHandler;
    }

    private sealed class ButtonMotionState
    {
        public string Mode = "none";
        public bool Attached;
        public bool IsPressed;
        public bool IsHovered;
    }

    public static readonly DependencyProperty ButtonMotionProperty =
        DependencyProperty.RegisterAttached(
            "ButtonMotion",
            typeof(string),
            typeof(Anim),
            new PropertyMetadata("none", OnButtonMotionChanged));

    public static string GetButtonMotion(DependencyObject obj) => (string)obj.GetValue(ButtonMotionProperty);
    public static void SetButtonMotion(DependencyObject obj, string value) => obj.SetValue(ButtonMotionProperty, value);

    private static readonly ConditionalWeakTable<FrameworkElement, FadeState> FadeStates = new();
    private static readonly ConditionalWeakTable<FrameworkElement, HoverState> HoverStates = new();
    private static readonly ConditionalWeakTable<UIElement, PulseState> PulseStates = new();
    private static readonly ConditionalWeakTable<ButtonBase, ButtonMotionState> ButtonMotionStates = new();

    private static readonly object RegistryLock = new();
    private static readonly List<WeakReference<FrameworkElement>> TrackedHoverElements = [];
    private static readonly List<WeakReference<UIElement>> TrackedPulseElements = [];
    private static readonly List<WeakReference<ButtonBase>> TrackedButtons = [];

    static Anim()
    {
        ThemeManager.ThemeApplied += OnThemeApplied;
        EventManager.RegisterClassHandler(typeof(Button), FrameworkElement.LoadedEvent, new RoutedEventHandler(OnAnyButtonLoadedOrHover), handledEventsToo: true);
        EventManager.RegisterClassHandler(typeof(Button), UIElement.MouseEnterEvent, new MouseEventHandler(OnAnyButtonLoadedOrHover), handledEventsToo: true);
    }

    public static void EnsureInitialized() { }

    private static void OnAnyButtonLoadedOrHover(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Style == null) return;
        if (!Equals(GetButtonMotion(btn), "none")) return;
        var app = Application.Current;
        if (app == null) return;

        string? mode = null;
        if (ReferenceEquals(btn.Style, app.TryFindResource("PrimaryBtn"))) mode = "primary";
        else if (ReferenceEquals(btn.Style, app.TryFindResource("GhostBtn"))) mode = "ghost";
        else if (ReferenceEquals(btn.Style, app.TryFindResource("NavBtn"))) mode = "nav";

        if (mode != null)
        {
            SetButtonMotion(btn, mode);
        }
    }

    private static void OnThemeApplied()
    {
        var app = Application.Current;
        if (app?.Dispatcher == null) return;
        if (!app.Dispatcher.CheckAccess())
        {
            app.Dispatcher.BeginInvoke(OnThemeApplied);
            return;
        }

        double mult = ThemeManager.AnimationMultiplier;
        lock (RegistryLock)
        {
            PruneAndProcess(TrackedHoverElements, el =>
            {
                if (HoverStates.TryGetValue(el, out var st) && mult <= 0.01)
                {
                    ResetHover(el, st, immediate: true);
                }
            });

            PruneAndProcess(TrackedPulseElements, el =>
            {
                if (PulseStates.TryGetValue(el, out var st) && st.Active)
                {
                    if (mult <= 0.01)
                    {
                        el.BeginAnimation(UIElement.OpacityProperty, null);
                        el.Opacity = st.MaxOpacity;
                    }
                    else
                    {
                        ApplyPulseAnimation(el, st.MinOpacity, st.MaxOpacity, st.DurationMs, mult);
                    }
                }
            });

            PruneAndProcess(TrackedButtons, btn =>
            {
                if (ButtonMotionStates.TryGetValue(btn, out var st))
                {
                    UpdateButtonMotionVisual(btn, st, immediate: mult <= 0.01);
                }
            });
        }
    }

    private static void RegisterWeak<T>(List<WeakReference<T>> list, T target) where T : class
    {
        lock (RegistryLock)
        {
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (!list[i].TryGetTarget(out var existing))
                {
                    list.RemoveAt(i);
                }
                else if (ReferenceEquals(existing, target))
                {
                    return;
                }
            }
            list.Add(new WeakReference<T>(target));
        }
    }

    private static void PruneAndProcess<T>(List<WeakReference<T>> list, Action<T> action) where T : class
    {
        for (int i = list.Count - 1; i >= 0; i--)
        {
            if (list[i].TryGetTarget(out var target))
            {
                action(target);
            }
            else
            {
                list.RemoveAt(i);
            }
        }
    }

    // 4-slot TransformGroup prevents entrance and hover animations from competing on the same transform instances:
    // [0] Entrance TranslateTransform, [1] Entrance ScaleTransform,
    // [2] Hover TranslateTransform,    [3] Hover ScaleTransform.
    private static TransformGroup EnsureTransformGroup(UIElement element)
    {
        if (element.RenderTransform is TransformGroup existing &&
            existing.Children.Count >= 4 &&
            existing.Children[0] is TranslateTransform &&
            existing.Children[1] is ScaleTransform &&
            existing.Children[2] is TranslateTransform &&
            existing.Children[3] is ScaleTransform &&
            !existing.IsFrozen)
        {
            return existing;
        }

        var tg = new TransformGroup();
        tg.Children.Add(new TranslateTransform(0, 0));
        tg.Children.Add(new ScaleTransform(1.0, 1.0));
        tg.Children.Add(new TranslateTransform(0, 0));
        tg.Children.Add(new ScaleTransform(1.0, 1.0));
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.RenderTransform = tg;
        return tg;
    }

    public static void FadeSlideIn(FrameworkElement element, double offsetY = 14, int delayMs = 0, double fromScale = 0.988)
    {
        var state = FadeStates.GetOrCreateValue(element);
        int gen = ++state.Generation;

        DetachFadeHandlers(element, state);

        double mult = ThemeManager.AnimationMultiplier;
        var tg = EnsureTransformGroup(element);
        var translate = (TranslateTransform)tg.Children[0];
        var scale = (ScaleTransform)tg.Children[1];

        if (mult <= 0.01)
        {
            ClearAndSettle(element, translate, scale);
            return;
        }

        void StartStoryboard()
        {
            if (state.Generation != gen) return;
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

            var dur = TimeSpan.FromMilliseconds(260 * curMult);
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

        void AttachUnloadReset()
        {
            if (state.UnloadedHandler != null) return;
            RoutedEventHandler? onUnloaded = null;
            onUnloaded = (_, _) =>
            {
                if (state.Generation != gen) return;
                gen = ++state.Generation;
                DetachFadeHandlers(element, state);
                ClearAndSettle(element, translate, scale);
            };
            state.UnloadedHandler = onUnloaded;
            element.Unloaded += onUnloaded;
        }

        void QueueAfterLayout()
        {
            if (state.Generation != gen) return;
            if (ThemeManager.AnimationMultiplier <= 0.01)
            {
                ClearAndSettle(element, translate, scale);
                return;
            }

            // Prime initial state before render and begin the animation clock AFTER heavy tree construction finishes
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Opacity = 0;
            translate.BeginAnimation(TranslateTransform.YProperty, null);
            translate.Y = offsetY;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            scale.ScaleX = fromScale;
            scale.ScaleY = fromScale;

            AttachUnloadReset();

            element.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (state.Generation != gen) return;
                if (!element.IsLoaded || !element.IsVisible)
                {
                    ScheduleWhenReady();
                    return;
                }
                StartStoryboard();
            }));
        }

        void WaitUntilVisible()
        {
            if (state.Generation != gen) return;
            if (ThemeManager.AnimationMultiplier <= 0.01)
            {
                ClearAndSettle(element, translate, scale);
                return;
            }
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Opacity = 0;
            AttachUnloadReset();

            DependencyPropertyChangedEventHandler? onVis = null;
            onVis = (_, e) =>
            {
                if (e.NewValue is true)
                {
                    element.IsVisibleChanged -= onVis;
                    if (ReferenceEquals(state.VisibleHandler, onVis))
                        state.VisibleHandler = null;
                    if (state.Generation != gen) return;
                    QueueAfterLayout();
                }
            };
            state.VisibleHandler = onVis;
            element.IsVisibleChanged += onVis;
        }

        void ScheduleWhenReady()
        {
            if (state.Generation != gen) return;
            if (ThemeManager.AnimationMultiplier <= 0.01)
            {
                ClearAndSettle(element, translate, scale);
                return;
            }
            if (!element.IsLoaded)
            {
                element.BeginAnimation(UIElement.OpacityProperty, null);
                element.Opacity = 0;
                RoutedEventHandler? onLoaded = null;
                onLoaded = (_, _) =>
                {
                    element.Loaded -= onLoaded;
                    if (ReferenceEquals(state.LoadedHandler, onLoaded))
                        state.LoadedHandler = null;
                    if (state.Generation != gen) return;
                    if (element.IsVisible) QueueAfterLayout();
                    else WaitUntilVisible();
                };
                state.LoadedHandler = onLoaded;
                element.Loaded += onLoaded;
            }
            else if (!element.IsVisible)
            {
                WaitUntilVisible();
            }
            else
            {
                QueueAfterLayout();
            }
        }

        ScheduleWhenReady();
    }

    private static void DetachFadeHandlers(FrameworkElement element, FadeState state)
    {
        if (state.LoadedHandler != null)
        {
            element.Loaded -= state.LoadedHandler;
            state.LoadedHandler = null;
        }
        if (state.VisibleHandler != null)
        {
            element.IsVisibleChanged -= state.VisibleHandler;
            state.VisibleHandler = null;
        }
        if (state.UnloadedHandler != null)
        {
            element.Unloaded -= state.UnloadedHandler;
            state.UnloadedHandler = null;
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
        var state = HoverStates.GetOrCreateValue(card);
        state.LiftY = liftY;
        state.HoverScale = hoverScale;

        var tg = EnsureTransformGroup(card);
        state.HoverTranslate = (TranslateTransform)tg.Children[2];
        state.HoverScaleTransform = (ScaleTransform)tg.Children[3];

        if (state.Attached) return;
        state.Attached = true;
        RegisterWeak(TrackedHoverElements, card);

        card.MouseEnter += (_, _) =>
        {
            state.IsMouseOver = true;
            double mult = ThemeManager.AnimationMultiplier;
            if (mult <= 0.01 || !card.IsEnabled || !card.IsVisible)
            {
                ResetHover(card, state, immediate: true);
                return;
            }
            var tr = state.HoverTranslate;
            var sc = state.HoverScaleTransform;
            if (tr == null || sc == null) return;

            var dur = TimeSpan.FromMilliseconds(160 * mult);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var a = new DoubleAnimation(state.LiftY, dur) { EasingFunction = ease };
            var sx = new DoubleAnimation(state.HoverScale, dur) { EasingFunction = ease };
            var sy = new DoubleAnimation(state.HoverScale, dur) { EasingFunction = ease };
            Timeline.SetDesiredFrameRate(a, 120);
            Timeline.SetDesiredFrameRate(sx, 120);
            Timeline.SetDesiredFrameRate(sy, 120);
            tr.BeginAnimation(TranslateTransform.YProperty, a);
            sc.BeginAnimation(ScaleTransform.ScaleXProperty, sx);
            sc.BeginAnimation(ScaleTransform.ScaleYProperty, sy);
        };

        card.MouseLeave += (_, _) =>
        {
            state.IsMouseOver = false;
            ResetHover(card, state, immediate: ThemeManager.AnimationMultiplier <= 0.01 || !card.IsVisible || !card.IsLoaded);
        };

        card.Unloaded += (_, _) =>
        {
            state.IsMouseOver = false;
            ResetHover(card, state, immediate: true);
        };

        card.IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is false)
            {
                state.IsMouseOver = false;
                ResetHover(card, state, immediate: true);
            }
        };

        card.IsEnabledChanged += (_, e) =>
        {
            if (e.NewValue is false)
            {
                state.IsMouseOver = false;
                ResetHover(card, state, immediate: true);
            }
        };

        card.LostMouseCapture += (_, _) =>
        {
            if (!card.IsMouseOver)
            {
                state.IsMouseOver = false;
                ResetHover(card, state, immediate: ThemeManager.AnimationMultiplier <= 0.01);
            }
        };
    }

    private static void ResetHover(FrameworkElement card, HoverState state, bool immediate)
    {
        var tr = state.HoverTranslate;
        var sc = state.HoverScaleTransform;
        if (tr == null || sc == null) return;

        if (immediate)
        {
            tr.BeginAnimation(TranslateTransform.YProperty, null);
            sc.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            sc.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            tr.Y = 0;
            sc.ScaleX = 1.0;
            sc.ScaleY = 1.0;
            return;
        }

        double mult = ThemeManager.AnimationMultiplier;
        var dur = TimeSpan.FromMilliseconds(180 * mult);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var a = new DoubleAnimation(0, dur) { EasingFunction = ease };
        var sx = new DoubleAnimation(1.0, dur) { EasingFunction = ease };
        var sy = new DoubleAnimation(1.0, dur) { EasingFunction = ease };
        Timeline.SetDesiredFrameRate(a, 120);
        Timeline.SetDesiredFrameRate(sx, 120);
        Timeline.SetDesiredFrameRate(sy, 120);
        tr.BeginAnimation(TranslateTransform.YProperty, a);
        sc.BeginAnimation(ScaleTransform.ScaleXProperty, sx);
        sc.BeginAnimation(ScaleTransform.ScaleYProperty, sy);
    }

    public static void StartPulse(UIElement element, double minOpacity = 0.45, double maxOpacity = 1.0, int ms = 1800)
    {
        var state = PulseStates.GetOrCreateValue(element);
        state.Active = true;
        state.MinOpacity = minOpacity;
        state.MaxOpacity = maxOpacity;
        state.DurationMs = ms;
        RegisterWeak(TrackedPulseElements, element);

        if (element is FrameworkElement fe && state.UnloadedHandler == null)
        {
            RoutedEventHandler? onUnloaded = null;
            onUnloaded = (_, _) => StopPulse(fe, state.MaxOpacity);
            state.UnloadedHandler = onUnloaded;
            fe.Unloaded += onUnloaded;
        }

        double mult = ThemeManager.AnimationMultiplier;
        if (mult <= 0.01)
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Opacity = maxOpacity;
            return;
        }
        ApplyPulseAnimation(element, minOpacity, maxOpacity, ms, mult);
    }

    private static void ApplyPulseAnimation(UIElement element, double minOpacity, double maxOpacity, int ms, double mult)
    {
        var anim = new DoubleAnimation(minOpacity, maxOpacity, TimeSpan.FromMilliseconds(Math.Max(120, ms * mult)))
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
        if (PulseStates.TryGetValue(element, out var state))
        {
            state.Active = false;
            if (element is FrameworkElement fe && state.UnloadedHandler != null)
            {
                fe.Unloaded -= state.UnloadedHandler;
                state.UnloadedHandler = null;
            }
        }
        element.BeginAnimation(UIElement.OpacityProperty, null);
        element.Opacity = opacity;
    }

    public static void ResetProgress(ProgressBar bar, double value = 0)
    {
        bar.BeginAnimation(RangeBase.ValueProperty, null);
        bar.Value = value;
    }

    public static void AnimateProgress(ProgressBar bar, double toValue, int ms = 260)
    {
        double mult = ThemeManager.AnimationMultiplier;
        if (mult <= 0.01)
        {
            bar.BeginAnimation(RangeBase.ValueProperty, null);
            bar.Value = toValue;
            return;
        }
        var anim = new DoubleAnimation(toValue, TimeSpan.FromMilliseconds(ms * mult))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Timeline.SetDesiredFrameRate(anim, 120);
        bar.BeginAnimation(RangeBase.ValueProperty, anim);
    }

    private static void OnButtonMotionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ButtonBase btn) return;
        var mode = (e.NewValue as string ?? "none").Trim().ToLowerInvariant();
        var state = ButtonMotionStates.GetOrCreateValue(btn);
        state.Mode = mode;

        if (mode == "none")
        {
            UpdateButtonMotionVisual(btn, state, immediate: true);
            return;
        }

        if (state.Attached)
        {
            UpdateButtonMotionVisual(btn, state, immediate: ThemeManager.AnimationMultiplier <= 0.01);
            return;
        }

        state.Attached = true;
        RegisterWeak(TrackedButtons, btn);

        btn.MouseEnter += (_, _) =>
        {
            state.IsHovered = true;
            UpdateButtonMotionVisual(btn, state, immediate: false);
        };
        btn.MouseLeave += (_, _) =>
        {
            state.IsHovered = false;
            state.IsPressed = false;
            UpdateButtonMotionVisual(btn, state, immediate: false);
        };
        btn.PreviewMouseLeftButtonDown += (_, _) =>
        {
            state.IsPressed = true;
            UpdateButtonMotionVisual(btn, state, immediate: false);
        };
        btn.PreviewMouseLeftButtonUp += (_, _) =>
        {
            state.IsPressed = false;
            UpdateButtonMotionVisual(btn, state, immediate: false);
        };
        btn.LostMouseCapture += (_, _) =>
        {
            state.IsPressed = false;
            if (!btn.IsMouseOver) state.IsHovered = false;
            UpdateButtonMotionVisual(btn, state, immediate: false);
        };
        btn.IsEnabledChanged += (_, _) =>
        {
            if (!btn.IsEnabled)
            {
                state.IsPressed = false;
                state.IsHovered = false;
            }
            UpdateButtonMotionVisual(btn, state, immediate: !btn.IsEnabled);
        };
        btn.IsVisibleChanged += (_, _) =>
        {
            if (!btn.IsVisible)
            {
                state.IsPressed = false;
                state.IsHovered = false;
                UpdateButtonMotionVisual(btn, state, immediate: true);
            }
        };
        btn.Unloaded += (_, _) =>
        {
            state.IsPressed = false;
            state.IsHovered = false;
            UpdateButtonMotionVisual(btn, state, immediate: true);
        };
        btn.Loaded += (_, _) =>
        {
            state.IsPressed = false;
            state.IsHovered = btn.IsMouseOver;
            UpdateButtonMotionVisual(btn, state, immediate: true);
        };
    }

    private static void UpdateButtonMotionVisual(ButtonBase btn, ButtonMotionState state, bool immediate)
    {
        if (btn.Template == null) return;
        if (VisualTreeHelper.GetChildrenCount(btn) == 0 && !btn.ApplyTemplate()) return;

        double mult = ThemeManager.AnimationMultiplier;
        bool active = btn.IsEnabled && btn.IsVisible && btn.IsLoaded && mult > 0.01 && state.Mode != "none";
        bool forceImmediate = immediate || !active;

        if (state.Mode == "nav")
        {
            var navSlide = btn.Template.FindName("navSlide", btn) as TranslateTransform;
            if (navSlide == null) return;

            double targetX = active && state.IsHovered ? 3.0 : 0.0;
            if (forceImmediate)
            {
                navSlide.BeginAnimation(TranslateTransform.XProperty, null);
                navSlide.X = targetX;
                return;
            }
            int ms = targetX > 0 ? 140 : 160;
            var anim = new DoubleAnimation(targetX, TimeSpan.FromMilliseconds(ms * mult))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Timeline.SetDesiredFrameRate(anim, 120);
            navSlide.BeginAnimation(TranslateTransform.XProperty, anim);
            return;
        }

        ScaleTransform? bdScale = btn.Template.FindName("bdScale", btn) as ScaleTransform;
        if (bdScale == null && state.Mode == "icon")
        {
            if (btn.RenderTransform is ScaleTransform existingScale && !existingScale.IsFrozen)
            {
                bdScale = existingScale;
            }
            else
            {
                bdScale = new ScaleTransform(1.0, 1.0);
                btn.RenderTransformOrigin = new Point(0.5, 0.5);
                btn.RenderTransform = bdScale;
            }
        }
        if (bdScale == null) return;

        (double hoverScale, double pressScale, int enterMs, int leaveMs) = state.Mode switch
        {
            "primary" => (1.016, 0.965, 140, 160),
            "icon" => (1.10, 0.92, 120, 140),
            _ => (1.012, 0.975, 120, 140) // "ghost"
        };

        double targetScale = 1.0;
        int durMs = leaveMs;
        if (active)
        {
            if (state.IsPressed && state.IsHovered)
            {
                targetScale = pressScale;
                durMs = 70;
            }
            else if (state.IsHovered)
            {
                targetScale = hoverScale;
                durMs = enterMs;
            }
        }

        if (forceImmediate)
        {
            bdScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            bdScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            bdScale.ScaleX = targetScale;
            bdScale.ScaleY = targetScale;
            return;
        }

        var dur = TimeSpan.FromMilliseconds(durMs * mult);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var sx = new DoubleAnimation(targetScale, dur) { EasingFunction = ease };
        var sy = new DoubleAnimation(targetScale, dur) { EasingFunction = ease };
        Timeline.SetDesiredFrameRate(sx, 120);
        Timeline.SetDesiredFrameRate(sy, 120);
        bdScale.BeginAnimation(ScaleTransform.ScaleXProperty, sx);
        bdScale.BeginAnimation(ScaleTransform.ScaleYProperty, sy);
    }
}
