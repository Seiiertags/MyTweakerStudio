using System.Windows;
using System.Windows.Controls;
using WinTweakStudio.Controls;
using WinTweakStudio.Services;

namespace WinTweakStudio.Views;

public partial class MemoryView : UserControl
{
    private readonly AppState _state;

    public MemoryView(AppState state)
    {
        InitializeComponent();
        _state = state;
        _state.StateUpdated += () => Render(animate: false);
        _state.RamUpdated += ram =>
        {
            if (!IsLoaded) return;
            if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(() => UpdateRam(ram.TotalRamMb, ram.AvailableRamMb, ram.MemoryLoadPercent, ram.TotalPagefileMb, ram.AvailablePagefileMb)); return; }
            UpdateRam(ram.TotalRamMb, ram.AvailableRamMb, ram.MemoryLoadPercent, ram.TotalPagefileMb, ram.AvailablePagefileMb);
        };
        Loaded += (_, _) => Render(animate: true);
        Loc.LanguageChanged += () => Render(animate: false);
    }

    private void UpdateRam(ulong totalRamMb, ulong availRamMb, uint pct, ulong totalPfMb, ulong availPfMb)
    {
        double usedGb = (totalRamMb - availRamMb) / 1024.0;
        double totalGb = totalRamMb / 1024.0;
        RamStatsText.Text = $"Занято {usedGb:F1} из {totalGb:F1} ГБ ({pct}%) · Свободно {availRamMb} МБ";
        Anim.AnimateProgress(RamProgress, pct);
        PagefileStatsText.Text = $"Виртуальная память / Pagefile: свободно {availPfMb / 1024.0:F1} из {totalPfMb / 1024.0:F1} ГБ";
    }

    private void Render(bool animate = true)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(() => Render(animate)); return; }
        if (!IsLoaded) return;
        var p = _state.Payload;
        var sys = p.System;
        var mem = p.Memory;

        MemoryPathText.Text = $"{(Loc.IsEnglish ? "Memory file:" : "Файл памяти:")} {p.MemoryFilePath}";
        TitleText.Text = Loc.T("mem_title");
        AppIcons.SetButtonContent(RevertAllBtn, "IconRevert", Loc.T("mem_revert_all"), 13.5, 7);
        AppIcons.SetButtonContent(CreateRecoveryBtn, "IconShield", Loc.T("mem_export_recovery"), 13.5, 7);
        AppIcons.SetButtonContent(OptimizeRamBtn, "IconClean", Loc.T("mem_optimize_ram"), 14, 7);
        UpdateRam(sys.TotalRamMb, sys.AvailableRamMb, sys.MemoryLoadPercent, sys.TotalPagefileMb, sys.AvailablePagefileMb);

        BaselinesCount.Text = mem.Baselines.Count.ToString();
        HistoryCount.Text = mem.History.Count.ToString();
        FileSizeText.Text = $"{Math.Max(1, p.MemoryFileBytes / 1024.0):F1} КБ";
        RevertAllBtn.IsEnabled = mem.Baselines.Count > 0;

        BaselinesPanel.Children.Clear();
        if (mem.Baselines.Count == 0)
        {
            BaselinesPanel.Children.Add(EmptyBox("Пока нет изменённых параметров. При первом переключении любого твика сюда запишется его оригинал."));
        }
        else
        {
            int bIdx = 0;
            foreach (var rec in mem.Baselines.Values.OrderByDescending(x => x.CapturedUnix))
            {
                var dt = DateTimeOffset.FromUnixTimeSeconds((long)rec.CapturedUnix).ToLocalTime().ToString("dd.MM.yyyy HH:mm");
                var row = new Border
                {
                    Margin = new Thickness(0, 0, 0, 8),
                    Padding = new Thickness(14, 11, 14, 11),
                    BorderThickness = new Thickness(1)
                };
                row.SetResourceReference(Border.BackgroundProperty, "CardBrush");
                row.SetResourceReference(Border.BorderBrushProperty, "GlassBorderBrush");
                row.SetResourceReference(Border.CornerRadiusProperty, "SmallCornerRadius");

                var dp = new DockPanel();
                var btn = new Button
                {
                    Style = (Style)FindResource("GhostBtn"),
                    Padding = new Thickness(11, 6, 11, 6),
                    FontSize = 11
                };
                AppIcons.SetButtonContent(btn, "IconRevert", Loc.T("mem_revert_one"), 12, 6);
                DockPanel.SetDock(btn, Dock.Right);
                btn.Click += async (_, _) =>
                {
                    btn.IsEnabled = false;
                    await _state.RevertTweakAsync(rec.TweakId);
                };

                var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                info.Children.Add(new TextBlock { Text = rec.TweakName, FontSize = 13, FontWeight = FontWeights.SemiBold });
                var sub = new TextBlock { Text = $"Снято: {dt}  ·  Ключей в снимке: {rec.Entries.Count}  ·  ID: {rec.TweakId}", FontSize = 11 };
                sub.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
                info.Children.Add(sub);

                dp.Children.Add(btn);
                dp.Children.Add(info);
                row.Child = dp;
                if (animate && bIdx < 16) Anim.FadeSlideIn(row, 8, Math.Min(bIdx * 16, 140));
                bIdx++;
                BaselinesPanel.Children.Add(row);
            }
        }

        HistoryPanel.Children.Clear();
        if (mem.History.Count == 0)
        {
            HistoryPanel.Children.Add(EmptyBox("Журнал операций пока пуст."));
        }
        else
        {
            foreach (var h in mem.History.Take(30))
            {
                var dt = DateTimeOffset.FromUnixTimeSeconds((long)h.TimestampUnix).ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss");
                var row = new Border
                {
                    Margin = new Thickness(0, 0, 0, 7),
                    Padding = new Thickness(14, 10, 14, 10),
                    BorderThickness = new Thickness(1)
                };
                row.SetResourceReference(Border.BackgroundProperty, "CardBrush");
                row.SetResourceReference(Border.BorderBrushProperty, "GlassBorderBrush");
                row.SetResourceReference(Border.CornerRadiusProperty, "SmallCornerRadius");

                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                var glyph = AppIcons.Create(h.Ok ? "IconCheck" : "IconWarning", 13.5, h.Ok ? "SuccessBrush" : "DangerBrush", 1.8);
                glyph.Margin = new Thickness(0, 0, 10, 0);

                var copy = new StackPanel();
                copy.Children.Add(new TextBlock { Text = h.Title, FontSize = 12.5, FontWeight = FontWeights.SemiBold });
                var sub = new TextBlock { Text = $"{dt}  ·  {h.Detail}", FontSize = 11 };
                sub.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
                copy.Children.Add(sub);

                sp.Children.Add(glyph);
                sp.Children.Add(copy);
                row.Child = sp;
                HistoryPanel.Children.Add(row);
            }
        }
    }

    private static Border EmptyBox(string text)
    {
        var b = new Border { Padding = new Thickness(20), BorderThickness = new Thickness(1) };
        b.SetResourceReference(Border.BackgroundProperty, "PanelBrush");
        b.SetResourceReference(Border.BorderBrushProperty, "BorderBrushKey");
        b.SetResourceReference(Border.CornerRadiusProperty, "SmallCornerRadius");
        var tb = new TextBlock { Text = text, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center };
        tb.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        b.Child = tb;
        return b;
    }

    private async void OnOptimizeRam(object sender, RoutedEventArgs e)
    {
        OptimizeRamBtn.IsEnabled = false;
        try { await _state.OptimizeRamAsync(); }
        finally { OptimizeRamBtn.IsEnabled = true; }
    }

    private async void OnRevertAll(object sender, RoutedEventArgs e)
    {
        var confirm = MessageBox.Show(
            "Вернуть все изменённые твики из файла памяти к их исходным значениям?",
            "Полный откат из файла памяти",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        RevertAllBtn.IsEnabled = false;
        try { await _state.RevertAllAsync(); }
        finally { RevertAllBtn.IsEnabled = true; }
    }

    private async void OnClearHistory(object sender, RoutedEventArgs e)
    {
        var res = await Task.Run(() => CoreBridge.ClearHistory(_state.MemoryPath));
        await _state.ReloadAsync();
        _state.Notify(res.Message, !res.Ok);
    }

    private async void OnManualRecoveryBundle(object sender, RoutedEventArgs e)
    {
        if (_state.Payload.Memory.Baselines.Count == 0)
        {
            _state.Notify(Loc.IsEnglish ? "No active tweak baselines to back up." : "Нет изменённых твиков для формирования аварийного отката.", true);
            return;
        }
        var res = await Task.Run(() => WorkshopBridge.CheckAndPrepareRecovery(_state.MemoryPath, null, simulate: true));
        _state.Notify(res.Message, !res.Ok);
    }
}
