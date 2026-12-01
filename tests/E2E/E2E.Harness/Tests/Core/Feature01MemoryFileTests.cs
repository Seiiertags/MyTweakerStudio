using System.IO;
using System.Text;
using System.Text.Json;
using E2E.Harness.Support;
using Xunit;

namespace E2E.Harness.Tests.Core;

[Trait("Suite", "Core")]
[Trait("Feature", "F1")]
public sealed class Feature01MemoryFileTests
{
    [Fact]
    [Trait("Tier", "1")]
    public void F1_T1_FreshMemoryFile_CreatedWithValidSchemaV3()
    {
        using var mem = new IsolatedMemoryFixture("f1_fresh");
        using var ffi = new CoreFfiClient();

        var prodPath = IsolatedMemoryFixture.ProductionMemoryPath;
        bool prodExistedBefore = File.Exists(prodPath);
        DateTime prodWriteBefore = prodExistedBefore ? File.GetLastWriteTimeUtc(prodPath) : DateTime.MinValue;

        using var dash = ffi.GetDashboard(mem.MemoryPath);
        var root = dash.RootElement;

        Assert.True(File.Exists(mem.MemoryPath), $"Expected memory.mts to be created at '{mem.MemoryPath}'.");
        Assert.True(root.TryGetProperty("memory", out var memoryEl), "Dashboard payload must contain 'memory'.");
        Assert.Equal(3, memoryEl.GetProperty("schema_version").GetInt32());
        Assert.True(memoryEl.GetProperty("workshop_seeded").GetBoolean(), "Fresh memory.mts should have workshop_seeded=true.");
        Assert.True(memoryEl.GetProperty("mods").GetArrayLength() >= 3, "Fresh memory.mts should seed >= 3 default workshop mods.");
        Assert.True(root.GetProperty("memory_file_bytes").GetInt64() > 0);
        Assert.Equal(mem.MemoryPath, root.GetProperty("memory_file_path").GetString());

        bool prodExistsAfter = File.Exists(prodPath);
        Assert.Equal(prodExistedBefore, prodExistsAfter);
        if (prodExistedBefore)
            Assert.Equal(prodWriteBefore, File.GetLastWriteTimeUtc(prodPath));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void F1_T1_AtomicSave_PersistsProfileFavoritesCustomizationAndHistory()
    {
        using var mem = new IsolatedMemoryFixture("f1_atomic");
        using var ffi = new CoreFfiClient();

        using (var init = ffi.GetDashboard(mem.MemoryPath))
        {
            Assert.True(init.RootElement.TryGetProperty("memory", out _));
        }

        using var favRes = ffi.ToggleFavorite(mem.MemoryPath, "dark-mode-apps");
        Assert.True(favRes.RootElement.GetProperty("ok").GetBoolean(), favRes.RootElement.GetRawText());

        var profileJson = JsonSerializer.Serialize(new
        {
            id = "e2e-profile-1",
            name = "E2E Profile",
            description = "Atomic save verification",
            tweak_ids = new[] { "dark-mode-apps", "snap-assist" }
        });
        using var profRes = ffi.SaveCustomProfile(mem.MemoryPath, profileJson);
        Assert.True(profRes.RootElement.GetProperty("ok").GetBoolean(), profRes.RootElement.GetRawText());

        var customJson = JsonSerializer.Serialize(new
        {
            theme_id = "cyber-cyan",
            accent_hex = "#4ED8FF",
            backdrop = "acrylic",
            corner_radius = 10,
            density = "compact",
            animation_speed = "fast",
            card_layout = "list",
            card_opacity = 88,
            portable_memory = true
        });
        using var custRes = ffi.SaveCustomization(mem.MemoryPath, customJson);
        Assert.True(custRes.RootElement.GetProperty("ok").GetBoolean(), custRes.RootElement.GetRawText());

        var hkcuPath = mem.CreateIsolatedHkcuPath("atomic_hist");
        var histTweakJson = JsonSerializer.Serialize(new
        {
            id = "e2e-atomic-hist-tweak",
            author_id = "e2e",
            author_name = "E2E",
            name = "E2E Atomic History Tweak",
            description = "Isolated HKCU tweak for history persistence check",
            category = "Appearance",
            os = "All",
            ops = new[]
            {
                new
                {
                    hive = "HKCU",
                    path = hkcuPath,
                    value_name = "AtomicFlag",
                    value_type = "DWORD",
                    on_value = "1",
                    off_value = "0"
                }
            },
            created_unix = 0
        });
        Assert.True(ffi.SaveCustomTweak(mem.MemoryPath, histTweakJson).RootElement.GetProperty("ok").GetBoolean());
        Assert.True(ffi.ApplyTweak(mem.MemoryPath, "e2e-atomic-hist-tweak", true).RootElement.GetProperty("ok").GetBoolean());

        Assert.Empty(mem.FindTempFiles());

        using var reloaded = ffi.GetDashboard(mem.MemoryPath);
        var memoryEl = reloaded.RootElement.GetProperty("memory");

        var favs = memoryEl.GetProperty("favorites").EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.Contains("dark-mode-apps", favs);

        var profiles = memoryEl.GetProperty("custom_profiles").EnumerateArray().Select(e => e.GetProperty("id").GetString()).ToList();
        Assert.Contains("e2e-profile-1", profiles);

        var cust = memoryEl.GetProperty("customization");
        Assert.Equal("cyber-cyan", cust.GetProperty("theme_id").GetString());
        Assert.Equal("#4ED8FF", cust.GetProperty("accent_hex").GetString());
        Assert.Equal("acrylic", cust.GetProperty("backdrop").GetString());
        Assert.Equal(88, cust.GetProperty("card_opacity").GetInt32());
        var history = memoryEl.GetProperty("history").EnumerateArray().ToList();
        Assert.True(history.Count >= 1, "Expected at least 1 persisted history entry.");
        Assert.Contains(history, h => h.GetProperty("tweak_id").GetString() == "e2e-atomic-hist-tweak");
    }

    [Fact]
    [Trait("Tier", "1")]
    public void F1_T1_ClearHistory_PreservesBaselinesAndConfig()
    {
        using var mem = new IsolatedMemoryFixture("f1_clearhist");
        using var ffi = new CoreFfiClient();

        var hkcuPath = mem.CreateIsolatedHkcuPath("clear_hist");
        var customTweakJson = JsonSerializer.Serialize(new
        {
            id = "e2e-clearhist-tweak",
            author_id = "e2e",
            author_name = "E2E",
            name = "E2E Clear History Tweak",
            description = "Isolated HKCU tweak",
            category = "Appearance",
            os = "All",
            ops = new[]
            {
                new
                {
                    hive = "HKCU",
                    path = hkcuPath,
                    value_name = "TestFlag",
                    value_type = "DWORD",
                    on_value = "1",
                    off_value = "0"
                }
            },
            created_unix = 0
        });

        Assert.True(ffi.SaveCustomTweak(mem.MemoryPath, customTweakJson).RootElement.GetProperty("ok").GetBoolean());
        Assert.True(ffi.ToggleFavorite(mem.MemoryPath, "snap-assist").RootElement.GetProperty("ok").GetBoolean());
        Assert.True(ffi.ApplyTweak(mem.MemoryPath, "e2e-clearhist-tweak", true).RootElement.GetProperty("ok").GetBoolean());

        using (var before = ffi.GetDashboard(mem.MemoryPath))
        {
            Assert.True(before.RootElement.GetProperty("memory").GetProperty("history").GetArrayLength() > 0);
            Assert.True(before.RootElement.GetProperty("memory").GetProperty("baselines").TryGetProperty("e2e-clearhist-tweak", out _));
        }

        using var clearRes = ffi.ClearHistory(mem.MemoryPath);
        Assert.True(clearRes.RootElement.GetProperty("ok").GetBoolean(), clearRes.RootElement.GetRawText());

        using var after = ffi.GetDashboard(mem.MemoryPath);
        var memoryEl = after.RootElement.GetProperty("memory");
        Assert.Equal(0, memoryEl.GetProperty("history").GetArrayLength());
        Assert.True(memoryEl.GetProperty("baselines").TryGetProperty("e2e-clearhist-tweak", out _), "Baselines must survive wts_clear_history.");
        Assert.Contains("snap-assist", memoryEl.GetProperty("favorites").EnumerateArray().Select(x => x.GetString()));
        Assert.Contains("e2e-clearhist-tweak", memoryEl.GetProperty("custom_tweaks").EnumerateArray().Select(x => x.GetProperty("id").GetString()));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void F1_T1_MigrateMemory_CopiesFullStateToNewTempPath()
    {
        using var memA = new IsolatedMemoryFixture("f1_migA");
        using var memB = new IsolatedMemoryFixture("f1_migB");
        using var ffi = new CoreFfiClient();

        var acctJson = JsonSerializer.Serialize(new
        {
            id = "e2e-acct-1",
            username = "e2e_tester",
            bio = "Migrated account",
            password_hash = "hash123",
            avatar_hex = "#5CDAA9",
            created_unix = 1700000000
        });
        Assert.True(ffi.SaveAccount(memA.MemoryPath, acctJson, activate: true).RootElement.GetProperty("ok").GetBoolean());
        Assert.True(ffi.ToggleFavorite(memA.MemoryPath, "dark-mode-apps").RootElement.GetProperty("ok").GetBoolean());

        var hkcuPath = memA.CreateIsolatedHkcuPath("migrate_test");
        var tweakJson = JsonSerializer.Serialize(new
        {
            id = "e2e-mig-tweak",
            author_id = "e2e-acct-1",
            author_name = "e2e_tester",
            name = "Migrated Tweak",
            description = "Test",
            category = "Appearance",
            os = "All",
            ops = new[]
            {
                new { hive = "HKCU", path = hkcuPath, value_name = "MigratedVal", value_type = "DWORD", on_value = "7", off_value = "0" }
            },
            created_unix = 0
        });
        Assert.True(ffi.SaveCustomTweak(memA.MemoryPath, tweakJson).RootElement.GetProperty("ok").GetBoolean());
        Assert.True(ffi.ApplyTweak(memA.MemoryPath, "e2e-mig-tweak", true).RootElement.GetProperty("ok").GetBoolean());

        using var migRes = ffi.MigrateMemory(memA.MemoryPath, memB.MemoryPath);
        Assert.True(migRes.RootElement.GetProperty("ok").GetBoolean(), migRes.RootElement.GetRawText());
        Assert.True(File.Exists(memB.MemoryPath));

        using var dashB = ffi.GetDashboard(memB.MemoryPath);
        var memBEl = dashB.RootElement.GetProperty("memory");
        Assert.Equal("e2e-acct-1", memBEl.GetProperty("active_account_id").GetString());
        Assert.Contains("dark-mode-apps", memBEl.GetProperty("favorites").EnumerateArray().Select(x => x.GetString()));
        Assert.Contains("e2e-mig-tweak", memBEl.GetProperty("custom_tweaks").EnumerateArray().Select(x => x.GetProperty("id").GetString()));
        Assert.True(memBEl.GetProperty("baselines").TryGetProperty("e2e-mig-tweak", out _));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void F1_T1_SchemaV3BackwardsCompat_MinimalJsonLoadsWithoutDataLoss()
    {
        using var mem = new IsolatedMemoryFixture("f1_compat");
        using var ffi = new CoreFfiClient();

        var minimalV3 = """
            {
              "schema_version": 3,
              "os_display": "Windows 11",
              "build": 26200,
              "favorites": ["dark-mode-apps", "snap-assist"],
              "baselines": {
                "legacy-key": {
                  "tweak_id": "legacy-key",
                  "tweak_name": "Legacy Minimal Baseline",
                  "captured_unix": 1700000000,
                  "entries": []
                }
              }
            }
            """;
        mem.WriteRaw(minimalV3);

        using var dash = ffi.GetDashboard(mem.MemoryPath);
        Assert.True(dash.RootElement.TryGetProperty("memory", out var memoryEl), dash.RootElement.GetRawText());
        Assert.Equal(3, memoryEl.GetProperty("schema_version").GetInt32());

        var favs = memoryEl.GetProperty("favorites").EnumerateArray().Select(x => x.GetString()).ToList();
        Assert.Contains("dark-mode-apps", favs);
        Assert.Contains("snap-assist", favs);
        Assert.True(memoryEl.GetProperty("baselines").TryGetProperty("legacy-key", out var bl));
        Assert.Equal("Legacy Minimal Baseline", bl.GetProperty("tweak_name").GetString());
    }

    [Fact]
    [Trait("Tier", "2")]
    public void F1_T2_CorruptTruncatedJson_BackedUpAndNotSilentlyOverwritten()
    {
        using var mem = new IsolatedMemoryFixture("f1_trunc");
        using var ffi = new CoreFfiClient();

        var corruptText = "{\"schema_version\":3,\"os_display\":\"Windows 11\",\"baselines\":{\"partial\":";
        var corruptBytes = Encoding.UTF8.GetBytes(corruptText);
        mem.WriteBytes(corruptBytes);

        using var dash = ffi.GetDashboard(mem.MemoryPath);
        var root = dash.RootElement;

        Assert.True(root.TryGetProperty("ok", out var okEl) && !okEl.GetBoolean(),
            $"Corrupt memory.mts must return explicit ok=false error instead of silently resetting. Raw: {root.GetRawText()}");
        Assert.True(root.TryGetProperty("message", out var msgEl) && !string.IsNullOrWhiteSpace(msgEl.GetString()),
            "Corrupt load error must include a diagnostic message.");

        var backups = mem.FindBackupFiles();
        Assert.True(backups.Length >= 1, "Expected a sibling backup file preserving the corrupt memory.mts.");
        Assert.Contains(backups, b => File.ReadAllBytes(b).SequenceEqual(corruptBytes));
        Assert.Equal(corruptBytes, mem.ReadBytes());
    }

    [Fact]
    [Trait("Tier", "2")]
    public void F1_T2_CorruptBinaryGarbage_BackedUpAndErrorReturned()
    {
        using var mem = new IsolatedMemoryFixture("f1_bin");
        using var ffi = new CoreFfiClient();

        byte[] garbage = { 0x00, 0xFF, 0xFE, 0x7B, 0x80, 0x01, 0xDE, 0xAD, 0xBE, 0xEF };
        mem.WriteBytes(garbage);

        using var dash = ffi.GetDashboard(mem.MemoryPath);
        var root = dash.RootElement;

        Assert.True(root.TryGetProperty("ok", out var okEl) && !okEl.GetBoolean(),
            $"Binary garbage in memory.mts must return ok=false error. Raw: {root.GetRawText()}");
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("message").GetString()));

        var backups = mem.FindBackupFiles();
        Assert.True(backups.Length >= 1, "Expected corrupt binary memory.mts to be backed up.");
        Assert.Contains(backups, b => File.ReadAllBytes(b).SequenceEqual(garbage));
        Assert.Equal(garbage, mem.ReadBytes());
    }

    [Fact]
    [Trait("Tier", "2")]
    public void F1_T2_EmptyFile_HandledSafelyWithoutSilentDataWipe()
    {
        using var mem = new IsolatedMemoryFixture("f1_empty");
        using var ffi = new CoreFfiClient();

        var emptyBytes = Array.Empty<byte>();
        mem.WriteBytes(emptyBytes);

        using var dash = ffi.GetDashboard(mem.MemoryPath);
        var root = dash.RootElement;

        Assert.True(root.TryGetProperty("ok", out var okEl) && !okEl.GetBoolean(),
            $"0-byte memory.mts must return ok=false error rather than silently overwriting. Raw: {root.GetRawText()}");
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("message").GetString()));

        var backups = mem.FindBackupFiles();
        Assert.NotEmpty(backups);
        Assert.Contains(backups, b => File.ReadAllBytes(b).Length == 0);
        Assert.Equal(emptyBytes, mem.ReadBytes());
    }

    [Fact]
    [Trait("Tier", "2")]
    public void F1_T2_WrongJsonRootOrFieldTypes_BackedUpAndRejected()
    {
        using var mem1 = new IsolatedMemoryFixture("f1_wrongroot");
        using var mem2 = new IsolatedMemoryFixture("f1_wrongtype");
        using var ffi = new CoreFfiClient();

        var rootArrayBytes = Encoding.UTF8.GetBytes("[]");
        mem1.WriteBytes(rootArrayBytes);
        using (var res1 = ffi.GetDashboard(mem1.MemoryPath))
        {
            var r1 = res1.RootElement;
            Assert.True(r1.TryGetProperty("ok", out var ok1) && !ok1.GetBoolean(),
                $"JSON array root '[]' must be rejected with ok=false. Raw: {r1.GetRawText()}");
            Assert.Contains(mem1.FindBackupFiles(), b => File.ReadAllBytes(b).SequenceEqual(rootArrayBytes));
            Assert.Equal(rootArrayBytes, mem1.ReadBytes());
        }

        var wrongTypesBytes = Encoding.UTF8.GetBytes("{\"schema_version\":\"bad\",\"baselines\":123}");
        mem2.WriteBytes(wrongTypesBytes);
        using (var res2 = ffi.GetDashboard(mem2.MemoryPath))
        {
            var r2 = res2.RootElement;
            Assert.True(r2.TryGetProperty("ok", out var ok2) && !ok2.GetBoolean(),
                $"Mismatched JSON field types must be rejected with ok=false. Raw: {r2.GetRawText()}");
            Assert.Contains(mem2.FindBackupFiles(), b => File.ReadAllBytes(b).SequenceEqual(wrongTypesBytes));
            Assert.Equal(wrongTypesBytes, mem2.ReadBytes());
        }
    }

    [Fact]
    [Trait("Tier", "2")]
    public void F1_T2_RapidRepeatedSaves_LeaveNoTempFilesAndValidJson()
    {
        using var mem = new IsolatedMemoryFixture("f1_rapid");
        using var ffi = new CoreFfiClient();

        using var _ = ffi.GetDashboard(mem.MemoryPath);

        for (int i = 0; i < 20; i++)
        {
            using var favRes = ffi.ToggleFavorite(mem.MemoryPath, "dark-mode-apps");
            Assert.True(favRes.RootElement.GetProperty("ok").GetBoolean(), $"Iteration {i} failed: {favRes.RootElement.GetRawText()}");
            Assert.Empty(mem.FindTempFiles());
        }

        using var parsed = mem.ReadJson();
        Assert.Equal(3, parsed.RootElement.GetProperty("schema_version").GetInt32());
        Assert.Empty(mem.FindTempFiles());
    }
}
