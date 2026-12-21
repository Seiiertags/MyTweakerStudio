using System.IO;
using System.Security.Cryptography;
using Microsoft.Win32;
using WinTweakStudio.Models;
using WinTweakStudio.Services;
using Xunit;

namespace MyTweakerStudio.Tests;

public sealed class ReliabilityRegressionTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("mts_regression_").FullName;
    private string MemoryPath => Path.Combine(_directory, "memory.mts");

    [Fact]
    public void SingleInstance_ForwardsPluginPathToExistingInstance()
    {
        var name = "mts-regression-" + Guid.NewGuid().ToString("N");
        using var received = new ManualResetEventSlim();
        string? actual = null;
        using var first = new SingleInstanceService(name, path => { actual = path; received.Set(); });
        using var second = new SingleInstanceService(name, _ => throw new InvalidOperationException("Second listener started"));
        Assert.True(first.IsPrimary);
        Assert.False(second.IsPrimary);
        var expected = Path.Combine(_directory, "плагин with spaces.mtp");
        second.Forward(expected);
        Assert.True(received.Wait(TimeSpan.FromSeconds(5)));
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void EmbeddedFile_RepairsSameLengthCorruption()
    {
        var path = Path.Combine(_directory, "core.dll");
        byte[] expected = [1, 2, 3, 4];
        File.WriteAllBytes(path, [4, 3, 2, 1]);
        EmbeddedFile.Ensure(path, expected);
        Assert.Equal(expected, File.ReadAllBytes(path));
        EmbeddedFile.Ensure(path, expected);
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));
    }

    [Fact]
    public void PortableFlag_IsRespectedBeforeFirstMemoryFileExists()
    {
        Assert.False(CoreBridge.UsesPortableMemory(_directory));
        File.WriteAllText(Path.Combine(_directory, "portable.flag"), "");
        Assert.True(CoreBridge.UsesPortableMemory(_directory));
        Assert.False(File.Exists(MemoryPath));
    }

    [Fact]
    public void Dashboard_ErrorIsNotConvertedToEmptyHealthyState()
    {
        var error = Assert.Throws<InvalidDataException>(() => NativeJson.Deserialize<DashboardPayload>("{\"ok\":false,\"message\":\"corrupted memory\"}"));
        Assert.Contains("corrupted memory", error.Message);
        Assert.Throws<InvalidDataException>(() => NativeJson.Deserialize<DashboardPayload>("{}"));
        Assert.Throws<InvalidDataException>(() => NativeJson.Deserialize<SimpleResult>("null"));
        Assert.Throws<InvalidDataException>(() => NativeJson.Deserialize<SimpleResult>(""));
        Assert.Throws<InvalidDataException>(() => NativeJson.Deserialize<RamOptimizeResult>("{\"ok\":false,\"message\":\"busy\"}"));
    }

    [Fact]
    public void CorruptMemory_IsReportedByActualFfiWithoutOverwritingFile()
    {
        File.WriteAllText(MemoryPath, "broken-json");
        Assert.Throws<InvalidDataException>(() => CoreBridge.GetDashboard(MemoryPath));
        Assert.Equal("broken-json", File.ReadAllText(MemoryPath));
    }

    [Fact]
    public void RevertAll_ContractPreservesRestartFlags()
    {
        var result = NativeJson.Deserialize<RevertAllResult>("{\"ok\":true,\"restart_explorer\":true,\"requires_reboot\":true}");
        Assert.True(result.RestartExplorer);
        Assert.True(result.RequiresReboot);
        Assert.Equal(-1, NativeJson.Deserialize<OpResult>("{\"ok\":false}").NewState);
    }

    [Fact]
    public async Task FailedSettingsSave_DoesNotAcceptConsentOrReplaceUiState()
    {
        CoreBridge.GetDashboard(MemoryPath);
        using var state = new AppState(MemoryPath);
        var previous = state.Payload.Memory.Customization;
        using var heldFile = new FileStream(MemoryPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var result = await state.SaveCustomizationAsync(new AppCustomization { EulaAccepted = true, Language = "en" }, null);
        Assert.False(result);
        Assert.Same(previous, state.Payload.Memory.Customization);
        Assert.False(state.Payload.Memory.Customization.EulaAccepted);
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("C:\\escape")]
    [InlineData("bad/name")]
    [InlineData("CON")]
    [InlineData("COM1.extra")]
    public void Compiler_RejectsUnsafeIdBeforeCallingNativeCompiler(string id)
    {
        var result = NativeModService.CompileModSource(id, "not compilable");
        Assert.False(result.Ok);
    }

    [Fact]
    public void ConcurrentFfiWrites_DoNotLoseFavorites()
    {
        CoreBridge.GetDashboard(MemoryPath);
        Parallel.For(0, 48, index =>
        {
            var result = CoreBridge.ToggleFavorite(MemoryPath, "regression-" + index);
            Assert.True(result.Ok, result.Message);
        });
        var favorites = CoreBridge.GetDashboard(MemoryPath).Memory.Favorites;
        Assert.Equal(48, favorites.Count(id => id.StartsWith("regression-", StringComparison.Ordinal)));
    }

    [Fact]
    public void PluginDllPaths_RejectUnmanagedUncAndAlternateStreams()
    {
        Assert.False(NativeModService.IsManagedDllPath(Path.Combine(_directory, "mod.dll")));
        Assert.False(NativeModService.IsManagedDllPath(@"\\server\share\mod.dll"));
        Assert.False(NativeModService.IsManagedDllPath(Path.Combine(NativeModService.ModsCacheDir, "mod.dll:stream.dll")));
        Assert.True(NativeModService.IsManagedDllPath(Path.Combine(NativeModService.ModsCacheDir, "regression.dll")));
    }

    [Fact]
    public void ApplyTweak_DoesNotChangeRegistryWhenSnapshotCannotBeSaved()
    {
        var keyPath = @"Software\MyTweakerStudio.Tests\" + Guid.NewGuid().ToString("N");
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(keyPath);
            key.SetValue("Value", 7, RegistryValueKind.DWord);
            var saved = CoreBridge.SaveCustomTweak(MemoryPath, new CustomTweakSnapshot
            {
                Id = "regression-snapshot", Name = "Snapshot regression",
                Ops = [new CustomRegistryOp { Hive = "HKCU", Path = keyPath, ValueName = "Value", OnValue = "9", OffValue = "7" }]
            });
            Assert.True(saved.Ok, saved.Message);
            var before = File.ReadAllBytes(MemoryPath);
            using (var heldFile = new FileStream(MemoryPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var result = CoreBridge.ApplyTweak(MemoryPath, "regression-snapshot", true);
                Assert.False(result.Ok);
                Assert.Equal(7, key.GetValue("Value"));
            }
            Assert.Equal(before, File.ReadAllBytes(MemoryPath));
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false); }
    }

    private MtpPluginPackage Sign(MtpPluginPayload payload, string? minAppVersion = null)
    {
        var keyDir = Path.Combine(_directory, "test_keys");
        PluginSystemService.GenerateDeveloperKeyPair(keyDir);
        return PluginSystemService.CreateSignedPackage("Regression", "1.0.0", "Test author", "Test", payload, keyDir: keyDir, minAppVersion: minAppVersion);
    }

    [Theory]
    [InlineData("1.3.2-alpha", "1.3.2", -1)]
    [InlineData("1.3.2-alpha.2", "1.3.2-alpha.10", -1)]
    [InlineData("1.3.2+build.1", "1.3.2+build.2", 0)]
    [InlineData("2.0.0", "1.9.9", 1)]
    public void Plugin_VersionComparisonHandlesPrereleases(string left, string right, int expected)
        => Assert.Equal(expected, Math.Sign(PluginSystemService.CompareSemVer(left, right)));

    [Theory]
    [InlineData("invalid")]
    [InlineData("999999999999999999999.0.0")]
    [InlineData("1.3.2garbage")]
    [InlineData("1.3.2-01")]
    public void Plugin_InvalidRequiredVersionCannotBypassVersionGate(string minimum)
    {
        var package = Sign(new MtpPluginPayload(), minAppVersion: minimum);
        Assert.False(PluginSystemService.VerifyPackage(package).IsSafeToInstall);
    }

    [Fact]
    public void Plugin_SignedNullListsAreRejectedWithoutException()
    {
        var package = Sign(new MtpPluginPayload());
        package.Payload.CustomTweaks = null!;
        Assert.False(PluginSystemService.VerifyPackage(package).IsSafeToInstall);
    }

    [Fact]
    public void Plugin_DeclaredAlgorithmMustMatchSigningCurve()
    {
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        var package = new MtpPluginPackage
        {
            Name = "Wrong curve",
            Version = "1.0.0",
            Author = "Test",
            Description = "Test",
            Algorithm = MtpPluginPackage.DefaultAlgorithm,
            SignerPublicKeySpkiB64 = Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo()),
            SignatureB64 = Convert.ToBase64String(signer.SignData(new byte[] { 1, 2, 3 }, HashAlgorithmName.SHA256))
        };
        Assert.False(PluginSystemService.VerifyPackage(package).IsSafeToInstall);
    }

    [Fact]
    public void Plugin_LateInvalidComponentLeavesOriginalMemoryUnchanged()
    {
        CoreBridge.GetDashboard(MemoryPath);
        var before = File.ReadAllBytes(MemoryPath);
        var package = Sign(new MtpPluginPayload
        {
            CustomTweaks = [new CustomTweakSnapshot { Id = "regression-valid", Name = "Valid" }],
            Mods = [new WorkshopMod { Id = "../invalid", Name = "Invalid" }]
        });
        Assert.False(PluginSystemService.InstallPackage(MemoryPath, package).Ok);
        Assert.Equal(before, File.ReadAllBytes(MemoryPath));
    }

    [Fact]
    public void Plugin_InstallationPreservesSignedInputAndCommitsAllComponents()
    {
        var package = Sign(new MtpPluginPayload
        {
            CustomTweaks = [new CustomTweakSnapshot { Name = "Generated ID" }],
            CustomProfiles = [new CustomProfile { Id = "regression-profile", Name = "Profile" }]
        });
        var result = PluginSystemService.InstallPackage(MemoryPath, package);
        Assert.True(result.Ok, result.Message);
        Assert.True(result.DataInstalled);
        Assert.Empty(package.Payload.CustomTweaks[0].Id);
        Assert.True(PluginSystemService.VerifyPackage(package).IsSignatureMathematicallyValid);
        var memory = CoreBridge.GetDashboard(MemoryPath).Memory;
        Assert.Contains(memory.CustomTweaks, t => t.Id == "mtp.generated-id");
        Assert.Contains(memory.CustomProfiles, p => p.Id == "regression-profile");
        Assert.Empty(Directory.GetFiles(_directory, "*.install-*.tmp"));
    }

    [Fact]
    public void Plugin_RequiresConsentBeforeAnyWriteForSystemChanges()
    {
        var package = Sign(new MtpPluginPayload { EnableAutostart = true });
        var result = PluginSystemService.InstallPackage(MemoryPath, package);
        Assert.False(result.Ok);
        Assert.False(result.DataInstalled);
        Assert.False(File.Exists(MemoryPath));
    }

    [Fact]
    public void Plugin_DuplicateIdsAreRejectedBeforeWriting()
    {
        var package = Sign(new MtpPluginPayload
        {
            CustomTweaks = [new CustomTweakSnapshot { Id = "same", Name = "One" }],
            Mods = [new WorkshopMod { Id = "same", Name = "Two" }]
        });
        Assert.False(PluginSystemService.InstallPackage(MemoryPath, package).Ok);
        Assert.False(File.Exists(MemoryPath));
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);
}
