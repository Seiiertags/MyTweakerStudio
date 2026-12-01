using System.Diagnostics;
using System.IO;
using System.Security.Principal;

namespace E2E.Harness.Support;

public static class RepoLocator
{
    private static readonly Lazy<string> LazyRepoRoot = new(FindRepoRoot);

    public static string RepoRoot => LazyRepoRoot.Value;
    public static string RustCoreDir => Path.Combine(RepoRoot, "rust-core");
    public static string RustCargoTomlPath => Path.Combine(RustCoreDir, "Cargo.toml");
    public static string DesktopHostDir => Path.Combine(RepoRoot, "desktop-host");
    public static string InstallerDir => Path.Combine(RepoRoot, "installer");
    public static string BuildScriptPath => Path.Combine(RepoRoot, "build.ps1");
    public static string DistDir => Path.Combine(RepoRoot, "dist");
    public static string AppExePath => Path.Combine(DistDir, "MyTweakerStudio.exe");
    public static string ExpectedInstaller130Path => Path.Combine(DistDir, "MyTweakerStudio-Setup-1.3.0.exe");
    public static string TestsDir => Path.Combine(RepoRoot, "tests");
    public static string UnitTestsCsprojPath => Path.Combine(TestsDir, "MyTweakerStudio.Tests", "MyTweakerStudio.Tests.csproj");
    public static string E2EDir => Path.Combine(TestsDir, "E2E");
    public static string FixturesDir => Path.Combine(E2EDir, "fixtures");

    public static string ResultsDir
    {
        get
        {
            var env = Environment.GetEnvironmentVariable("WTS_E2E_RESULTS_DIR");
            var dir = !string.IsNullOrWhiteSpace(env) ? env : Path.Combine(E2EDir, "artifacts");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string ScreenshotsDir
    {
        get
        {
            var dir = Path.Combine(ResultsDir, "screenshots");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static bool IsElevated
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    public static bool IsWindows11 => Environment.OSVersion.Version.Build >= 22000;

    public static string CoreDllPath => TryFindCoreDllPath()
        ?? throw new FileNotFoundException(
            $"Built Rust core DLL 'mytweaker_core.dll' not found under '{Path.Combine(RustCoreDir, "target")}'. Run 'cargo build --release' first.");

    public static string? TryFindCoreDllPath()
    {
        var release = Path.Combine(RustCoreDir, "target", "release", "mytweaker_core.dll");
        if (File.Exists(release)) return release;

        var debug = Path.Combine(RustCoreDir, "target", "debug", "mytweaker_core.dll");
        if (File.Exists(debug)) return debug;

        return null;
    }

    public static string? FindInstallerExe()
    {
        if (File.Exists(ExpectedInstaller130Path))
            return ExpectedInstaller130Path;

        if (!Directory.Exists(DistDir))
            return null;

        return Directory.GetFiles(DistDir, "MyTweakerStudio-Setup-*.exe", SearchOption.TopDirectoryOnly)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }

    public static string? FindClExe()
    {
        var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var vswhere = Path.Combine(pf86, "Microsoft Visual Studio", "Installer", "vswhere.exe");
        if (File.Exists(vswhere))
        {
            try
            {
                var psi = new ProcessStartInfo(vswhere,
                    "-latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath")
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true
                };
                using var proc = Process.Start(psi);
                if (proc != null)
                {
                    var installPath = proc.StandardOutput.ReadToEnd().Trim();
                    proc.WaitForExit(5000);
                    if (!string.IsNullOrWhiteSpace(installPath))
                    {
                        var msvcRoot = Path.Combine(installPath, "VC", "Tools", "MSVC");
                        var found = FindClUnderMsvcRoot(msvcRoot);
                        if (found != null) return found;
                    }
                }
            }
            catch
            {
                // Fall back to standard paths below.
            }
        }

        string[] candidateRoots =
        {
            Path.Combine(pf86, "Microsoft Visual Studio", "2022", "BuildTools", "VC", "Tools", "MSVC"),
            Path.Combine(pf86, "Microsoft Visual Studio", "2022", "Community", "VC", "Tools", "MSVC"),
            Path.Combine(pf86, "Microsoft Visual Studio", "2022", "Professional", "VC", "Tools", "MSVC"),
            Path.Combine(pf86, "Microsoft Visual Studio", "2022", "Enterprise", "VC", "Tools", "MSVC"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft Visual Studio", "2022", "Community", "VC", "Tools", "MSVC")
        };

        foreach (var root in candidateRoots)
        {
            var found = FindClUnderMsvcRoot(root);
            if (found != null) return found;
        }

        return null;
    }

    private static string? FindClUnderMsvcRoot(string msvcRoot)
    {
        if (!Directory.Exists(msvcRoot)) return null;
        return Directory.GetDirectories(msvcRoot)
            .OrderByDescending(Path.GetFileName)
            .Select(ver => Path.Combine(ver, "bin", "Hostx64", "x64", "cl.exe"))
            .FirstOrDefault(File.Exists);
    }

    private static string FindRepoRoot()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "build.ps1")) &&
                    File.Exists(Path.Combine(dir.FullName, "rust-core", "Cargo.toml")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
        }

        throw new DirectoryNotFoundException(
            $"Could not locate WinTweakStudio repository root from '{AppContext.BaseDirectory}' or '{Directory.GetCurrentDirectory()}'.");
    }
}
