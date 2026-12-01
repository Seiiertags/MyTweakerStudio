using System.Text.Json;
using WinTweakStudio.Models;
using Xunit;

namespace MyTweakerStudio.Tests;

public sealed class CoreModelsTests
{
    [Fact]
    public void AppCustomization_RoundTrips_JsonWithSnakeCaseFields()
    {
        var original = new AppCustomization
        {
            ThemeId = "cyber-cyan",
            AccentHex = "#38BDF8",
            Backdrop = "acrylic",
            CornerRadius = 16,
            Density = "compact",
            AnimationSpeed = "fast",
            CardLayout = "list",
            CardOpacity = 85,
            PortableMemory = true
        };

        var json = JsonSerializer.Serialize(original);
        Assert.Contains("\"theme_id\":\"cyber-cyan\"", json);
        Assert.Contains("\"portable_memory\":true", json);

        var restored = JsonSerializer.Deserialize<AppCustomization>(json);
        Assert.NotNull(restored);
        Assert.Equal(original.ThemeId, restored!.ThemeId);
        Assert.Equal(original.AccentHex, restored.AccentHex);
        Assert.Equal(original.Backdrop, restored.Backdrop);
        Assert.Equal(original.CornerRadius, restored.CornerRadius);
        Assert.Equal(original.Density, restored.Density);
        Assert.Equal(original.AnimationSpeed, restored.AnimationSpeed);
        Assert.Equal(original.CardLayout, restored.CardLayout);
        Assert.Equal(original.CardOpacity, restored.CardOpacity);
        Assert.Equal(original.PortableMemory, restored.PortableMemory);
    }

    [Fact]
    public void CustomProfile_RoundTrips_Json()
    {
        var profile = new CustomProfile
        {
            Id = "gaming-low-latency",
            Name = "Gaming Low Latency",
            Description = "Disable telemetry and optimize responsiveness",
            TweakIds = ["disable_telemetry", "game_dvr_off"]
        };

        var json = JsonSerializer.Serialize(profile);
        var restored = JsonSerializer.Deserialize<CustomProfile>(json);

        Assert.NotNull(restored);
        Assert.Equal(profile.Id, restored!.Id);
        Assert.Equal(profile.Name, restored.Name);
        Assert.Equal(profile.Description, restored.Description);
        Assert.Equal(profile.TweakIds, restored.TweakIds);
    }

    [Fact]
    public void WorkshopMod_RoundTrips_HudAndRegistryOverrides()
    {
        var mod = new WorkshopMod
        {
            Id = "mod-neon-hud",
            Kind = "app_mod",
            AuthorId = "author-1",
            AuthorName = "Tester",
            Name = "Neon HUD",
            Version = "1.3.0",
            Description = "Custom HUD styling",
            Enabled = true,
            CreatedUnix = 1770000000,
            ThemeOverride = "frost-light",
            AccentOverride = "#6D5DF6",
            HeroTitleOverride = "Custom Hero",
            HeroBadgeOverride = "PRO",
            CornerRadiusOverride = 18,
            AnimationSpeedOverride = "fast",
            Ops =
            [
                new CustomRegistryOp
                {
                    Hive = "HKCU",
                    Path = @"Software\MyTweakerStudio",
                    ValueName = "TestFlag",
                    ValueType = "DWORD",
                    OnValue = "1",
                    OffValue = "0"
                }
            ]
        };

        var json = JsonSerializer.Serialize(mod);
        var restored = JsonSerializer.Deserialize<WorkshopMod>(json);

        Assert.NotNull(restored);
        Assert.Equal(mod.Id, restored!.Id);
        Assert.Equal(mod.Kind, restored.Kind);
        Assert.True(restored.Enabled);
        Assert.Equal("Custom Hero", restored.HeroTitleOverride);
        Assert.Equal("PRO", restored.HeroBadgeOverride);
        Assert.Equal((uint)18, restored.CornerRadiusOverride);
        Assert.Single(restored.Ops);
        Assert.Equal("TestFlag", restored.Ops[0].ValueName);
    }

    [Fact]
    public void MemoryFile_And_SystemInfo_RoundTrip_Json()
    {
        var memory = new MemoryFile
        {
            SchemaVersion = 3,
            OsDisplay = "Windows 11 Pro",
            Build = 26100,
            Favorites = ["tweak_a", "tweak_b"],
            ActiveAccountId = "acc-1",
            Accounts =
            [
                new LocalAccount
                {
                    Id = "acc-1",
                    Username = "admin",
                    Bio = "Creator",
                    PasswordHash = "abc123",
                    AvatarHex = "#A58BFF",
                    CreatedUnix = 1770000001
                }
            ],
            CustomProfiles =
            [
                new CustomProfile { Id = "p1", Name = "Profile 1", TweakIds = ["tweak_a"] }
            ],
            History =
            [
                new HistoryEntry
                {
                    TimestampUnix = 1770000002,
                    Action = "apply",
                    TweakId = "tweak_a",
                    Title = "Apply Tweak A",
                    Detail = "OK",
                    Ok = true
                }
            ]
        };

        var sys = new SystemInfo
        {
            OsFamily = "win11",
            OsDisplay = "Windows 11 Pro",
            Major = 10,
            Minor = 0,
            Build = 26100,
            IsWindows11 = true,
            IsAdmin = true,
            TotalRamMb = 32768,
            AvailableRamMb = 16384,
            MemoryLoadPercent = 50
        };

        var memRestored = JsonSerializer.Deserialize<MemoryFile>(JsonSerializer.Serialize(memory));
        var sysRestored = JsonSerializer.Deserialize<SystemInfo>(JsonSerializer.Serialize(sys));

        Assert.NotNull(memRestored);
        Assert.Equal((uint)3, memRestored!.SchemaVersion);
        Assert.Equal((uint)26100, memRestored.Build);
        Assert.Equal(2, memRestored.Favorites.Count);
        Assert.Single(memRestored.Accounts);
        Assert.Single(memRestored.CustomProfiles);
        Assert.Single(memRestored.History);

        Assert.NotNull(sysRestored);
        Assert.True(sysRestored!.IsWindows11);
        Assert.True(sysRestored.IsAdmin);
        Assert.Equal((ulong)32768, sysRestored.TotalRamMb);
        Assert.Equal((uint)50, sysRestored.MemoryLoadPercent);
    }
}
