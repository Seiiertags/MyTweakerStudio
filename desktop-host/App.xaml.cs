using System.IO;
using System.Windows;
using WinTweakStudio.Services;

namespace WinTweakStudio;

public partial class App : Application
{
    public static string? StartupPluginPath { get; private set; }
    public static bool IsAutostartLaunch { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        foreach (var arg in e.Args)
        {
            if (string.IsNullOrWhiteSpace(arg)) continue;
            var cleaned = arg.Trim().Trim('"');
            if (string.Equals(cleaned, "--autostart", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(cleaned, "--minimized", StringComparison.OrdinalIgnoreCase))
            {
                IsAutostartLaunch = true;
                continue;
            }
            if (cleaned.EndsWith(PluginSystemService.PluginExtension, StringComparison.OrdinalIgnoreCase) && File.Exists(cleaned))
            {
                StartupPluginPath = Path.GetFullPath(cleaned);
            }
        }

        try
        {
            var baseDir = Path.GetDirectoryName(Environment.ProcessPath ?? AppContext.BaseDirectory);
            if (!string.IsNullOrEmpty(baseDir) && Directory.Exists(baseDir))
            {
                Environment.CurrentDirectory = baseDir;
            }
        }
        catch { }

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
                RecordFatalCrash(ex, "AppDomain.UnhandledException");
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            RecordFatalCrash(args.Exception, "TaskScheduler.UnobservedTaskException");
            args.SetObserved();
        };

        DispatcherUnhandledException += (_, args) =>
        {
            RecordFatalCrash(args.Exception, "DispatcherUnhandledException");
            MessageBox.Show(
                $"{(Loc.IsEnglish ? "Unexpected error:" : "Произошла непредвиденная ошибка:")}\n{args.Exception.Message}",
                "MyTweakerStudio 1.3.2",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            args.Handled = true;
        };

        base.OnStartup(e);
    }

    private static void RecordFatalCrash(Exception ex, string source)
    {
        try
        {
            var appData = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MyTweakerStudio");
            var logDir = Path.Combine(appData, "logs");
            Directory.CreateDirectory(logDir);
            File.AppendAllText(
                Path.Combine(logDir, "app_errors.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{source}] {ex}\r\n");

            if (source == "AppDomain.UnhandledException")
            {
                File.WriteAllText(Path.Combine(appData, "crash_recovery.flag"), DateTime.UtcNow.ToString("O"));
            }
        }
        catch { }
    }
}
