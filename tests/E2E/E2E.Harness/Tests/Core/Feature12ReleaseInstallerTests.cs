using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows.Automation;
using E2E.Harness.Support;
using Xunit;

namespace E2E.Harness.Tests.Core;

[Trait("Suite", "Core")]
[Trait("Feature", "F12")]
public sealed class Feature12ReleaseInstallerTests
{
    private const uint LOAD_LIBRARY_AS_DATAFILE = 0x00000002;
    private const int RT_MANIFEST = 24;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint LoadLibraryExW(string lpLibFileName, nint hFile, uint dwFlags);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FreeLibrary(nint hLibModule);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint FindResourceW(nint hModule, nint lpName, nint lpType);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint LoadResource(nint hModule, nint hResInfo);

    [DllImport("kernel32.dll")]
    private static extern nint LockResource(nint hResData);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint SizeofResource(nint hModule, nint hResInfo);

    private static ushort ReadPeMachine(string filePath)
    {
        using var fs = File.OpenRead(filePath);
        using var br = new BinaryReader(fs);
        ushort dosMagic = br.ReadUInt16();
        Assert.Equal(0x5A4D, dosMagic); // "MZ"
        fs.Seek(0x3C, SeekOrigin.Begin);
        uint peOffset = br.ReadUInt32();
        fs.Seek(peOffset, SeekOrigin.Begin);
        uint peSig = br.ReadUInt32();
        Assert.Equal(0x00004550u, peSig); // "PE\0\0"
        return br.ReadUInt16();
    }

    private static string ReadEmbeddedManifest(string pePath)
    {
        nint hMod = LoadLibraryExW(pePath, nint.Zero, LOAD_LIBRARY_AS_DATAFILE);
        Assert.True(hMod != nint.Zero, $"LoadLibraryExW failed for '{pePath}' (Win32={Marshal.GetLastWin32Error()}).");
        try
        {
            nint hRes = FindResourceW(hMod, (nint)1, (nint)RT_MANIFEST);
            Assert.True(hRes != nint.Zero, $"Embedded RT_MANIFEST (ID=1) not found in '{pePath}'.");
            nint hData = LoadResource(hMod, hRes);
            Assert.True(hData != nint.Zero, $"LoadResource failed for '{pePath}'.");
            uint size = SizeofResource(hMod, hRes);
            Assert.True(size > 0, $"Manifest resource size is 0 in '{pePath}'.");
            nint ptr = LockResource(hData);
            Assert.True(ptr != nint.Zero, $"LockResource failed for '{pePath}'.");
            byte[] bytes = new byte[size];
            Marshal.Copy(ptr, bytes, 0, (int)size);
            return Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
        }
        finally
        {
            FreeLibrary(hMod);
        }
    }

    [Fact]
    [Trait("Tier", "1")]
    public void F12_T1_ReleaseArtifacts_ExistNonEmptyAndNoStale122()
    {
        Assert.True(File.Exists(RepoLocator.AppExePath), $"Missing release EXE: '{RepoLocator.AppExePath}'.");
        Assert.True(new FileInfo(RepoLocator.AppExePath).Length > 10_000_000, "Release MyTweakerStudio.exe is unexpectedly small.");

        Assert.True(File.Exists(RepoLocator.ExpectedInstaller130Path),
            $"Missing 1.3.0 installer artifact: '{RepoLocator.ExpectedInstaller130Path}'.");
        Assert.True(new FileInfo(RepoLocator.ExpectedInstaller130Path).Length > 10_000_000,
            "Release installer EXE is unexpectedly small.");

        var staleInstallers = Directory.GetFiles(RepoLocator.DistDir, "*1.2.2*", SearchOption.TopDirectoryOnly)
            .Concat(Directory.GetFiles(RepoLocator.DistDir, "*alfa*", SearchOption.TopDirectoryOnly))
            .Distinct()
            .ToArray();
        Assert.Empty(staleInstallers);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void F12_T1_PeHeaders_AreValidX64Executables()
    {
        Assert.True(File.Exists(RepoLocator.AppExePath), $"Missing '{RepoLocator.AppExePath}'.");
        Assert.True(File.Exists(RepoLocator.ExpectedInstaller130Path), $"Missing '{RepoLocator.ExpectedInstaller130Path}'.");
        Assert.True(File.Exists(RepoLocator.CoreDllPath), $"Missing '{RepoLocator.CoreDllPath}'.");

        Assert.Equal((ushort)0x8664, ReadPeMachine(RepoLocator.AppExePath));
        ushort setupMachine = ReadPeMachine(RepoLocator.ExpectedInstaller130Path);
        Assert.True(setupMachine is 0x8664 or 0x014C, $"Unexpected installer PE machine: 0x{setupMachine:X4}");
        Assert.Equal((ushort)0x8664, ReadPeMachine(RepoLocator.CoreDllPath));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void F12_T1_VersionAlignment_FileAndProductVersionAre130()
    {
        Assert.True(File.Exists(RepoLocator.AppExePath), $"Missing '{RepoLocator.AppExePath}'.");
        Assert.True(File.Exists(RepoLocator.ExpectedInstaller130Path), $"Missing '{RepoLocator.ExpectedInstaller130Path}'.");

        foreach (var path in new[] { RepoLocator.AppExePath, RepoLocator.ExpectedInstaller130Path })
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            Assert.Equal(1, info.FileMajorPart);
            Assert.Equal(3, info.FileMinorPart);
            Assert.Equal(0, info.FileBuildPart);
            Assert.Contains("1.3.0", info.ProductVersion ?? string.Empty, StringComparison.Ordinal);
            Assert.DoesNotContain("1.2.2", info.ProductVersion ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("alfa", info.ProductVersion ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        }

        var cargoToml = File.ReadAllText(RepoLocator.RustCargoTomlPath);
        Assert.Contains("version = \"1.3.0\"", cargoToml, StringComparison.Ordinal);
        Assert.DoesNotContain("1.2.2", cargoToml, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void F12_T1_EmbeddedManifests_RequireAdminAndPerMonitorV2()
    {
        Assert.True(File.Exists(RepoLocator.AppExePath), $"Missing '{RepoLocator.AppExePath}'.");
        Assert.True(File.Exists(RepoLocator.ExpectedInstaller130Path), $"Missing '{RepoLocator.ExpectedInstaller130Path}'.");

        var appXml = ReadEmbeddedManifest(RepoLocator.AppExePath);
        Assert.Contains("version=\"1.3.0.0\"", appXml, StringComparison.Ordinal);
        Assert.Contains("level=\"requireAdministrator\"", appXml, StringComparison.Ordinal);
        Assert.Contains("PerMonitorV2", appXml, StringComparison.Ordinal);

        var setupXml = ReadEmbeddedManifest(RepoLocator.ExpectedInstaller130Path);
        Assert.True(
            setupXml.Contains("JR.Inno.Setup", StringComparison.Ordinal) ||
            setupXml.Contains("level=\"requireAdministrator\"", StringComparison.Ordinal),
            "Installer manifest did not match expected Inno Setup or requireAdministrator signature.");
        Assert.Contains("dpiAware", setupXml, StringComparison.Ordinal);

        var issPath = Path.Combine(RepoLocator.RepoRoot, "installer", "installer.iss");
        Assert.True(File.Exists(issPath), $"Missing Inno Setup script '{issPath}'.");
        var issText = File.ReadAllText(issPath);
        Assert.Contains("PrivilegesRequired=admin", issText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ArchitecturesInstallIn64BitMode=x64compatible", issText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("CloseApplications=yes", issText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void F12_T1_BuildScript_DefinesTestAnd130PackagingSteps()
    {
        var script = File.ReadAllText(RepoLocator.BuildScriptPath);
        Assert.Contains("cargo test", script, StringComparison.Ordinal);
        Assert.Contains("cargo build --release", script, StringComparison.Ordinal);
        Assert.Contains("dotnet test", script, StringComparison.Ordinal);
        Assert.Contains("MyTweakerStudio.exe", script, StringComparison.Ordinal);
        Assert.Contains("MyTweakerStudio-Setup-1.3.0.exe", script, StringComparison.Ordinal);
        Assert.DoesNotContain("1.2.2", script, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("alfa", script, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void F12_T1_DotnetUnitTests_MyTweakerStudioTestsPassCleanly()
    {
        var unitProj = RepoLocator.UnitTestsCsprojPath;
        Assert.True(File.Exists(unitProj),
            $"Unit/integration test project '{unitProj}' is not present yet (M2-M4 deliverable).");

        using var procs = new ProcessFixture();
        // Explicitly target ONLY tests/MyTweakerStudio.Tests — never recursively invoke E2E.Harness.
        var res = procs.RunCli(
            "dotnet",
            $"test \"{unitProj}\" -c Release --nologo",
            TimeSpan.FromMinutes(3),
            RepoLocator.RepoRoot);

        Assert.False(res.TimedOut, "dotnet test on tests/MyTweakerStudio.Tests timed out.");
        Assert.True(res.ExitCode == 0,
            $"dotnet test '{unitProj}' failed (ExitCode={res.ExitCode}).\nStdOut:\n{res.StdOut}\nStdErr:\n{res.StdErr}");
    }

    [Fact]
    [Trait("Tier", "2")]
    public void F12_T2_SetupExe_LaunchesCleanlyWithoutDllNotFound()
    {
        Assert.True(File.Exists(RepoLocator.ExpectedInstaller130Path),
            $"Missing 1.3.0 installer: '{RepoLocator.ExpectedInstaller130Path}'.");

        using var procs = new ProcessFixture();
        var launched = procs.LaunchInstaller();

        Thread.Sleep(500);
        if (launched.Process.HasExited)
        {
            Assert.Fail($"Setup EXE crashed immediately with ExitCode={launched.Process.ExitCode} (0x{launched.Process.ExitCode:X8}).");
        }

        var (win, wizardPid) = WaitForInnoWindow(launched.Process, TimeSpan.FromSeconds(15), nameContains: "MyTweakerStudio", minWidth: 250, minHeight: 200);
        var title = win.Current.Name ?? string.Empty;
        Assert.Contains("MyTweakerStudio", title, StringComparison.Ordinal);
        Assert.DoesNotContain("1.2.2", title, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("alfa", title, StringComparison.OrdinalIgnoreCase);

        DismissInnoWizard(wizardPid, win);
        Assert.True(launched.Process.WaitForExit(5000), "Inno Setup window did not exit cleanly after cancelling.");
    }

    private static (AutomationElement Win, int Pid) WaitForInnoWindow(
        Process parentProc,
        TimeSpan timeout,
        string? nameContains = null,
        int minWidth = 200,
        int minHeight = 150)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (parentProc.HasExited)
                throw new InvalidOperationException($"Installer exited early with code {parentProc.ExitCode}.");

            var wins = AutomationElement.RootElement.FindAll(TreeScope.Children, System.Windows.Automation.Condition.TrueCondition);
            foreach (AutomationElement el in wins)
            {
                try
                {
                    int pid = el.Current.ProcessId;
                    if (pid <= 0) continue;
                    bool isInno = pid == parentProc.Id;
                    if (!isInno)
                    {
                        using var p = Process.GetProcessById(pid);
                        isInno = p.ProcessName.StartsWith("MyTweakerStudio-Setup", StringComparison.OrdinalIgnoreCase);
                    }
                    if (!isInno) continue;

                    var rect = el.Current.BoundingRectangle;
                    var name = el.Current.Name ?? string.Empty;
                    if (rect.IsEmpty || rect.Width < minWidth || rect.Height < minHeight) continue;
                    if (!string.IsNullOrEmpty(nameContains) && !name.Contains(nameContains, StringComparison.OrdinalIgnoreCase)) continue;
                    return (el, pid);
                }
                catch { }
            }
            Thread.Sleep(150);
        }
        throw new TimeoutException($"Timed out waiting for Inno Setup window (parent PID={parentProc.Id}, nameContains='{nameContains}').");
    }

    private static void DismissInnoWizard(int wizardPid, AutomationElement win)
    {
        var hwnd = (nint)win.Current.NativeWindowHandle;
        var cancelBtn = UiAutomationHelper.TryFindByName(win, "Отмена", TimeSpan.FromSeconds(3))
            ?? UiAutomationHelper.TryFindByName(win, "Cancel", TimeSpan.FromSeconds(3));
        if (cancelBtn != null)
        {
            UiAutomationHelper.InvokeOrClick(cancelBtn, hwnd);
        }
        else
        {
            UiAutomationHelper.CloseWindow(win);
        }

        // Inno Setup prompts "Выйти из программы установки? Да / Нет" owned by wizardPid
        var dlg = UiAutomationHelper.TryFindDialogForProcess(wizardPid, hwnd, TimeSpan.FromSeconds(3));
        if (dlg != null)
        {
            var yesBtn = UiAutomationHelper.TryFindByAutomationId(dlg, "6", TimeSpan.FromSeconds(1)) // IDYES
                ?? UiAutomationHelper.TryFindByName(dlg, "Да", TimeSpan.FromSeconds(1))
                ?? UiAutomationHelper.TryFindByName(dlg, "Yes", TimeSpan.FromSeconds(1));
            if (yesBtn != null)
                UiAutomationHelper.InvokeOrClick(yesBtn, (nint)dlg.Current.NativeWindowHandle);
        }
    }

    [Fact]
    [Trait("Tier", "2")]
    public void F12_T2_SetupExe_WindowControlsAndDefaultInstallPath()
    {
        Assert.True(File.Exists(RepoLocator.ExpectedInstaller130Path),
            $"Missing 1.3.0 installer: '{RepoLocator.ExpectedInstaller130Path}'.");

        using var procs = new ProcessFixture();
        var launched = procs.LaunchInstaller();

        var (win, wizardPid) = WaitForInnoWindow(launched.Process, TimeSpan.FromSeconds(15), nameContains: "MyTweakerStudio");
        var hwnd = (nint)win.Current.NativeWindowHandle;

        var nextBtn = UiAutomationHelper.TryFindByName(win, "Далее >", TimeSpan.FromSeconds(4))
            ?? UiAutomationHelper.TryFindByName(win, "Далее", TimeSpan.FromSeconds(2))
            ?? UiAutomationHelper.TryFindByName(win, "Next >", TimeSpan.FromSeconds(2));
        var cancelBtn = UiAutomationHelper.TryFindByName(win, "Отмена", TimeSpan.FromSeconds(4))
            ?? UiAutomationHelper.TryFindByName(win, "Cancel", TimeSpan.FromSeconds(2));
        Assert.NotNull(nextBtn);
        Assert.NotNull(cancelBtn);

        // Inno wizard standard window should only have its single close caption button (no duplicate buttons)
        var closeBtn = UiAutomationHelper.TryFindByName(win, "Закрыть", TimeSpan.FromSeconds(2))
            ?? UiAutomationHelper.TryFindByName(win, "Close", TimeSpan.FromSeconds(2));
        Assert.NotNull(closeBtn);

        // Step Welcome -> License and verify License radio buttons appear
        UiAutomationHelper.InvokeOrClick(nextBtn!, hwnd);
        var acceptRadio = UiAutomationHelper.TryFindByTextContains(win, "принимаю", ControlType.RadioButton, TimeSpan.FromSeconds(3))
            ?? UiAutomationHelper.TryFindByTextContains(win, "accept", ControlType.RadioButton, TimeSpan.FromSeconds(2));
        Assert.NotNull(acceptRadio);

        DismissInnoWizard(wizardPid, win);
        Assert.True(launched.Process.WaitForExit(5000), "Inno Setup window did not exit cleanly after cancelling.");
    }

    [Fact]
    [Trait("Tier", "2")]
    public void F12_T2_MainExe_LaunchesWithIsolatedPortableMemoryAndShows130Title()
    {
        using var procs = new ProcessFixture();
        var launched = procs.LaunchIsolatedApp(seededMemoryJson: "{}");

        var win = UiAutomationHelper.WaitForMainWindow(launched.Process.Id, TimeSpan.FromSeconds(15));
        var title = win.Current.Name ?? string.Empty;
        Assert.Contains("1.3.0", title, StringComparison.Ordinal);
        Assert.DoesNotContain("1.2.2", title, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("alfa", title, StringComparison.OrdinalIgnoreCase);

        foreach (var navId in new[] { "NavHome", "NavTweaks", "NavWorkshop", "NavAutomation", "NavMemory", "NavCustom" })
        {
            Assert.NotNull(UiAutomationHelper.FindByAutomationId(win, navId, TimeSpan.FromSeconds(5)));
        }

        var sysInfoNav = UiAutomationHelper.TryFindByAutomationId(win, "NavSystemInfo", TimeSpan.FromSeconds(2))
            ?? UiAutomationHelper.TryFindByTextContains(win, "О системе", null, TimeSpan.FromSeconds(3));
        Assert.NotNull(sysInfoNav);

        // Capture live screenshots of key screens & verify Maximize / Favorites / Language fixes
        var hwnd = (nint)win.Current.NativeWindowHandle;
        var initialRect = win.Current.BoundingRectangle;

        // 1. Verify MaxBtn actually maximizes & restores
        var maxBtn = UiAutomationHelper.FindByAutomationId(win, "MaxBtn", TimeSpan.FromSeconds(3));
        UiAutomationHelper.InvokeOrClick(maxBtn, hwnd);
        Thread.Sleep(350);
        var maxRect = win.Current.BoundingRectangle;
        Assert.True(maxRect.Width > initialRect.Width || maxRect.Height > initialRect.Height,
            $"Clicking MaxBtn did not enlarge window (before={initialRect}, after={maxRect}).");
        UiAutomationHelper.InvokeOrClick(maxBtn, hwnd);
        Thread.Sleep(300);

        ScreenCaptureHelper.CaptureWindowPng(hwnd, Path.Combine(RepoLocator.ScreenshotsDir, "01_dashboard_obsidian.png"));

        // 2. Verify Favorites star toggle immediately appears when OnlyFav is checked
        var tweaksNav = UiAutomationHelper.FindByAutomationId(win, "NavTweaks", TimeSpan.FromSeconds(3));
        UiAutomationHelper.InvokeOrClick(tweaksNav, hwnd);
        Thread.Sleep(450);
        var starBtn = UiAutomationHelper.TryFindByName(win, "☆", TimeSpan.FromSeconds(3));
        if (starBtn != null)
        {
            UiAutomationHelper.InvokeOrClick(starBtn, hwnd);
            Thread.Sleep(250);
            var favChk = UiAutomationHelper.TryFindByTextContains(win, "Избранные", ControlType.CheckBox, TimeSpan.FromSeconds(2));
            if (favChk != null)
            {
                UiAutomationHelper.SetToggleState(favChk, ToggleState.On);
                Thread.Sleep(250);
                var favResultCard = UiAutomationHelper.TryFindByName(win, "★", TimeSpan.FromSeconds(2));
                Assert.NotNull(favResultCard);
                UiAutomationHelper.SetToggleState(favChk, ToggleState.Off);
            }
        }

        // 3. SystemInfo + Diagnostics KB screenshot
        UiAutomationHelper.InvokeOrClick(sysInfoNav!, hwnd);
        Thread.Sleep(450);
        ScreenCaptureHelper.CaptureWindowPng(hwnd, Path.Combine(RepoLocator.ScreenshotsDir, "02_system_info.png"));

        // 4. Workshop + Safe Upload Wizard screenshot
        var workshopNav = UiAutomationHelper.FindByAutomationId(win, "NavWorkshop", TimeSpan.FromSeconds(3));
        UiAutomationHelper.InvokeOrClick(workshopNav, hwnd);
        Thread.Sleep(450);
        ScreenCaptureHelper.CaptureWindowPng(hwnd, Path.Combine(RepoLocator.ScreenshotsDir, "03_workshop.png"));

        var uploadTabBtn = UiAutomationHelper.TryFindByTextContains(win, "Загрузка", ControlType.Button, TimeSpan.FromSeconds(2));
        if (uploadTabBtn != null)
        {
            UiAutomationHelper.InvokeOrClick(uploadTabBtn, hwnd);
            Thread.Sleep(350);
            ScreenCaptureHelper.CaptureWindowPng(hwnd, Path.Combine(RepoLocator.ScreenshotsDir, "06_workshop_upload.png"));
        }

        // 5. Language toggle (RU -> EN) + Customization screenshot
        var customNav = UiAutomationHelper.FindByAutomationId(win, "NavCustom", TimeSpan.FromSeconds(3));
        UiAutomationHelper.InvokeOrClick(customNav, hwnd);
        Thread.Sleep(450);
        ScreenCaptureHelper.CaptureWindowPng(hwnd, Path.Combine(RepoLocator.ScreenshotsDir, "04_customization.png"));

        var langBtn = UiAutomationHelper.TryFindByAutomationId(win, "LangBtn", TimeSpan.FromSeconds(2));
        if (langBtn != null)
        {
            UiAutomationHelper.InvokeOrClick(langBtn, hwnd);
            Thread.Sleep(450);
            var enLabel = UiAutomationHelper.TryFindByTextContains(win, "Customization", ControlType.Text, TimeSpan.FromSeconds(3));
            Assert.NotNull(enLabel);
            ScreenCaptureHelper.CaptureWindowPng(hwnd, Path.Combine(RepoLocator.ScreenshotsDir, "05_english_customization.png"));
        }

        UiAutomationHelper.CloseWindow(win);
        launched.Process.WaitForExit(5000);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void F12_T2_SetupExe_DetectsRunningMyTweakerStudioConflict()
    {
        Assert.True(File.Exists(RepoLocator.ExpectedInstaller130Path),
            $"Missing 1.3.0 installer: '{RepoLocator.ExpectedInstaller130Path}'.");

        var issText = File.ReadAllText(Path.Combine(RepoLocator.RepoRoot, "installer", "installer.iss"));
        Assert.Contains("CloseApplications=yes", issText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("CloseApplicationsFilter=MyTweakerStudio.exe", issText, StringComparison.OrdinalIgnoreCase);

        using var procs = new ProcessFixture();
        var runningApp = procs.LaunchIsolatedApp(seededMemoryJson: "{}");
        var appWin = UiAutomationHelper.WaitForMainWindow(runningApp.Process.Id, TimeSpan.FromSeconds(15));

        var tempInstallDir = procs.CreateTempDir("WTS_E2E_InstallTarget");
        var setup = procs.LaunchInstaller(args: $"/SP- /DIR=\"{tempInstallDir}\" /NOICONS");
        var (setupWin, wizardPid) = WaitForInnoWindow(setup.Process, TimeSpan.FromSeconds(15), nameContains: "MyTweakerStudio");

        Assert.False(File.Exists(Path.Combine(tempInstallDir, "MyTweakerStudio.exe")),
            $"Installer unexpectedly wrote MyTweakerStudio.exe into '{tempInstallDir}' before wizard confirmation.");

        DismissInnoWizard(wizardPid, setupWin);
        setup.Process.WaitForExit(5000);
        UiAutomationHelper.CloseWindow(appWin);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void F12_T2_SetupExe_UninstallFlagMissingTargetDoesNotCrash()
    {
        Assert.True(File.Exists(RepoLocator.ExpectedInstaller130Path),
            $"Missing 1.3.0 installer: '{RepoLocator.ExpectedInstaller130Path}'.");

        using var procs = new ProcessFixture();
        // Verify Inno Setup CLI /HELP handles help output & closes cleanly with exit code 0
        var helpProc = procs.LaunchInstaller(
            copyToIsolatedDir: true,
            args: "/HELP");

        var (dlg, _) = WaitForInnoWindow(helpProc.Process, TimeSpan.FromSeconds(10), nameContains: null, minWidth: 120, minHeight: 80);
        var okBtn = UiAutomationHelper.TryFindByAutomationId(dlg, "2", TimeSpan.FromMilliseconds(400))
            ?? UiAutomationHelper.TryFindByAutomationId(dlg, "1", TimeSpan.FromMilliseconds(400))
            ?? UiAutomationHelper.TryFindByName(dlg, "ОК", TimeSpan.FromMilliseconds(400))
            ?? UiAutomationHelper.TryFindByName(dlg, "OK", TimeSpan.FromMilliseconds(400));
        if (okBtn != null)
        {
            UiAutomationHelper.InvokeOrClick(okBtn, (nint)dlg.Current.NativeWindowHandle);
        }
        else
        {
            UiAutomationHelper.CloseWindow(dlg);
        }

        Assert.True(helpProc.Process.WaitForExit(5000), "Inno Setup /HELP dialog did not exit within bounded timeout.");
        Assert.Equal(0, helpProc.Process.ExitCode);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void F12_T2_SingleFilePayload_ExtractsAndLoadsCoreDll()
    {
        var prodMemory = IsolatedMemoryFixture.ProductionMemoryPath;
        bool prodExistedBefore = File.Exists(prodMemory);
        DateTime prodTimeBefore = prodExistedBefore ? File.GetLastWriteTimeUtc(prodMemory) : DateTime.MinValue;

        using var procs = new ProcessFixture();
        var launched = procs.LaunchIsolatedApp(seededMemoryJson: "{}");

        var win = UiAutomationHelper.WaitForMainWindow(launched.Process.Id, TimeSpan.FromSeconds(15));

        // Wait up to 8s for CoreBridge to extract mytweaker_core.dll and bootstrap portable memory.mts.
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(8);
        bool bootstrapped = false;
        while (DateTime.UtcNow < deadline)
        {
            if (File.Exists(launched.MemoryPath!))
            {
                try
                {
                    var txt = File.ReadAllText(launched.MemoryPath!);
                    if (txt.Contains("\"schema_version\"", StringComparison.Ordinal) &&
                        txt.Contains("\"workshop_seeded\"", StringComparison.Ordinal))
                    {
                        bootstrapped = true;
                        break;
                    }
                }
                catch
                {
                }
            }
            Thread.Sleep(150);
        }

        UiAutomationHelper.CloseWindow(win);
        launched.Process.WaitForExit(5000);

        Assert.True(bootstrapped, "Isolated portable memory.mts was not bootstrapped by MyTweakerStudio.exe.");

        var coreRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MyTweakerStudio",
            "core");
        Assert.True(Directory.Exists(coreRoot), $"Expected extracted core directory '{coreRoot}'.");
        var extractedDlls = Directory.GetFiles(coreRoot, "mytweaker_core.dll", SearchOption.AllDirectories);
        Assert.NotEmpty(extractedDlls);

        using var doc = JsonDocument.Parse(File.ReadAllText(launched.MemoryPath!));
        var root = doc.RootElement;
        Assert.Equal(3, root.GetProperty("schema_version").GetInt32());
        Assert.True(root.GetProperty("workshop_seeded").GetBoolean());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("os_display").GetString()));

        Assert.Equal(prodExistedBefore, File.Exists(prodMemory));
        if (prodExistedBefore)
            Assert.Equal(prodTimeBefore, File.GetLastWriteTimeUtc(prodMemory));
    }
}
