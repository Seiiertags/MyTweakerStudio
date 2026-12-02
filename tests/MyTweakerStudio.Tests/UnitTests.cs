using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using WinTweakStudio.Models;
using WinTweakStudio.Services;
using WinTweakStudio.Themes;
using Xunit;

namespace MyTweakerStudio.Tests;

[Collection("WpfTheme")]
public class UnitTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "build.ps1")) &&
                Directory.Exists(Path.Combine(dir.FullName, "native-mod-sdk")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Repository root with build.ps1 not found.");
    }

    [Fact]
    public async Task MiniAppManager_FullLifecycle_StartsCapturesStdoutAndStopsCleanly()
    {
        var tempDir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "mts_test_mini_" + Guid.NewGuid().ToString("N")[..8])).FullName;
        var memPath = Path.Combine(tempDir, "memory.mts");
        var scriptPath = Path.Combine(tempDir, "hello_wait.cmd");
        File.WriteAllText(scriptPath, "@echo off\r\necho MINIAPP_HELLO_130\r\nping -n 8 127.0.0.1 >nul\r\n");

        using var mgr = new MiniAppManager();
        var cfg = new MiniAppConfig
        {
            Id = "mini-test-01",
            Name = "Test Echo Runner",
            Category = "Утилиты",
            Description = "E2E temp cmd script",
            ExecutablePath = scriptPath,
            WorkingDirectory = tempDir,
            RunAsAdmin = false
        };

        try
        {
            var saveRes = WorkshopBridge.SaveMiniApp(memPath, cfg);
            Assert.True(saveRes.Ok, saveRes.Message);

            var dash = CoreBridge.GetDashboard(memPath);
            Assert.Contains(dash.Memory.MiniApps, a => a.Id == cfg.Id && a.Name == cfg.Name);

            var (ok, msg) = mgr.Start(cfg);
            Assert.True(ok, msg);
            Assert.True(mgr.IsRunning(cfg.Id));
            Assert.NotNull(mgr.GetPid(cfg.Id));

            // Wait up to 3s for stdout capture
            bool sawOutput = false;
            for (int i = 0; i < 30; i++)
            {
                var logs = mgr.GetLogs(cfg.Id);
                if (logs.Any(l => l.Contains("MINIAPP_HELLO_130", StringComparison.Ordinal)))
                {
                    sawOutput = true;
                    break;
                }
                await Task.Delay(100);
            }
            Assert.True(sawOutput, "Expected captured stdout line MINIAPP_HELLO_130 from MiniAppManager.");

            var (stopOk, stopMsg) = mgr.Stop(cfg.Id);
            Assert.True(stopOk, stopMsg);
            Assert.False(mgr.IsRunning(cfg.Id));

            var delRes = WorkshopBridge.DeleteMiniApp(memPath, cfg.Id);
            Assert.True(delRes.Ok, delRes.Message);

            var dashAfter = CoreBridge.GetDashboard(memPath);
            Assert.DoesNotContain(dashAfter.Memory.MiniApps, a => a.Id == cfg.Id);
        }
        finally
        {
            mgr.Stop(cfg.Id);
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public async Task NativeModService_CompileValidateAttachLogDetach_EndToEnd()
    {
        var root = FindRepoRoot();
        var sampleCppPath = Path.Combine(root, "native-mod-sdk", "sample_hook_mod.cpp");
        var sourceCode = File.ReadAllText(sampleCppPath);

        var parsed = NativeModService.ParseWindhawkHeader(sourceCode);
        Assert.Equal("Sample Safe Hook Mod", parsed.Name);
        Assert.Contains("notepad.exe", parsed.Includes);

        var parsedYaml = NativeModService.ParseYamlSettings(
            "- logMode: verbose\n  $name: Log Mode\n  $options:\n  - quiet: Quiet\n  - verbose: Verbose\n- flag: true\n  $name: Flag");
        Assert.Equal(2, parsedYaml.Count);
        Assert.Equal("select", parsedYaml[0].FieldType);
        Assert.Equal("bool", parsedYaml[1].FieldType);

        var tempDir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "mts_test_hook_" + Guid.NewGuid().ToString("N")[..8])).FullName;
        var outDll = Path.Combine(tempDir, "sample_test_hook.dll");
        Process? child = null;

        try
        {
            var compileRes = WorkshopBridge.CompileModCpp(sourceCode, "test-hook-mod", outDll);
            Assert.True(compileRes.Ok, $"C++ compile failed: {compileRes.Message}\n{compileRes.CompilerLog}");
            Assert.True(File.Exists(outDll));

            var valRes = WorkshopBridge.ValidateModDll(outDll);
            Assert.True(valRes.Ok, valRes.Message);
            Assert.Equal("x64", valRes.Arch);
            Assert.True(valRes.HasWhInit);
            Assert.True(valRes.HasWhUninit);
            Assert.True(valRes.HasWtsEngine);

            // Launch an isolated 64-bit benign target process
            child = Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -Command \"Start-Sleep -Seconds 15\"",
                UseShellExecute = false,
                CreateNoWindow = true
            });
            Assert.NotNull(child);
            await Task.Delay(500);
            Assert.False(child!.HasExited);

            var attach = WorkshopBridge.AttachNativeMod(
                "test-hook-mod",
                outDll,
                [],
                [],
                new Dictionary<string, string> { ["sampleKey"] = "1" },
                (uint)child.Id);

            Assert.True(attach.Ok, $"Attach failed: {attach.Message} ({string.Join("; ", attach.Errors)})");
            Assert.Contains((uint)child.Id, attach.AttachedPids);
            Assert.False(child.HasExited, "Target process exited unexpectedly after DLL attach.");

            var logs = WorkshopBridge.GetNativeModLogs("test-hook-mod", outDll);
            Assert.True(logs.Ok);
            Assert.Contains((uint)child.Id, logs.ActivePids);
            Assert.Contains(logs.Logs, l => l.Line.Contains("Wh_ModInit", StringComparison.OrdinalIgnoreCase));

            var detach = WorkshopBridge.DetachNativeMod(outDll, (uint)child.Id);
            Assert.True(detach.Ok, $"Detach failed: {detach.Message} ({string.Join("; ", detach.Errors)})");
            Assert.Contains((uint)child.Id, detach.DetachedPids);
            Assert.False(child.HasExited, "Target process exited unexpectedly after DLL detach.");
        }
        finally
        {
            if (child != null)
            {
                try { if (!child.HasExited) child.Kill(true); child.Dispose(); } catch { }
            }
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public void NativeModEngine_InvalidDllAndProtectedProcess_FailSafely()
    {
        var tempDir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "mts_test_bad_" + Guid.NewGuid().ToString("N")[..8])).FullName;
        var bogusDll = Path.Combine(tempDir, "corrupt_mod.dll");
        File.WriteAllBytes(bogusDll, [0x01, 0x02, 0x03, 0x04, 0xFF]);

        try
        {
            var val = WorkshopBridge.ValidateModDll(bogusDll);
            Assert.False(val.Ok);

            var attachBad = WorkshopBridge.AttachNativeMod("bad-mod", bogusDll, [], [], null, (uint)Environment.ProcessId);
            Assert.False(attachBad.Ok);

            // Attempt against System PID 4 must be safely blocked
            var attachSys = WorkshopBridge.AttachNativeMod("sys-mod", bogusDll, [], [], null, 4);
            Assert.False(attachSys.Ok);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public void ThemeManager_PresetsAndAppModOverrides_ApplyDistinctBrushesAndNotify()
    {
        Exception? threadEx = null;
        var t = new Thread(() =>
        {
            try
            {
                if (Application.Current == null)
                {
                    new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                }

                Assert.True(ThemeManager.Presets.Count >= 6);
                Assert.Equal(ThemeManager.Presets.Count, ThemeManager.Presets.Select(p => p.BgHex).Distinct().Count());

                int notified = 0;
                ThemeManager.ThemeApplied += () => notified++;

                ThemeManager.Apply(new AppCustomization
                {
                    ThemeId = "obsidian-violet",
                    AccentHex = "#A58BFF",
                    Backdrop = "mica"
                }, null, null, force: true);
                var darkBg = ((SolidColorBrush)Application.Current!.Resources["BgBrush"]).Color;

                ThemeManager.Apply(new AppCustomization
                {
                    ThemeId = "frost-light",
                    AccentHex = "#6D5DF6",
                    Backdrop = "solid"
                }, null, null, force: true);
                var lightBg = ((SolidColorBrush)Application.Current.Resources["BgBrush"]).Color;

                Assert.NotEqual(darkBg, lightBg);
                Assert.Equal(255, lightBg.A); // solid backdrop keeps opaque background alpha
                Assert.True(notified >= 2);

                var mod = new WorkshopMod
                {
                    Id = "ui-override",
                    Kind = "app_mod",
                    Enabled = true,
                    AccentOverride = "#00F5D4",
                    HeroTitleOverride = "Cyber HUD",
                    HeroBadgeOverride = "HUD OVERRIDE"
                };
                ThemeManager.Apply(new AppCustomization { ThemeId = "obsidian-violet" }, null, [mod], force: true);
                var accent = ((SolidColorBrush)Application.Current.Resources["AccentBrush"]).Color;
                Assert.Equal(Color.FromRgb(0x00, 0xF5, 0xD4), accent);
                Assert.Equal(("Cyber HUD", "HUD OVERRIDE"), ThemeManager.ActiveHudOverrides);
            }
            catch (Exception ex)
            {
                threadEx = ex;
            }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (threadEx != null) throw new Exception("STA ThemeManager test failed", threadEx);
    }

    [Fact]
    public void SystemDetails_PopulatesHardwareOsAndMemoryDiagnostics()
    {
        var tempDir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "mts_test_sys_" + Guid.NewGuid().ToString("N")[..8])).FullName;
        var memPath = Path.Combine(tempDir, "memory.mts");
        try
        {
            var details = WorkshopBridge.GetSystemDetails(memPath);
            Assert.True(details.Ok, details.Message);
            Assert.False(string.IsNullOrWhiteSpace(details.OsName));
            Assert.False(string.IsNullOrWhiteSpace(details.CpuName));
            Assert.True(details.CpuCores > 0);
            Assert.True(details.RamTotalMb > 0);
            Assert.NotEmpty(details.Disks);
            Assert.Equal("1.3.0", details.AppVersion);
            Assert.Equal("1.3.0", details.CoreDllVersion);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public void EmergencyRecovery_NormalBootLeavesDesktopUntouched_AndRecoveryCreatesRegAndBat()
    {
        var tempDir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "mts_test_rec_" + Guid.NewGuid().ToString("N")[..8])).FullName;
        var fakeDesktop = Directory.CreateDirectory(Path.Combine(tempDir, "FakeDesktop")).FullName;
        var memPath = Path.Combine(tempDir, "memory.mts");

        try
        {
            // Seed a baseline directly into memory.mts without touching real Windows registry
            var seed = new MemoryFile
            {
                SchemaVersion = 3,
                Baselines = new Dictionary<string, BaselineRecord>
                {
                    ["test-tweak"] = new BaselineRecord
                    {
                        TweakId = "test-tweak",
                        TweakName = "Sample Test Tweak",
                        CapturedUnix = 1700000000,
                        Entries =
                        [
                            new BaselineEntry
                            {
                                Hive = "HKCU",
                                Path = "Software\\MyTweakerStudioTest\\Sub",
                                ValueName = "TestDword",
                                Existed = true,
                                RegType = 4,
                                DataHex = "01000000"
                            }
                        ]
                    }
                }
            };
            File.WriteAllText(memPath, System.Text.Json.JsonSerializer.Serialize(seed));

            // 1. Normal boot: recovery folder MUST NOT appear
            var normalRes = WorkshopBridge.CheckAndPrepareRecovery(memPath, fakeDesktop, simulate: false);
            Assert.True(normalRes.Ok);
            Assert.False(normalRes.Triggered);
            Assert.False(Directory.Exists(Path.Combine(fakeDesktop, "MyTweakerStudio_Recovery")));

            // 2. Crash recovery flag present: folder MUST appear with .reg + .bat + README
            File.WriteAllText(Path.Combine(tempDir, "crash_recovery.flag"), "crash");
            var crashRes = WorkshopBridge.CheckAndPrepareRecovery(memPath, fakeDesktop, simulate: false);
            Assert.True(crashRes.Ok);
            Assert.True(crashRes.Triggered);
            var recDir = Path.Combine(fakeDesktop, "MyTweakerStudio_Recovery");
            Assert.True(Directory.Exists(recDir));
            var regText = File.ReadAllText(Path.Combine(recDir, "01_rollback_all.reg"));
            var batText = File.ReadAllText(Path.Combine(recDir, "02_rollback_all.bat"));
            Assert.Contains("Windows Registry Editor Version 5.00", regText);
            Assert.Contains("\"TestDword\"=dword:00000001", regText);
            Assert.Contains("reg import", batText);
            Assert.True(File.Exists(Path.Combine(recDir, "README_RECOVERY.txt")));
            Assert.False(File.Exists(Path.Combine(tempDir, "crash_recovery.flag")));
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public void Localization_And_PackageSecurity_WorkAsExpected()
    {
        var tempDir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "mts_test_loc_" + Guid.NewGuid().ToString("N")[..8])).FullName;
        var memPath = Path.Combine(tempDir, "memory.mts");
        var samplePs1 = Path.Combine(tempDir, "sample.ps1");
        File.WriteAllText(samplePs1, "Write-Output 'ok'");

        try
        {
            Loc.ApplySetting("en", notify: false);
            Assert.Equal("Windows Tweaks", Loc.T("nav_tweaks"));
            Assert.Equal("Services & Tasks", Loc.CategoryLabel("Services"));
            Assert.Contains("User Responsibility", Loc.EulaFullText(), StringComparison.OrdinalIgnoreCase);

            Loc.ApplySetting("ru", notify: false);
            Assert.Equal("Твики Windows", Loc.T("nav_tweaks"));
            Assert.Equal("Службы и Задачи", Loc.CategoryLabel("Services"));
            Assert.Contains("Ответственность пользователя", Loc.EulaFullText(), StringComparison.OrdinalIgnoreCase);

            var cfg = new AppCustomization { Language = "en", EulaAccepted = true };
            var save = CoreBridge.SaveCustomization(memPath, cfg);
            Assert.True(save.Ok, save.Message);
            var dash = CoreBridge.GetDashboard(memPath);
            Assert.Equal("en", dash.Memory.Customization.Language);
            Assert.True(dash.Memory.Customization.EulaAccepted);

            var secScript = WorkshopBridge.InspectPackageSecurity(samplePs1);
            Assert.True(secScript.Exists);
            Assert.Equal(64, secScript.Sha256.Length);
            Assert.False(secScript.IsSigned);

            var notepadPath = Path.Combine(Environment.SystemDirectory, "notepad.exe");
            if (File.Exists(notepadPath))
            {
                var secExe = WorkshopBridge.InspectPackageSecurity(notepadPath);
                Assert.True(secExe.Exists);
                Assert.Equal(64, secExe.Sha256.Length);
            }
        }
        finally
        {
            Loc.ApplySetting("auto", notify: false);
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public void MtpPlugin_SignVerify_RejectsTampering_DetectsThirdParty_AndInstallsToMemory()
    {
        var tempDir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "mts_test_mtp_" + Guid.NewGuid().ToString("N")[..8])).FullName;
        var keyDir1 = Path.Combine(tempDir, "keys1");
        var keyDir2 = Path.Combine(tempDir, "keys2");
        var memPath = Path.Combine(tempDir, "memory.mts");
        var mtpPath = Path.Combine(tempDir, "hotfix.mtp");
        var tamperedPath = Path.Combine(tempDir, "tampered.mtp");
        var backupPath = Path.Combine(tempDir, "author.mtkey");

        try
        {
            // 1. Keypair generation + DPAPI encryption at rest
            var (pubB64, fp) = PluginSystemService.GenerateDeveloperKeyPair(keyDir1);
            Assert.False(string.IsNullOrWhiteSpace(pubB64));
            Assert.Equal(16, fp.Length);
            Assert.True(PluginSystemService.HasLocalAuthorPrivateKey(keyDir1));

            // 2. Encrypted .mtkey backup export & restore into clean folder
            PluginSystemService.ExportEncryptedKeyBackup(backupPath, "StrongPass!2026", keyDir1);
            var restoredFp = PluginSystemService.ImportEncryptedKeyBackup(backupPath, "StrongPass!2026", keyDir2);
            Assert.Equal(fp, restoredFp);

            // 3. Sign .mtp package with restored DPAPI key
            var payload = new MtpPluginPayload
            {
                CustomTweaks =
                [
                    new CustomTweakSnapshot
                    {
                        Id = "mtp.test.tweak",
                        Name = "Test Plugin Tweak",
                        Description = "Safe test tweak delivered via .mtp",
                        Category = "Performance",
                        Ops = [new CustomRegistryOp { Hive = "HKCU", Path = @"Software\MyTweakerTest", ValueName = "Enabled", ValueType = "DWORD", OnValue = "1", OffValue = "0" }]
                    }
                ],
                Mods =
                [
                    new WorkshopMod
                    {
                        Id = "mtp.test.mod",
                        Kind = "windows_mod",
                        Name = "Test Plugin Mod",
                        Version = "1.0.1",
                        Description = "Delivered via signed plugin"
                    }
                ],
                CustomProfiles =
                [
                    new CustomProfile
                    {
                        Id = "mtp.test.profile",
                        Name = "Hotfix Bundle",
                        Description = "Profile from plugin",
                        TweakIds = ["mtp.test.tweak"]
                    }
                ]
            };

            var pkg = PluginSystemService.CreateSignedPackage(
                "Hotfix 1.3.1", "1.3.1", "AuthorTester", "Fixes edge bugs cleanly",
                payload, changelog: "• Fixed edge bug #1", keyDir: keyDir2);
            PluginSystemService.SavePackageToFile(mtpPath, pkg);

            // Verify against matching official public key -> OfficialAuthor
            var officialVerify = PluginSystemService.VerifyFile(mtpPath, officialPublicKeyOverrideB64: pubB64);
            Assert.Equal(MtpSignatureStatus.OfficialAuthor, officialVerify.Status);
            Assert.True(officialVerify.IsSignatureMathematicallyValid);
            Assert.True(officialVerify.IsOfficialAuthor);
            Assert.True(officialVerify.IsSafeToInstall);

            // Verify same package against app's real embedded public key -> ThirdPartyValid (cannot spoof official key!)
            var thirdPartyVerify = PluginSystemService.VerifyFile(mtpPath);
            Assert.Equal(MtpSignatureStatus.ThirdPartyValid, thirdPartyVerify.Status);
            Assert.True(thirdPartyVerify.IsSignatureMathematicallyValid);
            Assert.False(thirdPartyVerify.IsOfficialAuthor);

            // 4. Tamper with signed .mtp file -> must fail verification and block installation
            var raw = File.ReadAllText(mtpPath);
            var tampered = raw.Replace("Fixes edge bugs cleanly", "Fixes edge bugs hacked!");
            Assert.NotEqual(raw, tampered);
            File.WriteAllText(tamperedPath, tampered);

            var tamperVerify = PluginSystemService.VerifyFile(tamperedPath, officialPublicKeyOverrideB64: pubB64);
            Assert.Equal(MtpSignatureStatus.Tampered, tamperVerify.Status);
            Assert.False(tamperVerify.IsSafeToInstall);
            var blockedInstall = PluginSystemService.InstallPackage(memPath, tamperVerify.Package!, allowThirdParty: true, officialPublicKeyOverrideB64: pubB64);
            Assert.False(blockedInstall.Ok);

            // 5. Install valid package into isolated memory.mts
            var okInstall = PluginSystemService.InstallPackage(memPath, officialVerify.Package!, allowThirdParty: true, officialPublicKeyOverrideB64: pubB64);
            Assert.True(okInstall.Ok, okInstall.Message);
            Assert.Equal(1, okInstall.InstalledTweaks);
            Assert.Equal(1, okInstall.InstalledMods);
            Assert.Equal(1, okInstall.InstalledProfiles);

            var dash = CoreBridge.GetDashboard(memPath);
            Assert.Contains(dash.Memory.CustomTweaks, t => t.Id == "mtp.test.tweak");
            Assert.Contains(dash.Memory.Mods, m => m.Id == "mtp.test.mod");
            Assert.Contains(dash.Memory.CustomProfiles, p => p.Id == "mtp.test.profile");

            // 6. Enforce min_app_version gating (1.3.2 security fix) & unsafe ID blocking
            var futurePkg = PluginSystemService.CreateSignedPackage(
                "Future Plugin", "2.0.0", "AuthorTester", "Needs newer app",
                new MtpPluginPayload(), keyDir: keyDir2, minAppVersion: "9.9.0");
            var updateVer = PluginSystemService.VerifyPackage(futurePkg, officialPublicKeyOverrideB64: pubB64);
            Assert.Equal(MtpSignatureStatus.UpdateRequired, updateVer.Status);
            Assert.False(updateVer.IsSafeToInstall);
            var blockedUpdate = PluginSystemService.InstallPackage(memPath, futurePkg, allowThirdParty: true, officialPublicKeyOverrideB64: pubB64);
            Assert.False(blockedUpdate.Ok);

            Assert.True(PluginSystemService.CompareSemVer("1.3.2", "1.3.0") > 0);
            Assert.Equal(0, PluginSystemService.CompareSemVer("1.3.2", PluginSystemService.CurrentAppVersion));
            Assert.False(PluginSystemService.IsSafeIdentifier("../evil"));
            Assert.False(PluginSystemService.IsSafeIdentifier(@"bad\path"));
            Assert.True(PluginSystemService.IsSafeIdentifier("seiiertags.notif_styler-1"));
            Assert.True(NotificationStylerService.Presets.Count >= 5);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }
}
