using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using WinTweakStudio.Themes;

namespace WinTweakStudio.Controls;

/// <summary>
/// Lightweight, click-through holiday overlay (garland + gently falling snowflakes)
/// active only when the "new-year" theme is selected.
/// </summary>
public sealed class NewYearOverlay : Grid
{
    private sealed class Flake
    {
        public required UIElement Visual;
        public required TranslateTransform Translate;
        public required RotateTransform Rotate;
        public double X;
        public double Y;
        public double SpeedY;
        public double DriftAmp;
        public double DriftFreq;
        public double Phase;
        public double RotSpeed;
        public double BaseOpacity;
        public double Size;
    }

    private sealed class Bulb
    {
        public required Ellipse Core;
        public required Ellipse Halo;
        public int Group;
        public double Phase;
    }

    private static readonly Color[] BulbPalette =
    [
        Color.FromRgb(0xF5, 0xC4, 0x51), // warm gold
        Color.FromRgb(0xE6, 0x39, 0x46), // holiday ruby
        Color.FromRgb(0x34, 0xD3, 0x99), // pine emerald
        Color.FromRgb(0x7D, 0xD3, 0xFC), // frost blue
    ];

    private readonly Canvas _snowCanvas = new() { IsHitTestVisible = false, ClipToBounds = true };
    private readonly Canvas _garlandCanvas = new() { IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Top, Height = 56, ClipToBounds = true };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly List<Flake> _flakes = [];
    private readonly List<Bulb> _bulbs = [];
    private readonly Random _rng = new(2026);
    private double _elapsed;
    private double _lastWidth;
    private double _lastHeight;
    private Window? _hostWindow;
    private bool _snowInitialized;

    public NewYearOverlay()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        Visibility = Visibility.Collapsed;

        Children.Add(_snowCanvas);
        Children.Add(_garlandCanvas);

        _timer.Tick += OnTick;
        ThemeManager.ThemeApplied += OnThemeOrStateChanged;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        SizeChanged += OnOverlaySizeChanged;
    }

    public void AttachWindow(Window window)
    {
        if (_hostWindow != null)
        {
            _hostWindow.StateChanged -= OnWindowStateChanged;
            _hostWindow.IsVisibleChanged -= OnWindowVisibilityChanged;
        }
        _hostWindow = window;
        _hostWindow.StateChanged += OnWindowStateChanged;
        _hostWindow.IsVisibleChanged += OnWindowVisibilityChanged;
        SyncActiveState();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_hostWindow == null && Window.GetWindow(this) is Window w)
            AttachWindow(w);
        SyncActiveState();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _timer.Stop();
    }

    private void OnWindowStateChanged(object? sender, EventArgs e) => SyncActiveState();
    private void OnWindowVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e) => SyncActiveState();

    private void OnThemeOrStateChanged()
    {
        if (!Dispatcher.CheckAccess())
        {
            if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
            Dispatcher.BeginInvoke(OnThemeOrStateChanged);
            return;
        }
        SyncActiveState();
    }

    private void OnOverlaySizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (Math.Abs(e.NewSize.Width - _lastWidth) < 2 && Math.Abs(e.NewSize.Height - _lastHeight) < 2)
            return;
        _lastWidth = e.NewSize.Width;
        _lastHeight = e.NewSize.Height;

        if (Visibility == Visibility.Visible)
        {
            RebuildGarland(_lastWidth);
            EnsureSnowflakes(_lastWidth, _lastHeight);
        }
    }

    private void SyncActiveState()
    {
        bool isHoliday = string.Equals(ThemeManager.ActiveThemeId, "new-year", StringComparison.OrdinalIgnoreCase);
        if (!isHoliday)
        {
            _timer.Stop();
            Visibility = Visibility.Collapsed;
            return;
        }

        Visibility = Visibility.Visible;
        double w = ActualWidth > 10 ? ActualWidth : (_hostWindow?.ActualWidth > 10 ? _hostWindow.ActualWidth : 1360);
        double h = ActualHeight > 10 ? ActualHeight : (_hostWindow?.ActualHeight > 10 ? _hostWindow.ActualHeight : 860);
        _lastWidth = w;
        _lastHeight = h;

        if (_bulbs.Count == 0 || Math.Abs(_garlandCanvas.ActualWidth - w) > 8)
            RebuildGarland(w);
        EnsureSnowflakes(w, h);

        bool canAnimate = ThemeManager.AnimationMultiplier > 0.01
            && IsVisible
            && (_hostWindow == null || (_hostWindow.IsVisible && _hostWindow.WindowState != WindowState.Minimized));

        if (canAnimate)
        {
            if (!_timer.IsEnabled) _timer.Start();
        }
        else
        {
            _timer.Stop();
            // Keep bulbs softly lit in static mode when animations are disabled
            foreach (var b in _bulbs)
            {
                b.Core.Opacity = 0.92;
                b.Halo.Opacity = 0.30;
            }
        }
    }

    private void RebuildGarland(double width)
    {
        _garlandCanvas.Children.Clear();
        _bulbs.Clear();
        if (width < 120) return;

        // Leave a little breathing room near the far-right window caption buttons
        double spanWidth = width;
        double segTarget = 165;
        int segments = Math.Max(4, (int)Math.Round(spanWidth / segTarget));
        double segW = spanWidth / segments;

        var wireGeo = new PathGeometry();
        var bulbPositions = new List<(double X, double Y)>();

        for (int s = 0; s < segments; s++)
        {
            double x0 = s * segW;
            double x2 = x0 + segW;
            double xm = x0 + segW * 0.5;
            double yTop = 1.5;
            double ySag = (s % 2 == 0) ? 20.0 : 25.0;

            var fig = new PathFigure { StartPoint = new Point(x0, yTop), IsClosed = false };
            fig.Segments.Add(new QuadraticBezierSegment(new Point(xm, ySag), new Point(x2, yTop), true));
            wireGeo.Figures.Add(fig);

            // Place 3 evenly spaced bulbs along each swag curve
            foreach (double t in new[] { 0.24, 0.50, 0.76 })
            {
                double omt = 1.0 - t;
                double bx = omt * omt * x0 + 2 * omt * t * xm + t * t * x2;
                double by = omt * omt * yTop + 2 * omt * t * ySag + t * t * yTop;
                // Avoid crowding the window caption buttons (top-right ~130px)
                if (bx > width - 128) continue;
                bulbPositions.Add((bx, by));
            }
        }

        var wireBrush = new SolidColorBrush(Color.FromArgb(165, 0x24, 0x3D, 0x39));
        wireBrush.Freeze();
        _garlandCanvas.Children.Add(new Path
        {
            Data = wireGeo,
            Stroke = wireBrush,
            StrokeThickness = 1.4,
            IsHitTestVisible = false
        });

        var capBrush = new SolidColorBrush(Color.FromArgb(220, 0x2D, 0x4A, 0x45));
        capBrush.Freeze();

        for (int i = 0; i < bulbPositions.Count; i++)
        {
            var (bx, by) = bulbPositions[i];
            var col = BulbPalette[i % BulbPalette.Length];

            var haloBrush = new RadialGradientBrush(
                Color.FromArgb(165, col.R, col.G, col.B),
                Color.FromArgb(0, col.R, col.G, col.B));
            haloBrush.Freeze();

            var coreBrush = new SolidColorBrush(Color.FromArgb(245, col.R, col.G, col.B));
            coreBrush.Freeze();

            var halo = new Ellipse { Width = 20, Height = 20, Fill = haloBrush, Opacity = 0.34, IsHitTestVisible = false };
            Canvas.SetLeft(halo, bx - 10);
            Canvas.SetTop(halo, by - 3);
            _garlandCanvas.Children.Add(halo);

            var cap = new Rectangle { Width = 4, Height = 3.2, RadiusX = 1, RadiusY = 1, Fill = capBrush, IsHitTestVisible = false };
            Canvas.SetLeft(cap, bx - 2);
            Canvas.SetTop(cap, by - 0.5);
            _garlandCanvas.Children.Add(cap);

            var core = new Ellipse { Width = 6.5, Height = 8.2, Fill = coreBrush, Opacity = 0.94, IsHitTestVisible = false };
            Canvas.SetLeft(core, bx - 3.25);
            Canvas.SetTop(core, by + 2.2);
            _garlandCanvas.Children.Add(core);

            _bulbs.Add(new Bulb
            {
                Core = core,
                Halo = halo,
                Group = i % 2,
                Phase = i * 0.65
            });
        }
    }

    private void EnsureSnowflakes(double width, double height)
    {
        if (width < 40 || height < 40) return;

        if (_snowInitialized)
        {
            foreach (var f in _flakes)
            {
                if (f.X > width) f.X = _rng.NextDouble() * width;
                if (f.Y > height) f.Y = _rng.NextDouble() * height;
                f.Translate.X = f.X;
                f.Translate.Y = f.Y;
            }
            return;
        }

        _snowInitialized = true;
        _snowCanvas.Children.Clear();
        _flakes.Clear();

        var snowGeo = Application.Current?.TryFindResource("IconSnowflake") as Geometry;
        var flakeBrush = new SolidColorBrush(Color.FromRgb(0xF0, 0xF9, 0xFF));
        flakeBrush.Freeze();

        const int flakeCount = 28;
        for (int i = 0; i < flakeCount; i++)
        {
            bool isStar = (i % 3 != 0) && snowGeo != null;
            double size = isStar ? 7.0 + _rng.NextDouble() * 6.5 : 3.2 + _rng.NextDouble() * 3.0;
            double baseOpacity = isStar ? 0.22 + _rng.NextDouble() * 0.28 : 0.16 + _rng.NextDouble() * 0.24;

            var tr = new TranslateTransform();
            var rot = new RotateTransform(0, size * 0.5, size * 0.5);
            var tg = new TransformGroup();
            tg.Children.Add(rot);
            tg.Children.Add(tr);

            UIElement visual;
            if (isStar)
            {
                visual = new Path
                {
                    Data = snowGeo,
                    Width = size,
                    Height = size,
                    Stretch = Stretch.Uniform,
                    Stroke = flakeBrush,
                    StrokeThickness = 1.2,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    Opacity = baseOpacity,
                    RenderTransform = tg,
                    IsHitTestVisible = false
                };
            }
            else
            {
                visual = new Ellipse
                {
                    Width = size,
                    Height = size,
                    Fill = flakeBrush,
                    Opacity = baseOpacity,
                    RenderTransform = tg,
                    IsHitTestVisible = false
                };
            }

            double x = _rng.NextDouble() * width;
            double y = _rng.NextDouble() * height;
            tr.X = x;
            tr.Y = y;

            _snowCanvas.Children.Add(visual);
            _flakes.Add(new Flake
            {
                Visual = visual,
                Translate = tr,
                Rotate = rot,
                X = x,
                Y = y,
                SpeedY = 18.0 + _rng.NextDouble() * 26.0,
                DriftAmp = 8.0 + _rng.NextDouble() * 14.0,
                DriftFreq = 0.55 + _rng.NextDouble() * 0.75,
                Phase = _rng.NextDouble() * Math.PI * 2.0,
                RotSpeed = (_rng.NextDouble() - 0.5) * 48.0,
                BaseOpacity = baseOpacity,
                Size = size
            });
        }
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (Visibility != Visibility.Visible || ThemeManager.AnimationMultiplier <= 0.01)
        {
            _timer.Stop();
            return;
        }

        double speedScale = ThemeManager.AnimationMultiplier < 0.7 ? 1.35 : 1.0;
        double dt = 0.033 * speedScale;
        _elapsed += dt;

        // Soft garland shimmer
        for (int i = 0; i < _bulbs.Count; i++)
        {
            var b = _bulbs[i];
            double wave = 0.5 + 0.5 * Math.Sin(_elapsed * 2.1 + b.Phase + b.Group * Math.PI);
            b.Core.Opacity = 0.55 + 0.45 * wave;
            b.Halo.Opacity = 0.14 + 0.34 * wave;
        }

        // Gently drifting snowflakes
        double w = _lastWidth > 10 ? _lastWidth : 1360;
        double h = _lastHeight > 10 ? _lastHeight : 860;
        for (int i = 0; i < _flakes.Count; i++)
        {
            var f = _flakes[i];
            f.Y += f.SpeedY * dt;
            if (f.Y > h + f.Size + 8)
            {
                f.Y = -f.Size - 6;
                f.X = _rng.NextDouble() * w;
            }
            double swayX = f.X + Math.Sin(_elapsed * f.DriftFreq + f.Phase) * f.DriftAmp;
            f.Translate.X = swayX;
            f.Translate.Y = f.Y;
            f.Rotate.Angle = (f.Rotate.Angle + f.RotSpeed * dt) % 360.0;
        }
    }
}
