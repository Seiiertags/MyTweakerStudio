using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using WinTweakStudio.Models;

namespace WinTweakStudio.Themes;

public sealed record ThemePreset(
    string Id,
    string Name,
    bool IsLight,
    string BgHex,
    string SideHex,
    string PanelHex,
    string CardHex,
    string BorderHex,
    string TextHex,
    string MutedHex,
    string DefaultAccentHex);

public static class ThemeManager
{
    public static readonly IReadOnlyList<ThemePreset> Presets =
    [
        new("obsidian-violet", "Obsidian Violet", false, "#0D1017", "#121621", "#171C2A", "#1B2131", "#2D364D", "#F3F5FB", "#94A0B8", "#A58BFF"),
        new("cyber-cyan", "Cyber Cyan", false, "#07111A", "#0B1926", "#102334", "#142B40", "#224666", "#ECF7FF", "#87ACC9", "#38BDF8"),
        new("emerald-matrix", "Emerald Matrix", false, "#07130E", "#0B1C15", "#10271E", "#143025", "#234F3E", "#ECFEF5", "#86B8A3", "#34D399"),
        new("crimson-pro", "Crimson Core", false, "#160A0F", "#1F0E15", "#29131C", "#321823", "#52283A", "#FFF1F3", "#C295A3", "#FB7185"),
        new("amber-gold", "Amber Carbon", false, "#141109", "#1C170C", "#241E11", "#2C2415", "#4D3E23", "#FEF9EE", "#BAA989", "#FBBF24"),
        new("frost-light", "Frost Light", true, "#EEF2F8", "#E3E9F3", "#FFFFFF", "#FFFFFF", "#CBD5E1", "#0F172A", "#475569", "#6D5DF6"),
    ];

    public static double AnimationMultiplier { get; private set; } = 1.0;
    public static event Action? ThemeApplied;

    private static string? _lastSignature;
    private static string? _lastDwmSig;

    public static (string HeroTitle, string HeroBadge) ActiveHudOverrides { get; private set; } = ("", "");

    public static void Apply(AppCustomization baseCfg, Window? window = null, IEnumerable<WorkshopMod>? mods = null, bool force = false)
    {
        var activeAppMods = mods?.Where(m => m.Enabled && m.Kind == "app_mod").ToList() ?? [];

        string themeId = baseCfg.ThemeId;
        string accentHex = baseCfg.AccentHex;
        int radius = baseCfg.CornerRadius;
        string animSpeed = baseCfg.AnimationSpeed;
        string heroTitle = "";
        string heroBadge = "";

        foreach (var m in activeAppMods)
        {
            if (!string.IsNullOrWhiteSpace(m.ThemeOverride)) themeId = m.ThemeOverride;
            if (!string.IsNullOrWhiteSpace(m.AccentOverride)) accentHex = m.AccentOverride;
            if (m.CornerRadiusOverride.HasValue) radius = (int)m.CornerRadiusOverride.Value;
            if (!string.IsNullOrWhiteSpace(m.AnimationSpeedOverride)) animSpeed = m.AnimationSpeedOverride;
            if (!string.IsNullOrWhiteSpace(m.HeroTitleOverride)) heroTitle = m.HeroTitleOverride;
            if (!string.IsNullOrWhiteSpace(m.HeroBadgeOverride)) heroBadge = m.HeroBadgeOverride;
        }
        ActiveHudOverrides = (heroTitle, heroBadge);

        var customOverrideMod = activeAppMods.LastOrDefault(m =>
            m.SettingsValues != null && m.SettingsValues.ContainsKey("bg_hex"));

        var customSig = customOverrideMod == null
            ? ""
            : string.Join(",", customOverrideMod.SettingsValues.OrderBy(k => k.Key).Select(k => $"{k.Key}={k.Value}"));

        var sig = $"{themeId}|{accentHex}|{baseCfg.Backdrop}|{radius}|{baseCfg.Density}|{animSpeed}|{baseCfg.CardOpacity}|{customSig}";
        if (!force && sig == _lastSignature && window == null)
        {
            return;
        }
        _lastSignature = sig;

        var preset = Presets.FirstOrDefault(p => p.Id == themeId) ?? Presets[0];
        if (customOverrideMod != null)
        {
            var sv = customOverrideMod.SettingsValues;
            bool isLight = sv.TryGetValue("is_light", out var lv) && lv.Equals("true", StringComparison.OrdinalIgnoreCase);
            preset = new ThemePreset(
                customOverrideMod.Id,
                customOverrideMod.Name,
                isLight,
                sv.GetValueOrDefault("bg_hex", preset.BgHex),
                sv.GetValueOrDefault("side_hex", preset.SideHex),
                sv.GetValueOrDefault("panel_hex", preset.PanelHex),
                sv.GetValueOrDefault("card_hex", preset.CardHex),
                sv.GetValueOrDefault("border_hex", preset.BorderHex),
                sv.GetValueOrDefault("text_hex", preset.TextHex),
                sv.GetValueOrDefault("muted_hex", preset.MutedHex),
                string.IsNullOrWhiteSpace(accentHex) ? preset.DefaultAccentHex : accentHex);
        }
        var accent = ParseColor(accentHex, ParseColor(preset.DefaultAccentHex, Colors.MediumPurple));
        var bg = ParseColor(preset.BgHex, Colors.Black);
        var side = ParseColor(preset.SideHex, Colors.Black);
        var panel = ParseColor(preset.PanelHex, Colors.Black);
        var card = ParseColor(preset.CardHex, Colors.Black);
        var border = ParseColor(preset.BorderHex, Colors.Gray);
        var text = ParseColor(preset.TextHex, Colors.White);
        var muted = ParseColor(preset.MutedHex, Colors.LightGray);

        byte cardAlpha = (byte)Math.Clamp((int)(baseCfg.CardOpacity / 100.0 * 255), 140, 255);
        byte bgAlpha = baseCfg.Backdrop == "solid" ? (byte)255 : (byte)(preset.IsLight ? 236 : 226);
        byte sideAlpha = baseCfg.Backdrop == "solid" ? (byte)255 : (byte)(preset.IsLight ? 242 : 234);

        var res = Application.Current.Resources;
        res["BgBrush"] = Freeze(Color.FromArgb(bgAlpha, bg.R, bg.G, bg.B));
        res["SideBrush"] = Freeze(Color.FromArgb(sideAlpha, side.R, side.G, side.B));
        res["PanelBrush"] = Freeze(Color.FromArgb(cardAlpha, panel.R, panel.G, panel.B));
        res["CardBrush"] = Freeze(Color.FromArgb(cardAlpha, card.R, card.G, card.B));
        res["CardHoverBrush"] = Freeze(Blend(card, accent, preset.IsLight ? 0.09 : 0.16, cardAlpha));
        res["BorderBrushKey"] = Freeze(border);
        res["TextBrush"] = Freeze(text);
        res["MutedBrush"] = Freeze(muted);

        res["AccentBrush"] = Freeze(accent);
        res["AccentSoftBrush"] = Freeze(Color.FromArgb(preset.IsLight ? (byte)32 : (byte)44, accent.R, accent.G, accent.B));
        res["AccentBorderBrush"] = Freeze(Color.FromArgb(165, accent.R, accent.G, accent.B));

        var glassBorder = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1)
        };
        if (preset.IsLight)
        {
            glassBorder.GradientStops.Add(new GradientStop(Color.FromArgb(95, accent.R, accent.G, accent.B), 0.0));
            glassBorder.GradientStops.Add(new GradientStop(Color.FromArgb(180, border.R, border.G, border.B), 1.0));
        }
        else
        {
            glassBorder.GradientStops.Add(new GradientStop(Color.FromArgb(52, 255, 255, 255), 0.0));
            glassBorder.GradientStops.Add(new GradientStop(Color.FromArgb(20, 255, 255, 255), 0.45));
            glassBorder.GradientStops.Add(new GradientStop(Color.FromArgb(95, border.R, border.G, border.B), 1.0));
        }
        glassBorder.Freeze();
        res["GlassBorderBrush"] = glassBorder;

        var green = preset.IsLight ? ParseColor("#059669", Colors.Green) : ParseColor("#5CDAA9", Colors.LightGreen);
        var amber = preset.IsLight ? ParseColor("#D97706", Colors.Orange) : ParseColor("#F7C065", Colors.Gold);
        var red = preset.IsLight ? ParseColor("#E11D48", Colors.Red) : ParseColor("#FF7184", Colors.Salmon);

        res["SuccessBrush"] = Freeze(green);
        res["SuccessSoftBrush"] = Freeze(Color.FromArgb(34, green.R, green.G, green.B));
        res["WarningBrush"] = Freeze(amber);
        res["WarningSoftBrush"] = Freeze(Color.FromArgb(34, amber.R, amber.G, amber.B));
        res["DangerBrush"] = Freeze(red);
        res["DangerSoftBrush"] = Freeze(Color.FromArgb(34, red.R, red.G, red.B));

        int r = Math.Clamp(radius, 0, 20);
        res["GlobalCornerRadius"] = new CornerRadius(r);
        res["SmallCornerRadius"] = new CornerRadius(Math.Max(4, r - 4));
        res["CardPadding"] = baseCfg.Density == "compact" ? new Thickness(12, 10, 12, 10) : new Thickness(16, 14, 16, 14);
        res["CardMargin"] = baseCfg.Density == "compact" ? new Thickness(0, 0, 8, 8) : new Thickness(0, 0, 12, 12);

        AnimationMultiplier = animSpeed switch
        {
            "off" => 0.0,
            "fast" => 0.45,
            _ => 1.0
        };
        res["AnimDuration"] = new Duration(TimeSpan.FromMilliseconds(240 * AnimationMultiplier));
        res["AnimDurationFast"] = new Duration(TimeSpan.FromMilliseconds(140 * AnimationMultiplier));

        if (window != null)
        {
            var dwmSig = $"{baseCfg.Backdrop}|{preset.IsLight}|{accent.R},{accent.G},{accent.B}|{bg.R},{bg.G},{bg.B}";
            if (force || dwmSig != _lastDwmSig)
            {
                _lastDwmSig = dwmSig;
                ApplyWindowBackdrop(window, baseCfg.Backdrop, !preset.IsLight, bg, accent);
            }
        }

        ThemeApplied?.Invoke();
    }

    public static void ApplyWindowBackdrop(Window window, string backdrop, bool darkMode, Color bgColor, Color accentColor)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == nint.Zero) return;

        int build = Environment.OSVersion.Version.Build;
        int dark = darkMode ? 1 : 0;
        DwmSetWindowAttribute(hwnd, 20 /* DWMWA_USE_IMMERSIVE_DARK_MODE */, ref dark, sizeof(int));

        if (build >= 22000)
        {
            int corner = 2; // DWMWCP_ROUND
            DwmSetWindowAttribute(hwnd, 33 /* DWMWA_WINDOW_CORNER_PREFERENCE */, ref corner, sizeof(int));

            int borderRef = accentColor.R | (accentColor.G << 8) | (accentColor.B << 16);
            DwmSetWindowAttribute(hwnd, 34 /* DWMWA_BORDER_COLOR */, ref borderRef, sizeof(int));
        }

        var src = HwndSource.FromHwnd(hwnd);
        if (src?.CompositionTarget != null)
        {
            src.CompositionTarget.BackgroundColor = backdrop == "solid"
                ? bgColor
                : Colors.Transparent;
        }

        if (build >= 22621)
        {
            int type = backdrop switch
            {
                "mica" => 2,
                "acrylic" => 3,
                _ => 1
            };
            DwmSetWindowAttribute(hwnd, 38 /* DWMWA_SYSTEMBACKDROP_TYPE */, ref type, sizeof(int));
        }
    }

    public static Color ParseColor(string? hex, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        try
        {
            return (Color)ColorConverter.ConvertFromString(hex.Trim());
        }
        catch
        {
            return fallback;
        }
    }

    private static SolidColorBrush Freeze(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static Color Blend(Color a, Color b, double ratio, byte alpha)
    {
        byte r = (byte)(a.R + (b.R - a.R) * ratio);
        byte g = (byte)(a.G + (b.G - a.G) * ratio);
        byte bl = (byte)(a.B + (b.B - a.B) * ratio);
        return Color.FromArgb(alpha, r, g, bl);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int attrValue, int attrSize);
}
