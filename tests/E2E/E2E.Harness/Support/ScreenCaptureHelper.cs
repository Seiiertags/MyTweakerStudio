using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace E2E.Harness.Support;

public sealed record CapturedImage(int Width, int Height, byte[] BgraPixels, string FilePath);
public sealed record ImageDiff(double ChangedPixelRatio, double MeanChannelDelta, int ComparedPixels);
public sealed record RegionColor(double R, double G, double B);

public static class ScreenCaptureHelper
{
    private const uint PW_RENDERFULLCONTENT = 0x00000002;
    private const uint SRCCOPY = 0x00CC0020;
    private const uint DIB_RGB_COLORS = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public uint bmiColors;
    }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint hWnd, out RECT lpRect);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PrintWindow(nint hwnd, nint hdcBlt, uint nFlags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint GetDC(nint hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint hWnd, nint hDC);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleDC(nint hdc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(nint hdc);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleBitmap(nint hdc, int cx, int cy);

    [DllImport("gdi32.dll")]
    private static extern nint SelectObject(nint hdc, nint h);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint ho);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool BitBlt(nint hdc, int x, int y, int cx, int cy, nint hdcSrc, int x1, int y1, uint rop);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(nint hdc, nint hbm, uint start, uint cLines, byte[] lpvBits, ref BITMAPINFO lpbmi, uint usage);

    public static CapturedImage CaptureWindowPng(nint hwnd, string outputPath)
    {
        if (hwnd == nint.Zero)
            throw new ArgumentException("Window handle cannot be zero.", nameof(hwnd));

        if (!GetWindowRect(hwnd, out var rect))
            throw new InvalidOperationException($"GetWindowRect failed for hwnd 0x{hwnd:X}.");

        int width = Math.Max(1, rect.Right - rect.Left);
        int height = Math.Max(1, rect.Bottom - rect.Top);

        nint screenDc = nint.Zero;
        nint memDc = nint.Zero;
        nint hBitmap = nint.Zero;
        nint oldObj = nint.Zero;
        var pixels = new byte[width * height * 4];

        try
        {
            screenDc = GetDC(nint.Zero);
            if (screenDc == nint.Zero)
                throw new InvalidOperationException("GetDC(NULL) returned zero.");

            memDc = CreateCompatibleDC(screenDc);
            hBitmap = CreateCompatibleBitmap(screenDc, width, height);
            if (memDc == nint.Zero || hBitmap == nint.Zero)
                throw new InvalidOperationException("Failed to allocate compatible DC/bitmap for capture.");

            oldObj = SelectObject(memDc, hBitmap);

            bool captured = PrintWindow(hwnd, memDc, PW_RENDERFULLCONTENT);
            if (!captured)
                captured = PrintWindow(hwnd, memDc, 0);

            if (!captured)
            {
                captured = BitBlt(memDc, 0, 0, width, height, screenDc, rect.Left, rect.Top, SRCCOPY);
            }

            if (!captured)
            {
                int lastErr = Marshal.GetLastWin32Error();
                throw new InvalidOperationException($"Both PrintWindow and BitBlt failed for hwnd 0x{hwnd:X} (Win32={lastErr}).");
            }

            var bmi = new BITMAPINFO
            {
                bmiHeader = new BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = width,
                    biHeight = -height, // top-down BGRA
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0, // BI_RGB
                    biSizeImage = (uint)pixels.Length
                }
            };

            int scanLines = GetDIBits(memDc, hBitmap, 0, (uint)height, pixels, ref bmi, DIB_RGB_COLORS);
            if (scanLines == 0)
                throw new InvalidOperationException($"GetDIBits failed for hwnd 0x{hwnd:X}.");
        }
        finally
        {
            if (oldObj != nint.Zero && memDc != nint.Zero) SelectObject(memDc, oldObj);
            if (hBitmap != nint.Zero) DeleteObject(hBitmap);
            if (memDc != nint.Zero) DeleteDC(memDc);
            if (screenDc != nint.Zero) ReleaseDC(nint.Zero, screenDc);
        }

        // Ensure opaque alpha for PNG inspection when GDI leaves alpha=0 on some pixels.
        for (int i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] == 0)
                pixels[i] = 255;
        }

        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var fs = File.Create(outputPath))
        {
            encoder.Save(fs);
        }

        return new CapturedImage(width, height, pixels, outputPath);
    }

    public static ImageDiff CompareImages(CapturedImage a, CapturedImage b, int channelTolerance = 8)
    {
        int w = Math.Min(a.Width, b.Width);
        int h = Math.Min(a.Height, b.Height);
        if (w <= 0 || h <= 0)
            return new ImageDiff(0, 0, 0);

        int changed = 0;
        double sumDelta = 0;
        int total = w * h;

        for (int y = 0; y < h; y++)
        {
            int rowA = y * a.Width * 4;
            int rowB = y * b.Width * 4;
            for (int x = 0; x < w; x++)
            {
                int idxA = rowA + x * 4;
                int idxB = rowB + x * 4;
                int db = Math.Abs(a.BgraPixels[idxA] - b.BgraPixels[idxB]);
                int dg = Math.Abs(a.BgraPixels[idxA + 1] - b.BgraPixels[idxB + 1]);
                int dr = Math.Abs(a.BgraPixels[idxA + 2] - b.BgraPixels[idxB + 2]);
                double avg = (db + dg + dr) / 3.0;
                sumDelta += avg;
                if (db > channelTolerance || dg > channelTolerance || dr > channelTolerance)
                    changed++;
            }
        }

        return new ImageDiff(changed / (double)total, sumDelta / total, total);
    }

    public static RegionColor AverageRegionColor(CapturedImage img, double xFrac, double yFrac, double wFrac, double hFrac)
    {
        int x0 = Math.Clamp((int)(img.Width * xFrac), 0, img.Width - 1);
        int y0 = Math.Clamp((int)(img.Height * yFrac), 0, img.Height - 1);
        int x1 = Math.Clamp((int)(img.Width * (xFrac + wFrac)), x0 + 1, img.Width);
        int y1 = Math.Clamp((int)(img.Height * (yFrac + hFrac)), y0 + 1, img.Height);

        double r = 0, g = 0, b = 0;
        long count = 0;

        for (int y = y0; y < y1; y++)
        {
            int row = y * img.Width * 4;
            for (int x = x0; x < x1; x++)
            {
                int idx = row + x * 4;
                b += img.BgraPixels[idx];
                g += img.BgraPixels[idx + 1];
                r += img.BgraPixels[idx + 2];
                count++;
            }
        }

        if (count == 0) return new RegionColor(0, 0, 0);
        return new RegionColor(r / count, g / count, b / count);
    }

    public static bool HasNonUniformContent(CapturedImage img)
    {
        if (img.BgraPixels.Length < 8) return false;
        byte b0 = img.BgraPixels[0], g0 = img.BgraPixels[1], r0 = img.BgraPixels[2];
        int step = Math.Max(4, (img.Width * img.Height / 400) * 4);
        int distinct = 0;

        for (int i = 0; i + 3 < img.BgraPixels.Length; i += step)
        {
            if (Math.Abs(img.BgraPixels[i] - b0) > 6 ||
                Math.Abs(img.BgraPixels[i + 1] - g0) > 6 ||
                Math.Abs(img.BgraPixels[i + 2] - r0) > 6)
            {
                distinct++;
                if (distinct >= 5) return true;
            }
        }

        return false;
    }
}
