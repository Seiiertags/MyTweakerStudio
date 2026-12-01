using System.Text.Json;
using E2E.Harness.Support;
using Microsoft.Win32;
using Xunit;

namespace E2E.Harness.Tests.Core;

[Trait("Suite", "Core")]
[Trait("Feature", "F2")]
public sealed class Feature02TweakRollbackFfiTests
{
    private static void AssertFullOpResult(JsonElement root, bool expectedOk)
    {
        Assert.True(root.TryGetProperty("ok", out var okEl), $"Missing 'ok' in OpResult: {root.GetRawText()}");
        Assert.Equal(expectedOk, okEl.GetBoolean());
        Assert.True(root.TryGetProperty("message", out var msgEl) && !string.IsNullOrWhiteSpace(msgEl.GetString()),
            $"Missing/empty 'message' in OpResult: {root.GetRawText()}");
        Assert.True(root.TryGetProperty("new_state", out var stateEl) && stateEl.ValueKind == JsonValueKind.Number,
            $"Missing numeric 'new_state' in OpResult (SimpleResult masking bug): {root.GetRawText()}");
        Assert.True(root.TryGetProperty("restart_explorer", out var expEl) &&
                    (expEl.ValueKind == JsonValueKind.True || expEl.ValueKind == JsonValueKind.False),
            $"Missing boolean 'restart_explorer' in OpResult: {root.GetRawText()}");
        Assert.True(root.TryGetProperty("requires_reboot", out var rebEl) &&
                    (rebEl.ValueKind == JsonValueKind.True || rebEl.ValueKind == JsonValueKind.False),
            $"Missing boolean 'requires_reboot' in OpResult: {root.GetRawText()}");
    }

    [Fact]
    [Trait("Tier", "1")]
    public void F2_T1_IsolatedCustomTweak_DwordAndSz_ApplyAndRevertNewKeys()
    {
        using var mem = new IsolatedMemoryFixture("f2_custom");
        using var ffi = new CoreFfiClient();

        var hkcuPath = mem.CreateIsolatedHkcuPath("dword_sz_new");
        var tweakJson = JsonSerializer.Serialize(new
        {
            id = "e2e-custom-dword-sz",
            author_id = "e2e",
            author_name = "E2E",
            name = "E2E DWORD+SZ Tweak",
            description = "Isolated HKCU test",
            category = "Appearance",
            os = "All",
            ops = new[]
            {
                new { hive = "HKCU", path = hkcuPath, value_name = "HexDword", value_type = "DWORD", on_value = "0x10", off_value = "0" },
                new { hive = "HKCU", path = hkcuPath, value_name = "LabelSz", value_type = "SZ", on_value = "enabled-val", off_value = "disabled-val" }
            },
            created_unix = 0
        });

        Assert.True(ffi.SaveCustomTweak(mem.MemoryPath, tweakJson).RootElement.GetProperty("ok").GetBoolean());

        using (var applyOn = ffi.ApplyTweak(mem.MemoryPath, "e2e-custom-dword-sz", true))
        {
            AssertFullOpResult(applyOn.RootElement, expectedOk: true);
            Assert.Equal(1, applyOn.RootElement.GetProperty("new_state").GetInt32());
        }

        using (var key = Registry.CurrentUser.OpenSubKey(hkcuPath, false))
        {
            Assert.NotNull(key);
            Assert.Equal(16, Convert.ToInt32(key!.GetValue("HexDword")));
            Assert.Equal("enabled-val", key.GetValue("LabelSz") as string);
        }

        using (var applyOff = ffi.ApplyTweak(mem.MemoryPath, "e2e-custom-dword-sz", false))
        {
            AssertFullOpResult(applyOff.RootElement, expectedOk: true);
            Assert.Equal(0, applyOff.RootElement.GetProperty("new_state").GetInt32());
        }

        using (var key = Registry.CurrentUser.OpenSubKey(hkcuPath, false))
        {
            Assert.NotNull(key);
            Assert.Equal(0, Convert.ToInt32(key!.GetValue("HexDword")));
            Assert.Equal("disabled-val", key.GetValue("LabelSz") as string);
        }

        using (var revert = ffi.RevertTweak(mem.MemoryPath, "e2e-custom-dword-sz"))
        {
            AssertFullOpResult(revert.RootElement, expectedOk: true);
        }

        using (var key = Registry.CurrentUser.OpenSubKey(hkcuPath, false))
        {
            Assert.Null(key?.GetValue("HexDword"));
            Assert.Null(key?.GetValue("LabelSz"));
        }

        using var dash = ffi.GetDashboard(mem.MemoryPath);
        Assert.False(dash.RootElement.GetProperty("memory").GetProperty("baselines").TryGetProperty("e2e-custom-dword-sz", out _));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void F2_T1_IsolatedCustomTweak_PreexistingValues_RestoredExactBytes()
    {
        using var mem = new IsolatedMemoryFixture("f2_preexist");
        using var ffi = new CoreFfiClient();

        var hkcuPath = mem.CreateIsolatedHkcuPath("preexisting");
        using (var key = Registry.CurrentUser.CreateSubKey(hkcuPath, true))
        {
            key.SetValue("NumVal", 99, RegistryValueKind.DWord);
            key.SetValue("StrVal", "orig-value", RegistryValueKind.String);
        }

        var tweakJson = JsonSerializer.Serialize(new
        {
            id = "e2e-preexist-tweak",
            author_id = "e2e",
            author_name = "E2E",
            name = "Preexisting Restore Tweak",
            description = "Test",
            category = "Appearance",
            os = "All",
            ops = new[]
            {
                new { hive = "HKCU", path = hkcuPath, value_name = "NumVal", value_type = "DWORD", on_value = "1", off_value = "0" },
                new { hive = "HKCU", path = hkcuPath, value_name = "StrVal", value_type = "SZ", on_value = "new-value", off_value = "off-value" }
            },
            created_unix = 0
        });

        Assert.True(ffi.SaveCustomTweak(mem.MemoryPath, tweakJson).RootElement.GetProperty("ok").GetBoolean());
        Assert.True(ffi.ApplyTweak(mem.MemoryPath, "e2e-preexist-tweak", true).RootElement.GetProperty("ok").GetBoolean());

        using (var key = Registry.CurrentUser.OpenSubKey(hkcuPath, false)!)
        {
            Assert.Equal(1, Convert.ToInt32(key.GetValue("NumVal")));
            Assert.Equal("new-value", key.GetValue("StrVal") as string);
        }

        using var revert = ffi.RevertTweak(mem.MemoryPath, "e2e-preexist-tweak");
        AssertFullOpResult(revert.RootElement, expectedOk: true);

        using (var key = Registry.CurrentUser.OpenSubKey(hkcuPath, false)!)
        {
            Assert.Equal(99, Convert.ToInt32(key.GetValue("NumVal")));
            Assert.Equal("orig-value", key.GetValue("StrVal") as string);
        }
    }

    [Fact]
    [Trait("Tier", "1")]
    public void F2_T1_BuiltInSafeHkcuTweak_ApplyVerifyAndRevertRoundTrip()
    {
        using var mem = new IsolatedMemoryFixture("f2_builtin");
        using var ffi = new CoreFfiClient();

        const string subKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        const string valueName = "SnapAssist";
        mem.SnapshotHkcuValue(subKey, valueName);

        object? origValue;
        using (var k = Registry.CurrentUser.OpenSubKey(subKey, false))
            origValue = k?.GetValue(valueName);

        bool applied = false;
        bool tryCompleted = false;
        try
        {
            using var apply = ffi.ApplyTweak(mem.MemoryPath, "snap-assist", true);
            AssertFullOpResult(apply.RootElement, expectedOk: true);
            applied = true;
            Assert.Equal(1, apply.RootElement.GetProperty("new_state").GetInt32());

            using (var kAfterApply = Registry.CurrentUser.OpenSubKey(subKey, false))
            {
                Assert.NotNull(kAfterApply);
                Assert.Equal(0, Convert.ToInt32(kAfterApply!.GetValue(valueName)));
            }

            using var revert = ffi.RevertTweak(mem.MemoryPath, "snap-assist");
            AssertFullOpResult(revert.RootElement, expectedOk: true);
            applied = false;

            using var kAfterRevert = Registry.CurrentUser.OpenSubKey(subKey, false);
            var restored = kAfterRevert?.GetValue(valueName);
            if (origValue == null)
                Assert.Null(restored);
            else
                Assert.Equal(Convert.ToInt32(origValue), Convert.ToInt32(restored));

            tryCompleted = true;
        }
        finally
        {
            if (!tryCompleted && applied)
            {
                try { ffi.RevertTweak(mem.MemoryPath, "snap-assist").Dispose(); }
                catch { }
            }
        }
    }

    [Fact]
    [Trait("Tier", "1")]
    public void F2_T1_RevertAll_RestoresMultipleIsolatedBaselinesAndReturnsFlags()
    {
        using var mem = new IsolatedMemoryFixture("f2_revall");
        using var ffi = new CoreFfiClient();

        var hkcuA = mem.CreateIsolatedHkcuPath("revall_A");
        var hkcuB = mem.CreateIsolatedHkcuPath("revall_B");
        using (var kb = Registry.CurrentUser.CreateSubKey(hkcuB, true))
            kb.SetValue("KeepMe", 42, RegistryValueKind.DWord);

        foreach (var (id, path, valName) in new[] { ("e2e-ra-1", hkcuA, "ValA"), ("e2e-ra-2", hkcuB, "KeepMe") })
        {
            var tj = JsonSerializer.Serialize(new
            {
                id,
                author_id = "e2e",
                author_name = "E2E",
                name = id,
                description = "RevertAll test",
                category = "Appearance",
                os = "All",
                ops = new[] { new { hive = "HKCU", path, value_name = valName, value_type = "DWORD", on_value = "1", off_value = "0" } },
                created_unix = 0
            });
            Assert.True(ffi.SaveCustomTweak(mem.MemoryPath, tj).RootElement.GetProperty("ok").GetBoolean());
            Assert.True(ffi.ApplyTweak(mem.MemoryPath, id, true).RootElement.GetProperty("ok").GetBoolean());
        }

        using var revAll = ffi.RevertAll(mem.MemoryPath);
        var root = revAll.RootElement;
        Assert.True(root.GetProperty("ok").GetBoolean(), root.GetRawText());
        Assert.True(root.TryGetProperty("restart_explorer", out var expEl) &&
                    (expEl.ValueKind == JsonValueKind.True || expEl.ValueKind == JsonValueKind.False),
            $"wts_revert_all must expose boolean 'restart_explorer': {root.GetRawText()}");
        Assert.True(root.TryGetProperty("requires_reboot", out var rebEl) &&
                    (rebEl.ValueKind == JsonValueKind.True || rebEl.ValueKind == JsonValueKind.False),
            $"wts_revert_all must expose boolean 'requires_reboot': {root.GetRawText()}");

        Assert.Null(Registry.CurrentUser.OpenSubKey(hkcuA, false)?.GetValue("ValA"));
        Assert.Equal(42, Convert.ToInt32(Registry.CurrentUser.OpenSubKey(hkcuB, false)?.GetValue("KeepMe")));

        using var dash = ffi.GetDashboard(mem.MemoryPath);
        Assert.Empty(dash.RootElement.GetProperty("memory").GetProperty("baselines").EnumerateObject());
    }

    [Fact]
    [Trait("Tier", "1")]
    public void F2_T1_WindowsMod_ApplyAndRevert_RestoresRegistryAndModEnabledFlag()
    {
        using var mem = new IsolatedMemoryFixture("f2_mod");
        using var ffi = new CoreFfiClient();

        var hkcuPath = mem.CreateIsolatedHkcuPath("win_mod");
        var modJson = JsonSerializer.Serialize(new
        {
            id = "e2e-win-mod-1",
            kind = "windows_mod",
            author_id = "e2e",
            author_name = "E2E",
            name = "E2E Windows Mod",
            version = "1.0.0",
            description = "Isolated HKCU windows_mod",
            enabled = false,
            ops = new[]
            {
                new { hive = "HKCU", path = hkcuPath, value_name = "ModFlag", value_type = "DWORD", on_value = "1", off_value = "0" }
            },
            script_on = "",
            script_off = "",
            restart_explorer = false
        });

        Assert.True(ffi.SaveMod(mem.MemoryPath, modJson).RootElement.GetProperty("ok").GetBoolean());

        using (var toggleOn = ffi.ToggleMod(mem.MemoryPath, "e2e-win-mod-1", true))
        {
            AssertFullOpResult(toggleOn.RootElement, expectedOk: true);
            Assert.Equal(1, toggleOn.RootElement.GetProperty("new_state").GetInt32());
        }

        Assert.Equal(1, Convert.ToInt32(Registry.CurrentUser.OpenSubKey(hkcuPath, false)?.GetValue("ModFlag")));

        using (var revert = ffi.RevertTweak(mem.MemoryPath, "e2e-win-mod-1"))
        {
            AssertFullOpResult(revert.RootElement, expectedOk: true);
        }

        Assert.Null(Registry.CurrentUser.OpenSubKey(hkcuPath, false)?.GetValue("ModFlag"));

        using var dash = ffi.GetDashboard(mem.MemoryPath);
        var mod = dash.RootElement.GetProperty("memory").GetProperty("mods").EnumerateArray()
            .First(m => m.GetProperty("id").GetString() == "e2e-win-mod-1");
        Assert.False(mod.GetProperty("enabled").GetBoolean(), "Reverting a windows_mod baseline must reset mod.enabled=false.");
    }

    [Fact]
    [Trait("Tier", "2")]
    public void F2_T2_UnknownTweakId_ReturnsFullOpResultWithNewState()
    {
        using var mem = new IsolatedMemoryFixture("f2_unknown");
        using var ffi = new CoreFfiClient();

        using var apply = ffi.ApplyTweak(mem.MemoryPath, "nonexistent-tweak-id-999", true);
        AssertFullOpResult(apply.RootElement, expectedOk: false);
        Assert.Equal(-1, apply.RootElement.GetProperty("new_state").GetInt32());

        using var revert = ffi.RevertTweak(mem.MemoryPath, "nonexistent-tweak-id-999");
        AssertFullOpResult(revert.RootElement, expectedOk: false);
        Assert.Equal(-1, revert.RootElement.GetProperty("new_state").GetInt32());
    }

    [Fact]
    [Trait("Tier", "2")]
    public void F2_T2_CustomTweakInvalidDword_ReturnsFullOpResultPreservingState()
    {
        using var mem = new IsolatedMemoryFixture("f2_baddword");
        using var ffi = new CoreFfiClient();

        var hkcuPath = mem.CreateIsolatedHkcuPath("invalid_dword");
        using (var key = Registry.CurrentUser.CreateSubKey(hkcuPath, true))
            key.SetValue("StrictNum", 0, RegistryValueKind.DWord);

        var badTweakJson = JsonSerializer.Serialize(new
        {
            id = "e2e-bad-dword",
            author_id = "e2e",
            author_name = "E2E",
            name = "Invalid DWORD Tweak",
            description = "Test",
            category = "Appearance",
            os = "All",
            ops = new[]
            {
                new { hive = "HKCU", path = hkcuPath, value_name = "StrictNum", value_type = "DWORD", on_value = "not-a-number", off_value = "0" }
            },
            created_unix = 0
        });

        Assert.True(ffi.SaveCustomTweak(mem.MemoryPath, badTweakJson).RootElement.GetProperty("ok").GetBoolean());

        using var apply = ffi.ApplyTweak(mem.MemoryPath, "e2e-bad-dword", true);
        AssertFullOpResult(apply.RootElement, expectedOk: false);
        Assert.Equal(0, apply.RootElement.GetProperty("new_state").GetInt32());
        Assert.Equal(0, Convert.ToInt32(Registry.CurrentUser.OpenSubKey(hkcuPath, false)?.GetValue("StrictNum")));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void F2_T2_WindowsModScriptFailure_RollsBackRegistryOpsAndReturnsOpResult()
    {
        using var mem = new IsolatedMemoryFixture("f2_modfail");
        using var ffi = new CoreFfiClient();

        var hkcuPath = mem.CreateIsolatedHkcuPath("mod_script_fail");
        var modJson = JsonSerializer.Serialize(new
        {
            id = "e2e-mod-script-fail",
            kind = "windows_mod",
            author_id = "e2e",
            author_name = "E2E",
            name = "Failing Script Mod",
            version = "1.0.0",
            description = "Tests partial PS failure rollback",
            enabled = false,
            ops = new[]
            {
                new { hive = "HKCU", path = hkcuPath, value_name = "ShouldRollback", value_type = "DWORD", on_value = "1", off_value = "0" }
            },
            script_on = "exit 1",
            script_off = "",
            restart_explorer = false
        });

        Assert.True(ffi.SaveMod(mem.MemoryPath, modJson).RootElement.GetProperty("ok").GetBoolean());

        using var toggle = ffi.ToggleMod(mem.MemoryPath, "e2e-mod-script-fail", true);
        AssertFullOpResult(toggle.RootElement, expectedOk: false);

        Assert.Null(Registry.CurrentUser.OpenSubKey(hkcuPath, false)?.GetValue("ShouldRollback"));

        using var dash = ffi.GetDashboard(mem.MemoryPath);
        var mod = dash.RootElement.GetProperty("memory").GetProperty("mods").EnumerateArray()
            .First(m => m.GetProperty("id").GetString() == "e2e-mod-script-fail");
        Assert.False(mod.GetProperty("enabled").GetBoolean());
    }

    [Fact]
    [Trait("Tier", "2")]
    public void F2_T2_BatchApply_MixedValidAndUnknownIds_ReportsExactCounts()
    {
        using var mem = new IsolatedMemoryFixture("f2_batch");
        using var ffi = new CoreFfiClient();

        const string subKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        mem.SnapshotHkcuValue(subKey, "SnapAssist");

        try
        {
            using var batch = ffi.ApplyBatch(
                mem.MemoryPath,
                new[] { "snap-assist", "nonexistent-batch-id-xyz" },
                enable: true,
                profileName: "E2E Mixed Batch");

            var root = batch.RootElement;
            Assert.False(root.GetProperty("ok").GetBoolean());
            Assert.Equal(1, root.GetProperty("applied_count").GetInt32());
            Assert.Equal(1, root.GetProperty("failed_count").GetInt32());

            var items = root.GetProperty("items").EnumerateArray().ToList();
            Assert.Equal(2, items.Count);
            Assert.True(items[0].GetProperty("ok").GetBoolean());
            Assert.False(items[1].GetProperty("ok").GetBoolean());

            using var dash = ffi.GetDashboard(mem.MemoryPath);
            Assert.Contains(
                dash.RootElement.GetProperty("memory").GetProperty("history").EnumerateArray(),
                h => h.GetProperty("action").GetString() == "batch");
        }
        finally
        {
            try { ffi.RevertTweak(mem.MemoryPath, "snap-assist").Dispose(); }
            catch { }
        }
    }

    [Fact]
    [Trait("Tier", "2")]
    public void F2_T2_NullAndInvalidUtf8Pointers_NeverCrashDll()
    {
        using var mem = new IsolatedMemoryFixture("f2_ptrs");
        using var ffi = new CoreFfiClient();
        mem.SeedMinimalV3();

        byte[] invalidUtf8 = { 0xFF, 0xFE, 0x80, 0x00 };

        void AssertErrorJson(string raw, string label)
        {
            using var doc = JsonDocument.Parse(raw);
            Assert.False(doc.RootElement.GetProperty("ok").GetBoolean(), $"{label}: expected ok=false. Raw: {raw}");
            Assert.False(string.IsNullOrWhiteSpace(doc.RootElement.GetProperty("message").GetString()),
                $"{label}: expected non-empty error message.");
        }

        AssertErrorJson(ffi.GetDashboardRawFromPtr(nint.Zero), "dashboard(null)");
        AssertErrorJson(ffi.ApplyTweakRawFromPtr(nint.Zero, nint.Zero, 1), "apply(null, null)");
        AssertErrorJson(ffi.RevertTweakRawFromPtr(nint.Zero, nint.Zero), "revert(null, null)");

        CoreFfiClient.WithRawBytes(invalidUtf8, badPtr =>
        {
            AssertErrorJson(ffi.GetDashboardRawFromPtr(badPtr), "dashboard(invalidUtf8)");
            AssertErrorJson(ffi.ApplyTweakRawFromPtr(badPtr, badPtr, 1), "apply(invalidUtf8)");
            AssertErrorJson(ffi.RevertTweakRawFromPtr(badPtr, badPtr), "revert(invalidUtf8)");
            return true;
        });

        if (ffi.HasExport("wts_get_system_details"))
        {
            AssertErrorJson(ffi.GetSystemDetailsRawFromPtr(nint.Zero), "sysdetails(null)");
            CoreFfiClient.WithRawBytes(invalidUtf8, badPtr =>
            {
                AssertErrorJson(ffi.GetSystemDetailsRawFromPtr(badPtr), "sysdetails(invalidUtf8)");
                return true;
            });
        }
    }

    [Fact]
    [Trait("Tier", "2")]
    public void F2_T2_NonElevatedHklmTweak_FailsGracefullyWithoutCorruptingMemory()
    {
        using var mem = new IsolatedMemoryFixture("f2_hklm");
        using var ffi = new CoreFfiClient();

        using var _ = ffi.GetDashboard(mem.MemoryPath);

        if (!RepoLocator.IsElevated)
        {
            using var apply = ffi.ApplyTweak(mem.MemoryPath, "telemetry-minimal", true);
            AssertFullOpResult(apply.RootElement, expectedOk: false);

            using var dash = ffi.GetDashboard(mem.MemoryPath);
            var history = dash.RootElement.GetProperty("memory").GetProperty("history").EnumerateArray().ToList();
            Assert.Contains(history, h => h.GetProperty("action").GetString() == "error" && !h.GetProperty("ok").GetBoolean());
        }
        else
        {
            // When elevated, test an invalid HKLM custom DWORD op so live host telemetry is never mutated.
            var badElevatedTweak = JsonSerializer.Serialize(new
            {
                id = "e2e-elevated-invalid-op",
                author_id = "e2e",
                author_name = "E2E",
                name = "Elevated Invalid Op",
                description = "Test",
                category = "Privacy",
                os = "All",
                ops = new[]
                {
                    new { hive = "HKLM", path = @"SOFTWARE\MyTweakerStudio_E2E_NonExistent", value_name = "Bad", value_type = "DWORD", on_value = "invalid_int", off_value = "0" }
                },
                created_unix = 0
            });
            Assert.True(ffi.SaveCustomTweak(mem.MemoryPath, badElevatedTweak).RootElement.GetProperty("ok").GetBoolean());
            using var apply = ffi.ApplyTweak(mem.MemoryPath, "e2e-elevated-invalid-op", true);
            AssertFullOpResult(apply.RootElement, expectedOk: false);
            using var dash = ffi.GetDashboard(mem.MemoryPath);
            Assert.True(dash.RootElement.TryGetProperty("memory", out var m) && m.GetProperty("schema_version").GetInt32() == 3);
        }
    }
}
