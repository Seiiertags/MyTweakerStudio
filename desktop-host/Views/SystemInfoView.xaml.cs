using System.Text;
using System.Windows;
using System.Windows.Controls;
using WinTweakStudio.Controls;
using WinTweakStudio.Models;
using WinTweakStudio.Services;

namespace WinTweakStudio.Views;

public partial class SystemInfoView : UserControl
{
    private readonly AppState _state;
    private SystemDetails? _details;

    public SystemInfoView(AppState state)
    {
        InitializeComponent();
        _state = state;
        Loc.LanguageChanged += () => { if (_details != null) Render(_details); };
        Loaded += async (_, _) =>
        {
            if (Content is ScrollViewer sv && sv.Content is Panel rootPanel)
            {
                int d = 0;
                foreach (var child in rootPanel.Children)
                {
                    if (child is FrameworkElement fe)
                    {
                        Anim.FadeSlideIn(fe, 10, Math.Min(d, 140));
                        d += 25;
                    }
                }
            }
            await LoadAsync();
        };
    }

    private async Task LoadAsync()
    {
        var d = await Task.Run(() => WorkshopBridge.GetSystemDetails(_state.MemoryPath));
        _details = d;
        Render(d);
    }

    private void Render(SystemDetails d)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(() => Render(d)); return; }

        SysTitleText.Text = Loc.T("sys_title");
        SysSubText.Text = Loc.T("sys_sub");
        AppIcons.SetButtonContent(CopyReportBtn, "IconCopy", Loc.T("sys_copy"), 13.5, 6);
        AppIcons.SetButtonContent(RefreshBtn, "IconRefresh", Loc.T("sys_refresh"), 13.5, 6);
        KbHeaderText.Text = Loc.T("sys_kb_title");

        OsRowsPanel.Children.Clear();
        AddRow(OsRowsPanel, "Редакция ОС", d.OsName);
        AddRow(OsRowsPanel, "Версия / Канал", d.OsDisplayVersion);
        AddRow(OsRowsPanel, "Сборка (Build)", d.OsBuild);
        AddRow(OsRowsPanel, "Архитектура", d.OsArch);
        AddRow(OsRowsPanel, "Имя компьютера", d.Hostname);
        var up = TimeSpan.FromSeconds(d.UptimeSeconds);
        AddRow(OsRowsPanel, "Время работы (Uptime)", $"{(int)up.TotalHours} ч {up.Minutes} мин");

        DiagRowsPanel.Children.Clear();
        AddRow(DiagRowsPanel, "Версия MyTweakerStudio", d.AppVersion);
        AddRow(DiagRowsPanel, "Ядро Rust (mytweaker_core)", d.CoreDllVersion);
        AddRow(DiagRowsPanel, "Статус UAC", d.UacStatus);
        AddRow(DiagRowsPanel, "Файл памяти", d.MemoryValid ? $"OK ({Math.Max(1, d.MemorySizeBytes / 1024.0):F1} КБ)" : "Не создан / повреждён");
        AddRow(DiagRowsPanel, "Снимков отката / Модов", $"{d.BaselinesCount} снимков · {d.ModsCount} модов");
        AddRow(DiagRowsPanel, "Safe Mode (защита хуков)", d.SafeMode ? "АКТИВЕН" : "Выключен");

        CpuRowsPanel.Children.Clear();
        AddRow(CpuRowsPanel, "Модель", d.CpuName);
        AddRow(CpuRowsPanel, "Ядра / Потоки", $"{d.CpuCores} ядер / {d.CpuThreads} потоков");
        AddRow(CpuRowsPanel, "Базовая частота", d.CpuMhz > 0 ? $"{d.CpuMhz} МГц" : "—");

        RamPctLbl.Text = $"{d.RamUsedPercent}%";
        Anim.AnimateProgress(SysRamBar, d.RamUsedPercent, 320);
        RamRowsPanel.Children.Clear();
        AddRow(RamRowsPanel, "Всего RAM", $"{d.RamTotalMb / 1024.0:F1} ГБ ({d.RamTotalMb} МБ)");
        AddRow(RamRowsPanel, "Доступно сейчас", $"{d.RamAvailableMb / 1024.0:F1} ГБ ({d.RamAvailableMb} МБ)");

        GpusPanel.Children.Clear();
        if (d.Gpus.Count == 0)
        {
            GpusPanel.Children.Add(new TextBlock { Text = "Видеоадаптеры не обнаружены", FontSize = 12 });
        }
        else
        {
            foreach (var g in d.Gpus)
            {
                var card = MakeSubCard(300);
                var sp = new StackPanel();
                sp.Children.Add(new TextBlock { Text = g.Name, FontSize = 13, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) });
                var meta = new TextBlock { Text = $"VRAM: {(g.VramMb > 0 ? $"{g.VramMb} МБ" : "Общая / н/д")} · Драйвер: {(string.IsNullOrWhiteSpace(g.DriverVersion) ? "—" : g.DriverVersion)}", FontSize = 11 };
                meta.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
                sp.Children.Add(meta);
                card.Child = sp;
                GpusPanel.Children.Add(card);
            }
        }

        DisksPanel.Children.Clear();
        foreach (var disk in d.Disks)
        {
            var card = MakeSubCard(275);
            var sp = new StackPanel();
            var label = string.IsNullOrWhiteSpace(disk.Label) ? "Локальный диск" : disk.Label;
            sp.Children.Add(new TextBlock { Text = $"{disk.Drive}  ({label}) · {disk.Fs}", FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
            double usedPct = disk.TotalGb > 0 ? Math.Clamp((disk.TotalGb - disk.FreeGb) / disk.TotalGb * 100.0, 0, 100) : 0;
            var bar = new ProgressBar { Height = 6, Minimum = 0, Maximum = 100, Value = 0, BorderThickness = new Thickness(0), Margin = new Thickness(0, 0, 0, 6) };
            bar.SetResourceReference(BackgroundProperty, "BgBrush");
            bar.SetResourceReference(ForegroundProperty, usedPct > 88 ? "WarningBrush" : "AccentBrush");
            Anim.AnimateProgress(bar, usedPct, 320);
            sp.Children.Add(bar);
            var freeTb = new TextBlock { Text = $"Свободно {disk.FreeGb:F1} из {disk.TotalGb:F1} ГБ ({usedPct:F0}% занято)", FontSize = 11 };
            freeTb.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            sp.Children.Add(freeTb);
            card.Child = sp;
            DisksPanel.Children.Add(card);
        }

        BuildCompatibilityAndKb(d);
    }

    private void BuildCompatibilityAndKb(SystemDetails d)
    {
        CompatKbPanel.Children.Clear();
        (bool Ok, string Title, string Detail)[] checks = Loc.IsEnglish
            ? [
                (d.IsAdmin, "Administrator privileges (UAC)", d.IsAdmin ? "Elevated — HKLM tweaks, Services and Scheduled Tasks available." : "Running as Standard User — HKLM / Service tweaks require Administrator elevation."),
                (d.MemoryValid || d.BaselinesCount == 0, "Memory file integrity (memory.mts)", d.MemoryValid ? "Valid JSON schema v3 ready for 1-click rollback." : "Memory file not created yet — will initialize on first change."),
                (!d.SafeMode, "Windows Boot Mode & Hook Engine", d.SafeMode ? "Windows Safe Mode detected — native hooks paused and Desktop recovery prepared." : "Normal Windows boot — all modules operational."),
                (d.Disks.All(x => x.FreeGb >= 5.0), "System drive free space", "Checking disk capacity before DISM / component operations."),
                (true, "KB #1: Explorer visual changes not visible", "Use 'Restart Explorer' button in the top bar after Taskbar or Context Menu tweaks."),
                (true, "KB #2: Native C++ mod compilation failed", "Install Visual Studio 2022 BuildTools (C++ Desktop workload) or import a precompiled x64 .dll directly."),
                (true, "KB #3: Emergency rollback after crash / Safe Mode", "If Windows enters Safe Mode or crashes cleanly, Desktop\\MyTweakerStudio_Recovery provides 01_rollback_all.reg + 02_rollback_all.bat.")
            ]
            : [
                (d.IsAdmin, "Права администратора (UAC)", d.IsAdmin ? "Повышены — доступны HKLM-твики, службы и задачи планировщика." : "Обычный пользователь — для HKLM и служб требуется запуск от имени администратора."),
                (d.MemoryValid || d.BaselinesCount == 0, "Целостность файла памяти (memory.mts)", d.MemoryValid ? "Файл памяти исправен и готов к откату в 1 клик." : "Будет автоматически создан при первом изменении параметров."),
                (!d.SafeMode, "Режим загрузки Windows и хуки", d.SafeMode ? "Обнаружен Безопасный режим — нативные хуки остановлены, на рабочем столе создана папка восстановления." : "Обычная загрузка Windows — модули работают штатно."),
                (d.Disks.All(x => x.FreeGb >= 5.0), "Свободное место на дисках", "Рекомендуется не менее 5 ГБ на системном диске для операций со службами и DISM."),
                (true, "База знаний #1: Твик Проводника или панели задач не применился сразу", "Нажмите кнопку «Перезапустить Explorer» в верхней панели или перелогиньтесь."),
                (true, "База знаний #2: Ошибка сборки C++ мода в Мастерской", "Для локальной компиляции .cpp нужен Visual Studio 2022 BuildTools (C++), либо импортируйте готовый x64 .dll файл."),
                (true, "База знаний #3: Аварийный откат при сбое / Safe Mode", "Если Windows попадёт в Безопасный режим, MyTweakerStudio автоматически создаст на рабочем столе папку восстановления (.reg + .bat).")
            ];

        foreach (var (ok, title, detail) in checks)
        {
            var row = new Border { Margin = new Thickness(0, 0, 0, 8), Padding = new Thickness(12, 9, 12, 9), BorderThickness = new Thickness(1) };
            row.SetResourceReference(Border.BackgroundProperty, "PanelBrush");
            row.SetResourceReference(Border.BorderBrushProperty, "GlassBorderBrush");
            row.SetResourceReference(Border.CornerRadiusProperty, "SmallCornerRadius");

            var dp = new DockPanel();
            var glyph = AppIcons.Create(ok ? "IconCheck" : "IconWarning", 13.5, ok ? "SuccessBrush" : "WarningBrush", 1.8);
            glyph.Margin = new Thickness(0, 0, 10, 0);
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = title, FontSize = 12.5, FontWeight = FontWeights.SemiBold });
            var dTb = new TextBlock { Text = detail, FontSize = 11, TextWrapping = TextWrapping.Wrap };
            dTb.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            sp.Children.Add(dTb);
            dp.Children.Add(glyph);
            dp.Children.Add(sp);
            row.Child = dp;
            CompatKbPanel.Children.Add(row);
        }
    }

    private static void AddRow(StackPanel panel, string key, string value)
    {
        var dp = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var k = new TextBlock { Text = key, FontSize = 12 };
        k.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        var v = new TextBlock { Text = string.IsNullOrWhiteSpace(value) ? "—" : value, FontSize = 12, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right, TextTrimming = TextTrimming.CharacterEllipsis };
        DockPanel.SetDock(v, Dock.Right);
        dp.Children.Add(v);
        dp.Children.Add(k);
        panel.Children.Add(dp);
    }

    private static Border MakeSubCard(double width)
    {
        var b = new Border
        {
            Width = width,
            Margin = new Thickness(0, 0, 12, 10),
            Padding = new Thickness(14, 12, 14, 12),
            BorderThickness = new Thickness(1)
        };
        b.SetResourceReference(Border.BackgroundProperty, "PanelBrush");
        b.SetResourceReference(Border.BorderBrushProperty, "GlassBorderBrush");
        b.SetResourceReference(Border.CornerRadiusProperty, "SmallCornerRadius");
        return b;
    }

    private async void OnRefresh(object sender, RoutedEventArgs e)
    {
        await LoadAsync();
        _state.Notify("Сведения о системе обновлены");
    }

    private void OnCopyReport(object sender, RoutedEventArgs e)
    {
        if (_details == null) return;
        var d = _details;
        var sb = new StringBuilder();
        sb.AppendLine($"MyTweakerStudio {d.AppVersion} (Core {d.CoreDllVersion})");
        sb.AppendLine($"OS: {d.OsName} {d.OsDisplayVersion} (Build {d.OsBuild}, {d.OsArch})");
        sb.AppendLine($"Host: {d.Hostname} | UAC: {d.UacStatus}");
        sb.AppendLine($"CPU: {d.CpuName} ({d.CpuCores}C/{d.CpuThreads}T @ {d.CpuMhz} MHz)");
        sb.AppendLine($"RAM: {d.RamAvailableMb} / {d.RamTotalMb} MB free ({d.RamUsedPercent}% used)");
        foreach (var g in d.Gpus) sb.AppendLine($"GPU: {g.Name} ({g.VramMb} MB, drv {g.DriverVersion})");
        foreach (var dk in d.Disks) sb.AppendLine($"Disk {dk.Drive} ({dk.Fs}): {dk.FreeGb:F1}/{dk.TotalGb:F1} GB free");
        Clipboard.SetText(sb.ToString());
        _state.Notify("Диагностический отчёт скопирован в буфер обмена");
    }

    private void OnTiPresetEdge(object sender, RoutedEventArgs e)
    {
        TiActionBox.SelectedIndex = 0;
        TiTargetBox.Text = @"C:\Program Files (x86)\Microsoft\EdgeUpdate";
    }

    private void OnTiPresetXbox(object sender, RoutedEventArgs e)
    {
        TiActionBox.SelectedIndex = 1;
        TiTargetBox.Text = "Microsoft.Xbox";
    }

    private void OnTiPresetOneDrive(object sender, RoutedEventArgs e)
    {
        TiActionBox.SelectedIndex = 0;
        TiTargetBox.Text = @"C:\Windows\System32\OneDriveSetup.exe";
    }

    private void OnTiPresetFile(object sender, RoutedEventArgs e)
    {
        TiActionBox.SelectedIndex = 0;
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Выберите файл для удаления через TrustedInstaller" };
        if (dlg.ShowDialog() == true) TiTargetBox.Text = dlg.FileName;
    }

    private async void OnRunTrustedInstaller(object sender, RoutedEventArgs e)
    {
        var action = (TiActionBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "delete_file";
        var target = TiTargetBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(target))
        {
            _state.Notify(Loc.T("Enter a target path, package, key, or service.", "Укажите путь, имя AppX, ветку реестра или службу."), true);
            return;
        }

        var confirm = MessageBox.Show(
            Loc.T(
                $"Run action \"{action}\" on:\n{target}\n\nusing NT SERVICE\\TrustedInstaller token?",
                $"Выполнить действие «{action}» над:\n{target}\n\nот имени супер-админа NT SERVICE\\TrustedInstaller?"),
            "TrustedInstaller Super-Admin",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;

        TiRunBtn.IsEnabled = false;
        TiOutputBox.Text = Loc.T("Impersonating NT SERVICE\\TrustedInstaller...", "Выполнение с токеном TrustedInstaller...");
        try
        {
            var res = await Task.Run(() => CoreBridge.RunTrustedInstaller(action, target));
            TiOutputBox.Text = $"{res.ElevatedAs} | Exit={res.ExitCode}\n{res.Message}\n{res.Output}".Trim();
            _state.Notify(res.Message, !res.Ok);
        }
        finally
        {
            TiRunBtn.IsEnabled = true;
        }
    }
}
