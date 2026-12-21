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
        // Flagship default — Obsidian refined with Ритм.exe calm surfaces & contrast hierarchy
        new("obsidian-violet", "Obsidian", false, "#0B0E14", "#0F131C", "#141925", "#171D2B", "#242C3E", "#F1F5F9", "#909DB3", "#8B7CFF"),
        // Ритм.exe themes
        new("slate-dark", "Slate Dark", false, "#0B0F16", "#101620", "#131A26", "#192232", "#232C3D", "#F1F5F9", "#94A3B8", "#3B82F6"),
        new("nord", "Nord", false, "#242933", "#2B313E", "#2E3440", "#353C4A", "#3E4756", "#ECEFF4", "#9AA5B8", "#88C0D0"),
        new("paper", "Paper", true, "#F5EFE4", "#FBF7EF", "#FFFCF6", "#F8F2E6", "#E3D7C3", "#2C241B", "#7C6B58", "#B45309"),
        new("frost-light", "Light", true, "#F4F6FA", "#FFFFFF", "#FFFFFF", "#F8FAFC", "#E2E8F0", "#0F172A", "#64748B", "#2563EB"),
        // Extended accents
        new("cyber-cyan", "Cyber Cyan", false, "#07111A", "#0B1723", "#0F2030", "#13293D", "#1F3E5B", "#ECF7FF", "#87ACC9", "#38BDF8"),
        new("emerald-matrix", "Emerald", false, "#07130E", "#0B1B14", "#10241C", "#142E23", "#214838", "#ECFEF5", "#86B8A3", "#34D399"),
        new("crimson-pro", "Crimson", false, "#14090D", "#1C0D13", "#25111A", "#2E1620", "#4A2435", "#FFF1F3", "#C295A3", "#FB7185"),
        new("amber-gold", "Amber", false, "#120F08", "#19150B", "#221C0F", "#2A2213", "#473920", "#FEF9EE", "#BAA989", "#FBBF24"),
        new("new-year", "New Year", false, "#0C1724", "#101F30", "#132539", "#193049", "#223B56", "#F4F8FC", "#93B0CB", "#EF4444"),
    ];

    public static double AnimationMultiplier { get; private set; } = 1.0;
    public static string ActiveThemeId { get; private set; } = "obsidian-violet";
    public static event Action? ThemeApplied;

    private static string? _lastSignature;
    private static string? _lastDwmSig;

    public static (string HeroTitle, string HeroBadge) ActiveHudOverrides { get; private set; } = ("", "");

    private static FontFamily? _uiFont;
    private static FontFamily? _monoFont;

    public static FontFamily ResolveUiFont()
    {
        if (_uiFont != null) return _uiFont;
        try
        {
            _uiFont = new FontFamily(new Uri("pack://application:,,,/MyTweakerStudio;component/Assets/Fonts/"), "./#Manrope, Segoe UI Variable Text, Segoe UI");
        }
        catch
        {
            _uiFont = new FontFamily("Segoe UI Variable Text, Segoe UI, sans-serif");
        }
        return _uiFont;
    }

    public static FontFamily ResolveMonoFont()
    {
        if (_monoFont != null) return _monoFont;
        try
        {
            _monoFont = new FontFamily(new Uri("pack://application:,,,/MyTweakerStudio;component/Assets/Fonts/"), "./#JetBrains Mono, Cascadia Mono, Consolas");
        }
        catch
        {
            _monoFont = new FontFamily("Cascadia Mono, Consolas, monospace");
        }
        return _monoFont;
    }

    public static void Apply(AppCustomization baseCfg, Window? window = null, IEnumerable<WorkshopMod>? mods = null, bool force = false)
    {
        WinTweakStudio.Services.Anim.EnsureInitialized();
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
        accent = Color.FromRgb(accent.R, accent.G, accent.B);
        var bg = ParseColor(preset.BgHex, Colors.Black);
        var side = ParseColor(preset.SideHex, Colors.Black);
        var panel = ParseColor(preset.PanelHex, Colors.Black);
        var card = ParseColor(preset.CardHex, Colors.Black);
        var border = ParseColor(preset.BorderHex, Colors.Gray);
        var text = ParseColor(preset.TextHex, Colors.White);
        var muted = ParseColor(preset.MutedHex, Colors.LightGray);
        var secondary = Blend(text, muted, 0.35, 255);
        var elevated = Blend(card, preset.IsLight ? Color.FromRgb(226, 232, 240) : Colors.White, preset.IsLight ? 0.35 : 0.06, 255);
        var inputBg = preset.IsLight ? Blend(bg, Colors.White, 0.5, 255) : Blend(bg, Colors.Black, 0.14, 255);
        var inputFocusBg = preset.IsLight ? Colors.White : Blend(bg, panel, 0.65, 255);
        var borderStrong = Blend(border, text, preset.IsLight ? 0.14 : 0.18, 255);

        byte cardAlpha = (byte)Math.Clamp((int)(baseCfg.CardOpacity / 100.0 * 255), 140, 255);
        byte bgAlpha = baseCfg.Backdrop == "solid" ? (byte)255 : (byte)(preset.IsLight ? 240 : 232);
        byte sideAlpha = baseCfg.Backdrop == "solid" ? (byte)255 : (byte)(preset.IsLight ? 212 : 210);
        byte headerAlpha = baseCfg.Backdrop == "solid" ? (byte)255 : (byte)(preset.IsLight ? 218 : 214);

        var res = Application.Current.Resources;

        // Fonts (Manrope + JetBrains Mono)
        res["UiFont"] = ResolveUiFont();
        res["MonoFont"] = ResolveMonoFont();

        // Core legacy brushes (preserved for full backward compatibility)
        res["BgBrush"] = Freeze(Color.FromArgb(bgAlpha, bg.R, bg.G, bg.B));
        res["OpaqueBgBrush"] = Freeze(Color.FromArgb(255, bg.R, bg.G, bg.B));
        res["SideBrush"] = Freeze(Color.FromArgb(sideAlpha, side.R, side.G, side.B));
        res["PanelBrush"] = Freeze(Color.FromArgb(cardAlpha, panel.R, panel.G, panel.B));
        res["CardBrush"] = Freeze(Color.FromArgb(cardAlpha, card.R, card.G, card.B));
        res["OpaqueCardBrush"] = Freeze(Color.FromArgb(255, card.R, card.G, card.B));
        res["CardHoverBrush"] = Freeze(Blend(card, accent, preset.IsLight ? 0.06 : 0.09, cardAlpha));
        res["BorderBrushKey"] = Freeze(border);
        res["TextBrush"] = Freeze(text);
        res["MutedBrush"] = Freeze(muted);

        // Ритм.exe semantic design tokens
        res["BgAppBrush"] = Freeze(Color.FromArgb(bgAlpha, bg.R, bg.G, bg.B));
        res["BgSidebarBrush"] = Freeze(Color.FromArgb(sideAlpha, side.R, side.G, side.B));
        res["BgHeaderBrush"] = Freeze(Color.FromArgb(headerAlpha, bg.R, bg.G, bg.B));
        res["BgSurfaceBrush"] = Freeze(Color.FromArgb(cardAlpha, panel.R, panel.G, panel.B));
        res["BgSurfaceHoverBrush"] = Freeze(Blend(panel, text, preset.IsLight ? 0.03 : 0.04, cardAlpha));
        res["BgElevatedBrush"] = Freeze(Color.FromArgb(cardAlpha, elevated.R, elevated.G, elevated.B));
        res["BgInputBrush"] = Freeze(inputBg);
        res["BgInputFocusBrush"] = Freeze(inputFocusBg);
        res["BorderSubtleBrush"] = Freeze(border);
        res["BorderStrongBrush"] = Freeze(borderStrong);
        res["TextPrimaryBrush"] = Freeze(text);
        res["TextSecondaryBrush"] = Freeze(secondary);
        res["TextMutedBrush"] = Freeze(muted);

        // Accent roles
        var accentHover = preset.IsLight
            ? Blend(accent, Colors.Black, 0.12, 255)
            : Blend(accent, Colors.White, 0.16, 255);
        var accentText = preset.IsLight
            ? Blend(accent, Colors.Black, 0.16, 255)
            : Blend(accent, Colors.White, 0.22, 255);

        res["AccentBrush"] = Freeze(accent);
        res["AccentHoverBrush"] = Freeze(accentHover);
        res["AccentTextBrush"] = Freeze(accentText);
        res["AccentSoftBrush"] = Freeze(Color.FromArgb(preset.IsLight ? (byte)26 : (byte)38, accent.R, accent.G, accent.B));
        res["AccentBorderBrush"] = Freeze(Color.FromArgb(preset.IsLight ? (byte)130 : (byte)145, accent.R, accent.G, accent.B));

        double accentLum = (0.299 * accent.R + 0.587 * accent.G + 0.114 * accent.B) / 255.0;
        res["PrimaryBtnFgBrush"] = Freeze(accentLum > 0.64 ? Color.FromRgb(18, 22, 32) : Colors.White);
        res["BtnBgBrush"] = Freeze(Blend(panel, elevated, preset.IsLight ? 0.25 : 0.35, cardAlpha));
        res["BtnHoverBrush"] = Freeze(Blend(card, accent, preset.IsLight ? 0.08 : 0.14, cardAlpha));
        res["BtnBorderBrush"] = Freeze(border);

        // Subtle glass border gradient (calm Ритм.exe finish)
        var glassBorder = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1)
        };
        if (preset.IsLight)
        {
            glassBorder.GradientStops.Add(new GradientStop(Color.FromArgb(110, accent.R, accent.G, accent.B), 0.0));
            glassBorder.GradientStops.Add(new GradientStop(Color.FromArgb(200, border.R, border.G, border.B), 1.0));
        }
        else
        {
            glassBorder.GradientStops.Add(new GradientStop(Color.FromArgb(32, 255, 255, 255), 0.0));
            glassBorder.GradientStops.Add(new GradientStop(Color.FromArgb(10, 255, 255, 255), 0.45));
            glassBorder.GradientStops.Add(new GradientStop(Color.FromArgb(140, border.R, border.G, border.B), 1.0));
        }
        glassBorder.Freeze();
        res["GlassBorderBrush"] = glassBorder;

        var green = preset.IsLight ? ParseColor("#059669", Colors.Green) : ParseColor("#34D399", Colors.LightGreen);
        var amber = preset.IsLight ? ParseColor("#D97706", Colors.Orange) : ParseColor("#FBBF24", Colors.Gold);
        var red = preset.IsLight ? ParseColor("#DC2626", Colors.Red) : ParseColor("#F87171", Colors.Salmon);

        res["SuccessBrush"] = Freeze(green);
        res["SuccessSoftBrush"] = Freeze(Color.FromArgb(preset.IsLight ? (byte)26 : (byte)36, green.R, green.G, green.B));
        res["WarningBrush"] = Freeze(amber);
        res["WarningSoftBrush"] = Freeze(Color.FromArgb(preset.IsLight ? (byte)26 : (byte)36, amber.R, amber.G, amber.B));
        res["DangerBrush"] = Freeze(red);
        res["DangerSoftBrush"] = Freeze(Color.FromArgb(preset.IsLight ? (byte)24 : (byte)36, red.R, red.G, red.B));

        int r = Math.Clamp(radius, 0, 20);
        res["GlobalCornerRadius"] = new CornerRadius(r);
        res["SmallCornerRadius"] = new CornerRadius(Math.Max(4, r - 4));
        res["CardPadding"] = baseCfg.Density == "compact" ? new Thickness(14, 11, 14, 11) : new Thickness(18, 15, 18, 15);
        res["CardMargin"] = baseCfg.Density == "compact" ? new Thickness(0, 0, 8, 8) : new Thickness(0, 0, 12, 12);

        AnimationMultiplier = animSpeed switch
        {
            "off" => 0.0,
            "fast" => 0.45,
            _ => 1.0
        };
        res["AnimDuration"] = new Duration(TimeSpan.FromMilliseconds(220 * AnimationMultiplier));
        res["AnimDurationFast"] = new Duration(TimeSpan.FromMilliseconds(130 * AnimationMultiplier));

        if (window != null)
        {
            var dwmSig = $"{baseCfg.Backdrop}|{preset.IsLight}|{accent.R},{accent.G},{accent.B}|{bg.R},{bg.G},{bg.B}";
            if (force || dwmSig != _lastDwmSig)
            {
                _lastDwmSig = dwmSig;
                ApplyWindowBackdrop(window, baseCfg.Backdrop, !preset.IsLight, bg, accent);
            }
            WinTweakStudio.Services.AppIconRenderer.ApplyToWindow(window, preset, accent);
        }
        else
        {
            WinTweakStudio.Services.AppIconRenderer.RefreshCachedUiIcon(preset, accent);
        }

        ActiveThemeId = preset.Id;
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

    public static IReadOnlyList<WorkshopMod> GetOverridingAppMods(IEnumerable<WorkshopMod>? mods) =>
        mods?.Where(m => m.Enabled && m.Kind == "app_mod" && HasVisualOverride(m)).ToList()
        ?? [];

    public static bool HasVisualOverride(WorkshopMod m) =>
        !string.IsNullOrWhiteSpace(m.ThemeOverride) ||
        !string.IsNullOrWhiteSpace(m.AccentOverride) ||
        m.CornerRadiusOverride.HasValue ||
        !string.IsNullOrWhiteSpace(m.AnimationSpeedOverride) ||
        !string.IsNullOrWhiteSpace(m.HeroTitleOverride) ||
        !string.IsNullOrWhiteSpace(m.HeroBadgeOverride) ||
        (m.SettingsValues != null && m.SettingsValues.ContainsKey("bg_hex"));

    public static bool TryNormalizeHexColor(string? input, out string normalizedHex)
    {
        normalizedHex = string.Empty;
        if (string.IsNullOrWhiteSpace(input)) return false;

        var raw = input.Trim();
        if (raw.StartsWith('#')) raw = raw[1..];
        if (raw.Length == 0) return false;

        foreach (char ch in raw)
        {
            if (!Uri.IsHexDigit(ch)) return false;
        }

        if (raw.Length == 3)
        {
            raw = new string([raw[0], raw[0], raw[1], raw[1], raw[2], raw[2]]);
        }
        else if (raw.Length == 8)
        {
            if (!raw[..2].Equals("FF", StringComparison.OrdinalIgnoreCase))
                return false;
            raw = raw[2..];
        }
        else if (raw.Length != 6)
        {
            return false;
        }

        normalizedHex = "#" + raw.ToUpperInvariant();
        return true;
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
