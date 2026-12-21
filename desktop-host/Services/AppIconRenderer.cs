using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinTweakStudio.Themes;

namespace WinTweakStudio.Services;

/// <summary>
/// Renders crisp, pixel-aligned, theme-aware MyTweakerStudio application icons at any size
/// and applies them to the window (Window.Icon + WM_SETICON), sidebar brand badge, and system tray.
/// </summary>
public static class AppIconRenderer
{
    private const int WM_SETICON = 0x0080;
    private const int ICON_SMALL = 0;
    private const int ICON_BIG = 1;

    private static string? _lastWindowSig;
    private static nint _currentSmallHIcon;
    private static nint _currentBigHIcon;
    private static BitmapSource? _currentUiIcon;
    private static string? _lastUiSig;

    public static event Action<BitmapSource>? IconUpdated;

    public static BitmapSource? CurrentUiIcon => _currentUiIcon;

    public static (Color BgTop, Color BgBottom, Color Rim, Color Track, Color Accent, Color AccentAlt, Color KnobRing) ResolvePalette(ThemePreset preset, Color accent)
    {
        if (preset.IsLight)
        {
            var top = Blend(Colors.White, ThemeManager.ParseColor(preset.CardHex, Colors.White), 0.35);
            var bot = Blend(ThemeManager.ParseColor(preset.BgHex, Color.FromRgb(235, 240, 248)), accent, 0.08);
            var rim = Color.FromArgb(170, accent.R, accent.G, accent.B);
            var track = Blend(ThemeManager.ParseColor(preset.BorderHex, Colors.LightGray), Colors.Gray, 0.25);
            var alt = Blend(accent, Colors.Black, 0.16);
            return (top, bot, rim, Color.FromArgb(150, track.R, track.G, track.B), accent, alt, Colors.White);
        }
        else
        {
            var baseBg = ThemeManager.ParseColor(preset.BgHex, Color.FromRgb(11, 14, 20));
            var baseCard = ThemeManager.ParseColor(preset.CardHex, Color.FromRgb(23, 29, 43));
            var top = Blend(baseCard, accent, 0.14);
            var bot = Blend(baseBg, Colors.Black, 0.22);
            var rim = Color.FromArgb(145,
                (byte)Math.Min(255, accent.R + 40),
                (byte)Math.Min(255, accent.G + 40),
                (byte)Math.Min(255, accent.B + 40));
            var track = Blend(ThemeManager.ParseColor(preset.BorderHex, Color.FromRgb(56, 68, 92)), Colors.White, 0.14);
            var alt = Blend(accent, Colors.White, 0.22);
            return (top, bot, rim, Color.FromArgb(175, track.R, track.G, track.B), accent, alt, Color.FromRgb(248, 250, 255));
        }
    }

    public static BitmapSource RenderBitmap(ThemePreset preset, Color accent, int pixelSize)
    {
        double s = pixelSize;
        double pad = s * 0.055;
        double radius = s * 0.245;

        double boost = pixelSize switch
        {
            <= 16 => 1.30,
            <= 24 => 1.18,
            <= 32 => 1.08,
            _ => 1.0
        };

        var pal = ResolvePalette(preset, accent);

        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            var rect = new Rect(pad, pad, s - pad * 2, s - pad * 2);
            var bgGrad = new LinearGradientBrush(pal.BgTop, pal.BgBottom, new Point(0, 0), new Point(1, 1));
            bgGrad.Freeze();

            var rimPen = new Pen(new SolidColorBrush(pal.Rim), Math.Max(1.0, s * 0.020 * boost));
            rimPen.Brush.Freeze();
            rimPen.Freeze();

            dc.DrawRoundedRectangle(bgGrad, null, rect, radius, radius);

            // Subtle ambient top-left accent glow inside squircle
            var clipGeo = new RectangleGeometry(rect, radius, radius);
            clipGeo.Freeze();
            dc.PushClip(clipGeo);

            var glowBrush = new RadialGradientBrush(
                Color.FromArgb(preset.IsLight ? (byte)38 : (byte)64, accent.R, accent.G, accent.B),
                Color.FromArgb(0, accent.R, accent.G, accent.B))
            {
                Center = new Point(0.24, 0.18),
                GradientOrigin = new Point(0.24, 0.18),
                RadiusX = 0.65,
                RadiusY = 0.65
            };
            glowBrush.Freeze();
            dc.DrawRectangle(glowBrush, null, rect);

            // Bottom-right soft accent bloom
            var glowBrush2 = new RadialGradientBrush(
                Color.FromArgb(preset.IsLight ? (byte)24 : (byte)42, pal.AccentAlt.R, pal.AccentAlt.G, pal.AccentAlt.B),
                Color.FromArgb(0, pal.AccentAlt.R, pal.AccentAlt.G, pal.AccentAlt.B))
            {
                Center = new Point(0.82, 0.84),
                GradientOrigin = new Point(0.82, 0.84),
                RadiusX = 0.55,
                RadiusY = 0.55
            };
            glowBrush2.Freeze();
            dc.DrawRectangle(glowBrush2, null, rect);

            dc.Pop();

            // Crisp border rim
            double halfPen = rimPen.Thickness / 2.0;
            dc.DrawRoundedRectangle(
                null,
                rimPen,
                new Rect(rect.X + halfPen, rect.Y + halfPen, Math.Max(1, rect.Width - rimPen.Thickness), Math.Max(1, rect.Height - rimPen.Thickness)),
                Math.Max(1, radius - halfPen),
                Math.Max(1, radius - halfPen));

            // 3 Precision Sliders
            double[] xs = [s * 0.30, s * 0.50, s * 0.70];
            double[] kys = [s * 0.39, s * 0.62, s * 0.33];
            double topY = s * 0.225;
            double botY = s * 0.775;
            double trackW = s * 0.072 * boost;
            double knobR = s * 0.098 * boost;
            double innerR = s * 0.043 * boost;

            var trackBrush = new SolidColorBrush(pal.Track);
            trackBrush.Freeze();
            var ringBrush = new SolidColorBrush(pal.KnobRing);
            ringBrush.Freeze();
            var ringStroke = preset.IsLight
                ? new Pen(new SolidColorBrush(Color.FromArgb(65, 0, 0, 0)), Math.Max(0.8, s * 0.012))
                : new Pen(new SolidColorBrush(Color.FromArgb(70, 0, 0, 0)), Math.Max(0.6, s * 0.010));
            ringStroke.Brush.Freeze();
            ringStroke.Freeze();

            Color[] fillColors =
            [
                Blend(pal.Accent, pal.AccentAlt, 0.35),
                pal.Accent,
                Blend(pal.Accent, pal.AccentAlt, 0.65)
            ];

            for (int i = 0; i < 3; i++)
            {
                double x = xs[i];
                double ky = kys[i];
                var fullTrack = new Rect(x - trackW / 2, topY, trackW, botY - topY);
                dc.DrawRoundedRectangle(trackBrush, null, fullTrack, trackW / 2, trackW / 2);

                var fillBrush = new SolidColorBrush(fillColors[i]);
                fillBrush.Freeze();
                var activeTrack = new Rect(x - trackW / 2, ky, trackW, Math.Max(trackW, botY - ky));
                dc.DrawRoundedRectangle(fillBrush, null, activeTrack, trackW / 2, trackW / 2);
            }

            // Knobs on top of tracks
            for (int i = 0; i < 3; i++)
            {
                var center = new Point(xs[i], kys[i]);
                var innerBrush = new SolidColorBrush(fillColors[i]);
                innerBrush.Freeze();
                dc.DrawEllipse(ringBrush, ringStroke, center, knobR, knobR);
                dc.DrawEllipse(innerBrush, null, center, innerR, innerR);
            }
        }

        // Render with slight supersampling for ultra-sharp anti-aliasing
        int renderSize = pixelSize <= 64 ? pixelSize * 2 : pixelSize;
        var rtb = new RenderTargetBitmap(renderSize, renderSize, 96, 96, PixelFormats.Pbgra32);
        var dvScale = dv;
        if (renderSize != pixelSize)
        {
            dv.Transform = new ScaleTransform((double)renderSize / pixelSize, (double)renderSize / pixelSize);
        }
        rtb.Render(dvScale);
        rtb.Freeze();

        if (renderSize != pixelSize)
        {
            var scaled = new TransformedBitmap(rtb, new ScaleTransform((double)pixelSize / renderSize, (double)pixelSize / renderSize));
            scaled.Freeze();
            return scaled;
        }
        return rtb;
    }

    public static void RefreshCachedUiIcon(ThemePreset preset, Color accent)
    {
        var sig = $"{preset.Id}|{accent.R},{accent.G},{accent.B}";
        if (sig == _lastUiSig && _currentUiIcon != null) return;
        _lastUiSig = sig;
        var bmp = RenderBitmap(preset, accent, 128);
        _currentUiIcon = bmp;
        IconUpdated?.Invoke(bmp);
    }

    public static void ApplyToWindow(Window window, ThemePreset preset, Color accent)
    {
        RefreshCachedUiIcon(preset, accent);

        var sig = $"{preset.Id}|{accent.R},{accent.G},{accent.B}";
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd != nint.Zero && sig == _lastWindowSig) return;

        try
        {
            window.Icon = RenderBitmap(preset, accent, 64);
        }
        catch { }

        if (hwnd == nint.Zero) return;
        _lastWindowSig = sig;

        try
        {
            int smW = Math.Max(16, GetSystemMetrics(49 /* SM_CXSMICON */));
            int lgW = Math.Max(32, GetSystemMetrics(11 /* SM_CXICON */));

            var newSmall = CreateHIcon(preset, accent, smW);
            var newBig = CreateHIcon(preset, accent, lgW);

            if (newSmall != nint.Zero)
            {
                SendMessage(hwnd, WM_SETICON, ICON_SMALL, newSmall);
                if (_currentSmallHIcon != nint.Zero) DestroyIcon(_currentSmallHIcon);
                _currentSmallHIcon = newSmall;
            }
            if (newBig != nint.Zero)
            {
                SendMessage(hwnd, WM_SETICON, ICON_BIG, newBig);
                if (_currentBigHIcon != nint.Zero) DestroyIcon(_currentBigHIcon);
                _currentBigHIcon = newBig;
            }
        }
        catch { }
    }

    public static nint CreateHIcon(ThemePreset preset, Color accent, int sizePx)
    {
        var bmp = RenderBitmap(preset, accent, sizePx);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        var pngBytes = ms.ToArray();
        return CreateIconFromResourceEx(pngBytes, (uint)pngBytes.Length, true, 0x00030000, sizePx, sizePx, 0);
    }

    public static byte[] BuildMultiSizeIcoBytes(ThemePreset preset, Color accent, int[]? sizes = null)
    {
        sizes ??= [16, 24, 32, 48, 64, 128, 256];
        var blobs = new List<(int Size, byte[] Data)>(sizes.Length);
        foreach (var sz in sizes)
        {
            var bmp = RenderBitmap(preset, accent, sz);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var ms = new MemoryStream();
            enc.Save(ms);
            blobs.Add((sz, ms.ToArray()));
        }

        using var outMs = new MemoryStream();
        using var bw = new BinaryWriter(outMs);
        bw.Write((ushort)0); // reserved
        bw.Write((ushort)1); // type = icon
        bw.Write((ushort)blobs.Count);

        int offset = 6 + 16 * blobs.Count;
        foreach (var (sz, data) in blobs)
        {
            bw.Write((byte)(sz >= 256 ? 0 : sz));
            bw.Write((byte)(sz >= 256 ? 0 : sz));
            bw.Write((byte)0); // colors
            bw.Write((byte)0); // reserved
            bw.Write((ushort)1); // planes
            bw.Write((ushort)32); // bpp
            bw.Write((uint)data.Length);
            bw.Write((uint)offset);
            offset += data.Length;
        }
        foreach (var (_, data) in blobs)
            bw.Write(data);

        return outMs.ToArray();
    }

    public static void Cleanup()
    {
        if (_currentSmallHIcon != nint.Zero) { DestroyIcon(_currentSmallHIcon); _currentSmallHIcon = nint.Zero; }
        if (_currentBigHIcon != nint.Zero) { DestroyIcon(_currentBigHIcon); _currentBigHIcon = nint.Zero; }
        _lastWindowSig = null;
    }

    private static Color Blend(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Clamp(a.R + (b.R - a.R) * t, 0, 255),
        (byte)Math.Clamp(a.G + (b.G - a.G) * t, 0, 255),
        (byte)Math.Clamp(a.B + (b.B - a.B) * t, 0, 255));

    [DllImport("user32.dll")]
    private static extern nint SendMessage(nint hWnd, int msg, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint hIcon);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll")]
    private static extern nint CreateIconFromResourceEx(
        byte[] presbits, uint dwResSize, bool fIcon, uint dwVer,
        int cxDesired, int cyDesired, uint flags);
}
