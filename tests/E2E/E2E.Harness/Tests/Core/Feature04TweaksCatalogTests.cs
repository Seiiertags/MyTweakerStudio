using System.Text.Json;
using System.Text.RegularExpressions;
using E2E.Harness.Support;
using Microsoft.Win32;
using Xunit;

namespace E2E.Harness.Tests.Core;

[Trait("Suite", "Core")]
[Trait("Feature", "F4")]
public sealed class Feature04TweaksCatalogTests
{
    private static readonly string[] ValidOsTargets = { "All", "Win10", "Win11" };
    private static readonly string[] ValidRiskLevels = { "Safe", "Moderate", "Advanced" };

    [Fact]
    [Trait("Tier", "1")]
    public void F4_T1_CatalogCount_Meets80ExistingPlus35NewMinimum()
    {
        using var mem = new IsolatedMemoryFixture("f4_count");
        using var ffi = new CoreFfiClient();
        using var dash = ffi.GetDashboard(mem.MemoryPath);

        int count = dash.RootElement.GetProperty("tweaks").GetArrayLength();
        Assert.True(count >= 115, $"Expected >= 115 tweaks (80 existing + 35+ new M1 tweaks), but found {count}.");
    }

    [Fact]
    [Trait("Tier", "1")]
    public void F4_T1_AllTweakIdsUnique_AndMetadataNonEmpty()
    {
        using var mem = new IsolatedMemoryFixture("f4_meta");
        using var ffi = new CoreFfiClient();
        using var dash = ffi.GetDashboard(mem.MemoryPath);

        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in dash.RootElement.GetProperty("tweaks").EnumerateArray())
        {
            var id = t.GetProperty("id").GetString();
            Assert.False(string.IsNullOrWhiteSpace(id));
            Assert.True(seenIds.Add(id!), $"Duplicate tweak id '{id}'.");

            Assert.False(string.IsNullOrWhiteSpace(t.GetProperty("name").GetString()), $"Tweak '{id}' missing name.");
            Assert.False(string.IsNullOrWhiteSpace(t.GetProperty("description").GetString()), $"Tweak '{id}' missing description.");
            Assert.False(string.IsNullOrWhiteSpace(t.GetProperty("category").GetString()), $"Tweak '{id}' missing category.");
            Assert.False(string.IsNullOrWhiteSpace(t.GetProperty("off_label").GetString()), $"Tweak '{id}' missing off_label.");
            Assert.False(string.IsNullOrWhiteSpace(t.GetProperty("on_label").GetString()), $"Tweak '{id}' missing on_label.");

            var os = t.GetProperty("os").GetString();
            Assert.Contains(os, ValidOsTargets);

            var risk = t.GetProperty("risk").GetString();
            Assert.Contains(risk, ValidRiskLevels);
        }
    }

    [Fact]
    [Trait("Tier", "1")]
    public void F4_T1_AllPresetsReferenceValidTweaks()
    {
        using var mem = new IsolatedMemoryFixture("f4_presets");
        using var ffi = new CoreFfiClient();
        using var dash = ffi.GetDashboard(mem.MemoryPath);

        var tweakIds = dash.RootElement.GetProperty("tweaks").EnumerateArray()
            .Select(t => t.GetProperty("id").GetString()!)
            .ToHashSet(StringComparer.Ordinal);

        var presets = dash.RootElement.GetProperty("presets").EnumerateArray().ToList();
        Assert.True(presets.Count >= 4);

        var presetIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var preset in presets)
        {
            var pid = preset.GetProperty("id").GetString();
            Assert.False(string.IsNullOrWhiteSpace(pid));
            Assert.True(presetIds.Add(pid!), $"Duplicate preset id '{pid}'.");
            Assert.False(string.IsNullOrWhiteSpace(preset.GetProperty("name").GetString()));

            var refs = preset.GetProperty("tweak_ids").EnumerateArray().Select(x => x.GetString()!).ToList();
            Assert.NotEmpty(refs);
            foreach (var tid in refs)
                Assert.True(tweakIds.Contains(tid), $"Preset '{pid}' references unknown tweak '{tid}'.");
        }
    }

    [Fact]
    [Trait("Tier", "1")]
    public void F4_T1_NewTweaks_IncludeBothSafeAndExplicitModerateOrAdvancedRisk()
    {
        using var mem = new IsolatedMemoryFixture("f4_risk");
        using var ffi = new CoreFfiClient();
        using var dash = ffi.GetDashboard(mem.MemoryPath);

        var tweaks = dash.RootElement.GetProperty("tweaks").EnumerateArray().ToList();
        Assert.True(tweaks.Count >= 115, $"Expected >= 115 tweaks for M1 R4 coverage, got {tweaks.Count}.");

        int safeCount = tweaks.Count(t => t.GetProperty("risk").GetString() == "Safe");
        int moderateCount = tweaks.Count(t => t.GetProperty("risk").GetString() == "Moderate");
        int advancedCount = tweaks.Count(t => t.GetProperty("risk").GetString() == "Advanced");
        int adminCount = tweaks.Count(t => t.GetProperty("requires_admin").GetBoolean());

        Assert.True(safeCount >= 70, $"Expected >= 70 Safe tweaks, got {safeCount}.");
        Assert.True(moderateCount >= 15, $"Expected >= 15 Moderate tweaks, got {moderateCount}.");
        Assert.True(advancedCount >= 5, $"Expected >= 5 Advanced tweaks (deep system/service/task/DISM), got {advancedCount}.");
        Assert.True(adminCount >= 35, $"Expected >= 35 requires_admin tweaks, got {adminCount}.");
    }

    [Fact]
    [Trait("Tier", "1")]
    public void F4_T1_CargoTest_RustCoreIsolatedSuitePasses()
    {
        using var procs = new ProcessFixture();
        var result = procs.RunCli(
            "cargo",
            $"test --manifest-path \"{RepoLocator.RustCargoTomlPath}\"",
            TimeSpan.FromMinutes(2),
            RepoLocator.RustCoreDir);

        Assert.False(result.TimedOut, "cargo test timed out.");
        Assert.Equal(0, result.ExitCode);

        var combined = result.StdOut + "\n" + result.StdErr;
        var matches = Regex.Matches(combined, @"test result:\s+ok\.\s+(\d+)\s+passed;\s+(\d+)\s+failed");
        Assert.True(matches.Count >= 1, $"Could not find Rust test summary in cargo test output:\n{combined}");

        int totalPassed = matches.Sum(m => int.Parse(m.Groups[1].Value));
        int totalFailed = matches.Sum(m => int.Parse(m.Groups[2].Value));
        Assert.Equal(0, totalFailed);
        Assert.True(totalPassed >= 5,
            $"Expected >= 5 Rust tests (3 existing + M1 isolated HKCU/memory.mts tests), but only {totalPassed} ran.");
    }

    [Fact]
    [Trait("Tier", "2")]
    public void F4_T2_OsCompatibilityFiltering_MatchesHostWindowsVersion()
    {
        using var mem = new IsolatedMemoryFixture("f4_oscompat");
        using var ffi = new CoreFfiClient();
        using var dash = ffi.GetDashboard(mem.MemoryPath);

        bool hostWin11 = dash.RootElement.GetProperty("system").GetProperty("is_windows_11").GetBoolean();
        Assert.Equal(RepoLocator.IsWindows11, hostWin11);

        var mismatches = new List<JsonElement>();
        var compatibleAllRegistryTweaks = new List<JsonElement>();
        foreach (var t in dash.RootElement.GetProperty("tweaks").EnumerateArray())
        {
            var os = t.GetProperty("os").GetString();
            bool compatible = t.GetProperty("compatible").GetBoolean();
            int state = t.GetProperty("state").GetInt32();

            if ((hostWin11 && os == "Win10") || (!hostWin11 && os == "Win11"))
            {
                mismatches.Add(t);
                Assert.False(compatible);
                Assert.Equal(-1, state);
            }
            else if (!compatible)
            {
                // OS-matching tweaks with optional host components (WindowsFeature/ServiceControl/ScheduledTask)
                // absent on this host legitimately report compatible=false and state=-1.
                Assert.Equal(-1, state);
            }
            else if (os == "All")
            {
                compatibleAllRegistryTweaks.Add(t);
            }
        }

        Assert.NotEmpty(mismatches);
        Assert.True(compatibleAllRegistryTweaks.Count >= 50,
            $"Expected >= 50 compatible os='All' tweaks on host, got {compatibleAllRegistryTweaks.Count}.");
        Assert.Contains(compatibleAllRegistryTweaks, t => t.GetProperty("id").GetString() == "dark-mode-apps");
        Assert.Contains(compatibleAllRegistryTweaks, t => t.GetProperty("id").GetString() == "snap-assist");
    }

    [Fact]
    [Trait("Tier", "2")]
    public void F4_T2_BatchApply_SkipsIncompatibleOsTweaksCleanly()
    {
        using var mem = new IsolatedMemoryFixture("f4_batch_skip");
        using var ffi = new CoreFfiClient();
        using var dash = ffi.GetDashboard(mem.MemoryPath);

        bool hostWin11 = dash.RootElement.GetProperty("system").GetProperty("is_windows_11").GetBoolean();
        var incompat = dash.RootElement.GetProperty("tweaks").EnumerateArray()
            .First(t =>
            {
                var os = t.GetProperty("os").GetString();
                return (hostWin11 && os == "Win10") || (!hostWin11 && os == "Win11");
            });
        Assert.False(incompat.GetProperty("compatible").GetBoolean());
        var incompatId = incompat.GetProperty("id").GetString()!;

        using var batch = ffi.ApplyBatch(mem.MemoryPath, new[] { incompatId }, enable: true, profileName: "OS Mismatch Skip");
        var r = batch.RootElement;
        Assert.True(r.GetProperty("ok").GetBoolean(), r.GetRawText());
        Assert.Equal(0, r.GetProperty("applied_count").GetInt32());
        Assert.Equal(0, r.GetProperty("failed_count").GetInt32());

        var items = r.GetProperty("items").EnumerateArray().ToList();
        Assert.Single(items);
        Assert.True(items[0].GetProperty("ok").GetBoolean());

        using var after = ffi.GetDashboard(mem.MemoryPath);
        Assert.Empty(after.RootElement.GetProperty("memory").GetProperty("baselines").EnumerateObject());
    }

    [Fact]
    [Trait("Tier", "2")]
    public void F4_T2_MemoryBaselineExtensions_DeserializedSafely()
    {
        using var mem = new IsolatedMemoryFixture("f4_ext");
        using var ffi = new CoreFfiClient();

        // Seed schema-v3 memory.mts including PROJECT.md § 2 extensions (task_states, feature_states, mini_apps)
        var extendedV3 = """
            {
              "schema_version": 3,
              "os_display": "Windows 11",
              "build": 26200,
              "baselines": {
                "svc-task-sample": {
                  "tweak_id": "svc-task-sample",
                  "tweak_name": "Sample Task/Feature Baseline",
                  "captured_unix": 1700000000,
                  "entries": [],
                  "task_states": [
                    { "task_path": "\\Microsoft\\Windows\\Application Experience\\Microsoft Compatibility Appraiser", "was_enabled": true }
                  ],
                  "feature_states": [
                    { "feature_name": "Recall", "was_enabled": true }
                  ]
                }
              },
              "mini_apps": [
                {
                  "id": "mini-1",
                  "name": "Sample Utility",
                  "description": "Test",
                  "executable_path": "cmd.exe",
                  "arguments": "/c echo ok",
                  "working_directory": "C:\\Windows\\Temp",
                  "run_as_admin": false,
                  "auto_start": false,
                  "category": "Utility",
                  "created_at": 1700000000
                }
              ],
              "workshop_seeded": true
            }
            """;
        mem.WriteRaw(extendedV3);

        // Trigger a read + atomic save via toggle_favorite
        Assert.True(ffi.ToggleFavorite(mem.MemoryPath, "dark-mode-apps").RootElement.GetProperty("ok").GetBoolean());

        using var savedJson = mem.ReadJson();
        var root = savedJson.RootElement;
        Assert.True(root.TryGetProperty("mini_apps", out var miniApps) && miniApps.GetArrayLength() == 1,
            "Extended field 'mini_apps' must be preserved across load/save.");

        var bl = root.GetProperty("baselines").GetProperty("svc-task-sample");
        Assert.True(bl.TryGetProperty("task_states", out var ts) && ts.GetArrayLength() == 1,
            "Extended baseline field 'task_states' must be preserved across load/save.");
        Assert.True(bl.TryGetProperty("feature_states", out var fs) && fs.GetArrayLength() == 1,
            "Extended baseline field 'feature_states' must be preserved across load/save.");
    }

    [Fact]
    [Trait("Tier", "2")]
    public void F4_T2_ApplyAndRevert_SafeHkcuTweaks_Idempotent()
    {
        using var mem = new IsolatedMemoryFixture("f4_idemp");
        using var ffi = new CoreFfiClient();

        var targets = new (string TweakId, string SubKey, string ValueName)[]
        {
            ("snap-assist", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "SnapAssist"),
            ("advertising-id-off", @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled")
        };

        var originals = new Dictionary<string, object?>();
        foreach (var (tid, subKey, valName) in targets)
        {
            mem.SnapshotHkcuValue(subKey, valName);
            using var k = Registry.CurrentUser.OpenSubKey(subKey, false);
            originals[tid] = k?.GetValue(valName);
        }

        var appliedIds = new List<string>();
        bool tryCompleted = false;
        try
        {
            foreach (var (tid, _, _) in targets)
            {
                using var first = ffi.ApplyTweak(mem.MemoryPath, tid, true);
                Assert.True(first.RootElement.GetProperty("ok").GetBoolean(), first.RootElement.GetRawText());
                appliedIds.Add(tid);
                Assert.Equal(1, first.RootElement.GetProperty("new_state").GetInt32());

                using var second = ffi.ApplyTweak(mem.MemoryPath, tid, true);
                Assert.True(second.RootElement.GetProperty("ok").GetBoolean(), second.RootElement.GetRawText());
                Assert.Equal(1, second.RootElement.GetProperty("new_state").GetInt32());
            }

            foreach (var (tid, subKey, valName) in targets)
            {
                using var rev = ffi.RevertTweak(mem.MemoryPath, tid);
                Assert.True(rev.RootElement.GetProperty("ok").GetBoolean(), rev.RootElement.GetRawText());
                appliedIds.Remove(tid);

                using var k = Registry.CurrentUser.OpenSubKey(subKey, false);
                var current = k?.GetValue(valName);
                if (originals[tid] == null)
                    Assert.Null(current);
                else
                    Assert.Equal(Convert.ToInt32(originals[tid]), Convert.ToInt32(current));
            }

            tryCompleted = true;
        }
        finally
        {
            if (!tryCompleted)
            {
                foreach (var tid in appliedIds)
                {
                    try { ffi.RevertTweak(mem.MemoryPath, tid).Dispose(); }
                    catch { }
                }
            }
        }
    }

    [Fact]
    [Trait("Tier", "2")]
    public void F4_T2_RevertTweakWithoutBaseline_ReturnsCleanError()
    {
        using var mem = new IsolatedMemoryFixture("f4_nobase");
        using var ffi = new CoreFfiClient();
        using var _ = ffi.GetDashboard(mem.MemoryPath);

        using var rev = ffi.RevertTweak(mem.MemoryPath, "dark-mode-apps");
        var r = rev.RootElement;
        Assert.False(r.GetProperty("ok").GetBoolean(), r.GetRawText());
        Assert.False(string.IsNullOrWhiteSpace(r.GetProperty("message").GetString()));
        Assert.True(r.TryGetProperty("new_state", out var stateEl) && stateEl.ValueKind == JsonValueKind.Number,
            $"Revert without baseline must return full OpResult with 'new_state'. Raw: {r.GetRawText()}");
    }
}
