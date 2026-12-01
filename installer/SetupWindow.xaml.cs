using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using Microsoft.Win32;

namespace MyTweakerStudio.Installer;

public partial class SetupWindow : Window
{
    public SetupWindow()
    {
        InitializeComponent();
        PathBox.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "MyTweakerStudio");
    }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog
        {
            Title = "Выберите папку установки MyTweakerStudio",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)
        };
        if (dlg.ShowDialog() == true)
        {
            PathBox.Text = Path.Combine(dlg.FolderName, "MyTweakerStudio");
        }
    }

    private async void OnInstall(object sender, RoutedEventArgs e)
    {
        var targetDir = PathBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(targetDir)) return;

        if (!EnsureNoRunningAppProcesses())
        {
            InstallBtn.IsEnabled = true;
            CancelBtn.IsEnabled = true;
            return;
        }

        InstallBtn.IsEnabled = false;
        CancelBtn.IsEnabled = false;

        try
        {
            StatusText.Text = "Распаковка MyTweakerStudio.exe...";
            InstallBar.Value = 25;

            bool createDesktop = DesktopCheck.IsChecked == true;
            bool createStartMenu = StartMenuCheck.IsChecked == true;
            bool launchAfter = LaunchCheck.IsChecked == true;

            var exePath = await Task.Run(() => PerformInstall(targetDir, createDesktop, createStartMenu));

            InstallBar.Value = 100;
            StatusText.Text = "Установка успешно завершена!";

            if (launchAfter && File.Exists(exePath))
            {
                Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = true });
            }
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Не удалось завершить установку:\n{ex.Message}", "Ошибка установки", MessageBoxButton.OK, MessageBoxImage.Error);
            InstallBtn.IsEnabled = true;
            CancelBtn.IsEnabled = true;
            StatusText.Text = "Ошибка установки";
        }
    }

    private bool EnsureNoRunningAppProcesses()
    {
        var running = Process.GetProcessesByName("MyTweakerStudio")
            .Where(p => p.Id != Environment.ProcessId)
            .ToArray();

        if (running.Length == 0)
            return true;

        try
        {
            StatusText.Text = "Обнаружен запущенный процесс MyTweakerStudio. Закройте приложение перед установкой.";

            var choice = MessageBox.Show(
                this,
                "Обнаружен запущенный процесс MyTweakerStudio.\n\nЗакрыть работающее приложение и продолжить установку?\n(Да — завершить процесс и установить, Нет/Отмена — отменить установку)",
                "Обнаружен запущенный процесс MyTweakerStudio",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Warning);

            if (choice != MessageBoxResult.Yes)
            {
                return false;
            }

            foreach (var proc in running)
            {
                try
                {
                    if (!proc.HasExited)
                    {
                        proc.CloseMainWindow();
                        if (!proc.WaitForExit(2500) && !proc.HasExited)
                        {
                            proc.Kill(entireProcessTree: true);
                            proc.WaitForExit(2500);
                        }
                    }
                }
                catch
                {
                    // Best-effort process shutdown before file copy
                }
            }

            return true;
        }
        finally
        {
            foreach (var proc in running)
            {
                proc.Dispose();
            }
        }
    }

    private static string PerformInstall(string targetDir, bool desktopShortcut, bool startMenuShortcut)
    {
        Directory.CreateDirectory(targetDir);
        var targetExe = Path.Combine(targetDir, "MyTweakerStudio.exe");
        var uninstallerExe = Path.Combine(targetDir, "Uninstall.exe");

        var asm = Assembly.GetExecutingAssembly();
        using var stream = asm.GetManifestResourceStream("MyTweakerStudio.exe")
            ?? throw new InvalidOperationException("Встроенный образ MyTweakerStudio.exe не найден в установщике.");

        using (var outFs = File.Create(targetExe))
        {
            stream.CopyTo(outFs);
        }

        var selfPath = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(selfPath) && File.Exists(selfPath))
        {
            File.Copy(selfPath, uninstallerExe, overwrite: true);
        }

        if (desktopShortcut)
        {
            var lnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "MyTweakerStudio.lnk");
            CreateShortcut(lnk, targetExe, targetDir, "MyTweakerStudio 1.3.0");
        }

        if (startMenuShortcut)
        {
            var menuDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "MyTweakerStudio");
            Directory.CreateDirectory(menuDir);
            CreateShortcut(Path.Combine(menuDir, "MyTweakerStudio.lnk"), targetExe, targetDir, "MyTweakerStudio 1.3.0");
            CreateShortcut(Path.Combine(menuDir, "Удалить MyTweakerStudio.lnk"), uninstallerExe, targetDir, "Удалить MyTweakerStudio", "--uninstall");
        }

        using var key = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\MyTweakerStudio");
        long sizeKb = new FileInfo(targetExe).Length / 1024;
        key.SetValue("DisplayName", "MyTweakerStudio");
        key.SetValue("DisplayVersion", "1.3.0");
        key.SetValue("Publisher", "MyTweakerStudio");
        key.SetValue("DisplayIcon", targetExe);
        key.SetValue("InstallLocation", targetDir);
        key.SetValue("UninstallString", $"\"{uninstallerExe}\" --uninstall");
        key.SetValue("EstimatedSize", (int)sizeKb, RegistryValueKind.DWord);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);

        return targetExe;
    }

    private static void CreateShortcut(string lnkPath, string targetPath, string workingDir, string description, string args = "")
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("WScript.Shell недоступен");
        dynamic shell = Activator.CreateInstance(shellType)!;
        dynamic shortcut = shell.CreateShortcut(lnkPath);
        shortcut.TargetPath = targetPath;
        shortcut.WorkingDirectory = workingDir;
        shortcut.Description = description;
        shortcut.IconLocation = targetPath;
        if (!string.IsNullOrEmpty(args)) shortcut.Arguments = args;
        shortcut.Save();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
