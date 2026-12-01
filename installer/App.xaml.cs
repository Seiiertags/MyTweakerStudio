using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace MyTweakerStudio.Installer;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        if (e.Args.Any(a => string.Equals(a, "--uninstall", StringComparison.OrdinalIgnoreCase)))
        {
            RunUninstall();
            Shutdown();
            return;
        }

        var win = new SetupWindow();
        MainWindow = win;
        win.Show();
        base.OnStartup(e);
    }

    private static void RunUninstall()
    {
        var res = MessageBox.Show(
            "Удалить MyTweakerStudio 1.3.0 с этого компьютера?\n\nФайл памяти в %LOCALAPPDATA%\\MyTweakerStudio останется сохранён, чтобы при необходимости не потерять ваши настройки и откаты.",
            "Удаление MyTweakerStudio",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (res != MessageBoxResult.Yes) return;

        try
        {
            var installDir = Path.GetDirectoryName(Environment.ProcessPath ?? AppContext.BaseDirectory)!;
            var desktopLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "MyTweakerStudio.lnk");
            var startMenuLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "MyTweakerStudio", "MyTweakerStudio.lnk");
            var startMenuDir = Path.GetDirectoryName(startMenuLnk)!;

            if (File.Exists(desktopLnk)) File.Delete(desktopLnk);
            if (File.Exists(startMenuLnk)) File.Delete(startMenuLnk);
            if (Directory.Exists(startMenuDir)) try { Directory.Delete(startMenuDir, true); } catch { }

            Registry.LocalMachine.DeleteSubKeyTree(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\MyTweakerStudio", throwOnMissingSubKey: false);

            var appExe = Path.Combine(installDir, "MyTweakerStudio.exe");
            if (File.Exists(appExe)) File.Delete(appExe);

            // Schedule self-delete of Uninstall.exe & folder
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c timeout /t 2 /nobreak >nul & rmdir /s /q \"{installDir}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false
            });

            MessageBox.Show("MyTweakerStudio успешно удалена.", "Удаление завершено", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Ошибка удаления: {ex.Message}", "MyTweakerStudio", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
