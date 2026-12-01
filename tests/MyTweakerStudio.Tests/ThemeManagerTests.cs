using System.Windows;
using System.Windows.Media;
using WinTweakStudio.Models;
using WinTweakStudio.Themes;
using Xunit;

namespace MyTweakerStudio.Tests;

[Collection("WpfTheme")]
public sealed class ThemeManagerTests
{
    private static readonly object AppInitLock = new();

    private static void EnsureWpfApplication()
    {
        lock (AppInitLock)
        {
            if (Application.Current == null)
            {
                _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            }
        }
    }

    [Fact]
    public void Presets_ContainsSixThemes_IncludingObsidianVioletAndFrostLight()
    {
        Assert.Equal(6, ThemeManager.Presets.Count);
        Assert.Contains(ThemeManager.Presets, p => p.Id == "obsidian-violet" && !p.IsLight);
        Assert.Contains(ThemeManager.Presets, p => p.Id == "frost-light" && p.IsLight);
    }

    [Fact]
    public void ParseColor_ValidHexParses_InvalidFallsBack()
    {
        var fallback = Color.FromRgb(12, 34, 56);

        var parsed = ThemeManager.ParseColor(" #A58BFF ", fallback);
        Assert.Equal(Color.FromRgb(0xA5, 0x8B, 0xFF), parsed);

        Assert.Equal(fallback, ThemeManager.ParseColor("", fallback));
        Assert.Equal(fallback, ThemeManager.ParseColor(null, fallback));
        Assert.Equal(fallback, ThemeManager.ParseColor("not-a-color", fallback));
    }

    [Fact]
    public void Apply_AppliesHudOverrides_AndClampsRadiusAndOpacity()
    {
        EnsureWpfApplication();

        var cfg = new AppCustomization
        {
            ThemeId = "obsidian-violet",
            AccentHex = "#A58BFF",
            Backdrop = "solid",
            CornerRadius = 10,
            Density = "compact",
            AnimationSpeed = "smooth",
            CardOpacity = 10 // Clamped to 140 alpha
        };

        var mods = new[]
        {
            new WorkshopMod
            {
                Id = "disabled-mod",
                Kind = "app_mod",
                Enabled = false,
                HeroTitleOverride = "Should Not Apply",
                HeroBadgeOverride = "NOPE"
            },
            new WorkshopMod
            {
                Id = "win-mod",
                Kind = "windows_mod",
                Enabled = true,
                HeroTitleOverride = "Windows Mod Ignored",
                HeroBadgeOverride = "WIN"
            },
            new WorkshopMod
            {
                Id = "active-app-mod",
                Kind = "app_mod",
                Enabled = true,
                ThemeOverride = "frost-light",
                AccentOverride = "#112233",
                CornerRadiusOverride = 42, // Clamped to 20
                AnimationSpeedOverride = "fast",
                HeroTitleOverride = "Studio HUD",
                HeroBadgeOverride = "v1.3.0"
            }
        };

        ThemeManager.Apply(cfg, window: null, mods: mods);

        Assert.Equal(("Studio HUD", "v1.3.0"), ThemeManager.ActiveHudOverrides);
        Assert.Equal(0.45, ThemeManager.AnimationMultiplier, precision: 3);

        var res = Application.Current.Resources;
        var globalRadius = Assert.IsType<CornerRadius>(res["GlobalCornerRadius"]);
        var smallRadius = Assert.IsType<CornerRadius>(res["SmallCornerRadius"]);
        Assert.Equal(new CornerRadius(20), globalRadius);
        Assert.Equal(new CornerRadius(16), smallRadius);

        var cardBrush = Assert.IsType<SolidColorBrush>(res["CardBrush"]);
        Assert.Equal((byte)140, cardBrush.Color.A);

        var accentBrush = Assert.IsType<SolidColorBrush>(res["AccentBrush"]);
        Assert.Equal(Color.FromRgb(0x11, 0x22, 0x33), accentBrush.Color);
    }

    [Fact]
    public void Apply_ClampsNegativeCornerRadiusAndHighOpacity()
    {
        EnsureWpfApplication();

        var cfg = new AppCustomization
        {
            ThemeId = "emerald-matrix",
            AccentHex = "#34D399",
            Backdrop = "mica",
            CornerRadius = -5, // Clamped to 0, small clamped to 4
            Density = "comfortable",
            AnimationSpeed = "off",
            CardOpacity = 150 // Clamped to 255 alpha
        };

        ThemeManager.Apply(cfg, window: null, mods: Array.Empty<WorkshopMod>());

        Assert.Equal(("", ""), ThemeManager.ActiveHudOverrides);
        Assert.Equal(0.0, ThemeManager.AnimationMultiplier, precision: 3);

        var res = Application.Current.Resources;
        Assert.Equal(new CornerRadius(0), Assert.IsType<CornerRadius>(res["GlobalCornerRadius"]));
        Assert.Equal(new CornerRadius(4), Assert.IsType<CornerRadius>(res["SmallCornerRadius"]));

        var panelBrush = Assert.IsType<SolidColorBrush>(res["PanelBrush"]);
        Assert.Equal((byte)255, panelBrush.Color.A);
    }
}
