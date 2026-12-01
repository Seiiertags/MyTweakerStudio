using System.IO;
using System.Text;
using System.Text.Json;
using E2E.Harness.Support;
using Xunit;

namespace E2E.Harness.Tests.Core;

[Trait("Suite", "Core")]
[Trait("Feature", "F3")]
public sealed class Feature03SystemDetailsTests
{
    [Fact]
    [Trait("Tier", "1")]
    public void F3_T1_GetSystemDetails_ReturnsOkAndValidOsMetadata()
    {
        using var mem = new IsolatedMemoryFixture("f3_os");
        using var ffi = new CoreFfiClient();
        mem.SeedMinimalV3();

        using var details = ffi.GetSystemDetails(mem.MemoryPath);
        var r = details.RootElement;

        Assert.True(r.GetProperty("ok").GetBoolean(), r.GetRawText());
        var osName = r.GetProperty("os_name").GetString();
        Assert.False(string.IsNullOrWhiteSpace(osName));
        Assert.Contains("Windows", osName, StringComparison.OrdinalIgnoreCase);

        Assert.False(string.IsNullOrWhiteSpace(r.GetProperty("os_display_version").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(r.GetProperty("os_build").GetString()));
        Assert.Equal("x64", r.GetProperty("os_arch").GetString(), ignoreCase: true);
        Assert.Equal(Environment.MachineName, r.GetProperty("hostname").GetString(), ignoreCase: true);
        Assert.True(r.GetProperty("uptime_seconds").GetUInt64() > 0);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void F3_T1_GetSystemDetails_ReturnsRealCpuAndMemoryMetrics()
    {
        using var mem = new IsolatedMemoryFixture("f3_cpu_ram");
        using var ffi = new CoreFfiClient();
        mem.SeedMinimalV3();

        using var details = ffi.GetSystemDetails(mem.MemoryPath);
        var r = details.RootElement;
        Assert.True(r.GetProperty("ok").GetBoolean(), r.GetRawText());

        Assert.False(string.IsNullOrWhiteSpace(r.GetProperty("cpu_name").GetString()));
        uint cores = r.GetProperty("cpu_cores").GetUInt32();
        uint threads = r.GetProperty("cpu_threads").GetUInt32();
        uint mhz = r.GetProperty("cpu_mhz").GetUInt32();
        Assert.True(cores >= 1);
        Assert.True(threads >= cores);
        Assert.True(mhz > 0);

        ulong ramTotal = r.GetProperty("ram_total_mb").GetUInt64();
        ulong ramAvail = r.GetProperty("ram_available_mb").GetUInt64();
        uint ramPct = r.GetProperty("ram_used_percent").GetUInt32();
        Assert.True(ramTotal > 0);
        Assert.True(ramAvail > 0 && ramAvail <= ramTotal);
        Assert.True(ramPct <= 100);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void F3_T1_GetSystemDetails_ReturnsNonEmptyGpusAndDisks()
    {
        using var mem = new IsolatedMemoryFixture("f3_gpu_disk");
        using var ffi = new CoreFfiClient();
        mem.SeedMinimalV3();

        using var details = ffi.GetSystemDetails(mem.MemoryPath);
        var r = details.RootElement;
        Assert.True(r.GetProperty("ok").GetBoolean(), r.GetRawText());

        var gpus = r.GetProperty("gpus").EnumerateArray().ToList();
        Assert.True(gpus.Count >= 1, "Expected at least 1 GPU entry.");
        Assert.All(gpus, g => Assert.False(string.IsNullOrWhiteSpace(g.GetProperty("name").GetString())));

        var disks = r.GetProperty("disks").EnumerateArray().ToList();
        Assert.True(disks.Count >= 1, "Expected at least 1 disk entry.");
        var sysDrive = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
        Assert.Contains(disks, d =>
        {
            var drive = d.GetProperty("drive").GetString() ?? string.Empty;
            double totalGb = d.GetProperty("total_gb").GetDouble();
            double freeGb = d.GetProperty("free_gb").GetDouble();
            return drive.StartsWith(sysDrive.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                && totalGb > 0
                && freeGb >= 0
                && freeGb <= totalGb;
        });
    }

    [Fact]
    [Trait("Tier", "1")]
    public void F3_T1_GetSystemDetails_ReportsDiagnosticsAndVersion130()
    {
        using var mem = new IsolatedMemoryFixture("f3_diag");
        using var ffi = new CoreFfiClient();

        using (var _ = ffi.GetDashboard(mem.MemoryPath)) { }

        using var details = ffi.GetSystemDetails(mem.MemoryPath);
        var r = details.RootElement;
        Assert.True(r.GetProperty("ok").GetBoolean(), r.GetRawText());

        Assert.Equal("1.3.0", r.GetProperty("app_version").GetString());
        Assert.Equal("1.3.0", r.GetProperty("core_dll_version").GetString());
        Assert.Equal(RepoLocator.IsElevated, r.GetProperty("is_admin").GetBoolean());
        Assert.False(string.IsNullOrWhiteSpace(r.GetProperty("uac_status").GetString()));
        Assert.Equal(mem.MemoryPath, r.GetProperty("memory_path").GetString());
        Assert.True(r.GetProperty("memory_valid").GetBoolean());
        Assert.True(r.GetProperty("memory_size_bytes").GetUInt64() > 0);
        Assert.False(r.GetProperty("safe_mode").GetBoolean());
    }

    [Fact]
    [Trait("Tier", "1")]
    public void F3_T1_GetRamInfo_MatchesGlobalMemoryBounds()
    {
        using var ffi = new CoreFfiClient();
        using var ram = ffi.GetRamInfo();
        var r = ram.RootElement;

        ulong totalRam = r.GetProperty("total_ram_mb").GetUInt64();
        ulong availRam = r.GetProperty("available_ram_mb").GetUInt64();
        uint loadPct = r.GetProperty("memory_load_percent").GetUInt32();
        ulong totalPage = r.GetProperty("total_pagefile_mb").GetUInt64();
        ulong availPage = r.GetProperty("available_pagefile_mb").GetUInt64();

        Assert.True(totalRam > 0);
        Assert.True(availRam > 0 && availRam <= totalRam);
        Assert.True(loadPct <= 100);
        Assert.True(totalPage > 0);
        Assert.True(availPage <= totalPage);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void F3_T2_GetSystemDetails_CorruptMemoryPath_ReportsMemoryValidFalseWithoutCrashing()
    {
        using var mem = new IsolatedMemoryFixture("f3_corrupt");
        using var ffi = new CoreFfiClient();

        var corruptBytes = Encoding.UTF8.GetBytes("{not-valid-json");
        mem.WriteBytes(corruptBytes);

        using var details = ffi.GetSystemDetails(mem.MemoryPath);
        var r = details.RootElement;

        Assert.True(r.GetProperty("ok").GetBoolean(), r.GetRawText());
        Assert.False(r.GetProperty("memory_valid").GetBoolean(), "Corrupt memory.mts must report memory_valid=false.");
        Assert.False(string.IsNullOrWhiteSpace(r.GetProperty("os_name").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(r.GetProperty("cpu_name").GetString()));
        Assert.Equal(corruptBytes, mem.ReadBytes());
    }

    [Fact]
    [Trait("Tier", "2")]
    public void F3_T2_GetSystemDetails_NonExistentMemoryPath_ReportsGracefully()
    {
        using var mem = new IsolatedMemoryFixture("f3_missing");
        using var ffi = new CoreFfiClient();

        var missingPath = Path.Combine(mem.WorkspaceDir, "nonexistent_dir", "memory.mts");
        using var details = ffi.GetSystemDetails(missingPath);
        var r = details.RootElement;

        Assert.True(r.GetProperty("ok").GetBoolean(), r.GetRawText());
        Assert.False(r.GetProperty("memory_valid").GetBoolean());
        Assert.Equal(0, r.GetProperty("baselines_count").GetInt32());
        Assert.Equal(0, r.GetProperty("mods_count").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(r.GetProperty("os_name").GetString()));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void F3_T2_GetSystemDetails_NullMemoryPath_ReturnsStructuredError()
    {
        using var ffi = new CoreFfiClient();
        var raw = ffi.GetSystemDetailsRawFromPtr(nint.Zero);
        using var doc = JsonDocument.Parse(raw);
        var r = doc.RootElement;

        Assert.False(r.GetProperty("ok").GetBoolean(), raw);
        Assert.False(string.IsNullOrWhiteSpace(r.GetProperty("message").GetString()), raw);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void F3_T2_GetSystemDetails_ReflectsBaselinesAndModsCounts()
    {
        using var mem = new IsolatedMemoryFixture("f3_counts");
        using var ffi = new CoreFfiClient();

        using (var _ = ffi.GetDashboard(mem.MemoryPath)) { }

        var hkcuPath = mem.CreateIsolatedHkcuPath("sysdetails_counts");
        var tweakJson = JsonSerializer.Serialize(new
        {
            id = "e2e-sysdetails-ct",
            author_id = "e2e",
            author_name = "E2E",
            name = "Count Check Tweak",
            description = "Test",
            category = "Appearance",
            os = "All",
            ops = new[] { new { hive = "HKCU", path = hkcuPath, value_name = "Flag", value_type = "DWORD", on_value = "1", off_value = "0" } },
            created_unix = 0
        });
        Assert.True(ffi.SaveCustomTweak(mem.MemoryPath, tweakJson).RootElement.GetProperty("ok").GetBoolean());
        Assert.True(ffi.ApplyTweak(mem.MemoryPath, "e2e-sysdetails-ct", true).RootElement.GetProperty("ok").GetBoolean());

        var modJson = JsonSerializer.Serialize(new
        {
            id = "e2e-sysdetails-mod",
            kind = "app_mod",
            author_id = "e2e",
            author_name = "E2E",
            name = "Count Check Mod",
            version = "1.0.0",
            description = "Test",
            enabled = false
        });
        Assert.True(ffi.SaveMod(mem.MemoryPath, modJson).RootElement.GetProperty("ok").GetBoolean());

        using var details = ffi.GetSystemDetails(mem.MemoryPath);
        var r = details.RootElement;
        Assert.True(r.GetProperty("ok").GetBoolean(), r.GetRawText());
        Assert.True(r.GetProperty("baselines_count").GetInt32() >= 1);
        Assert.True(r.GetProperty("mods_count").GetInt32() >= 4); // 3 seeded + 1 added
    }

    [Fact]
    [Trait("Tier", "2")]
    public void F3_T2_GetDashboardSystemAndDetails_AgreeOnOsBuildAndAdmin()
    {
        using var mem = new IsolatedMemoryFixture("f3_agree");
        using var ffi = new CoreFfiClient();

        using var dash = ffi.GetDashboard(mem.MemoryPath);
        using var details = ffi.GetSystemDetails(mem.MemoryPath);

        var sys = dash.RootElement.GetProperty("system");
        var det = details.RootElement;
        Assert.True(det.GetProperty("ok").GetBoolean(), det.GetRawText());

        var buildNum = sys.GetProperty("build").GetUInt32().ToString();
        Assert.Contains(buildNum, det.GetProperty("os_build").GetString(), StringComparison.Ordinal);
        Assert.Equal(sys.GetProperty("is_admin").GetBoolean(), det.GetProperty("is_admin").GetBoolean());
        Assert.Equal(sys.GetProperty("total_ram_mb").GetUInt64(), det.GetProperty("ram_total_mb").GetUInt64());
    }
}
