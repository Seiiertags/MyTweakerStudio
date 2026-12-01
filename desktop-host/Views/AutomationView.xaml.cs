using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using WinTweakStudio.Models;
using WinTweakStudio.Services;

namespace WinTweakStudio.Views;

public partial class AutomationView : UserControl
{
    private readonly AppState _state;
    private readonly Dictionary<string, CheckBox> _builderChecks = new();
    private bool _isRunning;

    public AutomationView(AppState state)
    {
        InitializeComponent();
        _state = state;
        _state.StateUpdated += Render;
        Loc.LanguageChanged += Render;
        Loaded += (_, _) => Render();
    }

    private void Render()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(Render); return; }
        TitleText.Text = Loc.T("auto_title");
        SubTitleText.Text = Loc.T("auto_sub");
        ImportProfileBtn.Content = Loc.T("auto_import_prof");
        ToggleBuilderBtn.Content = Loc.T("auto_new_prof");
        BuildPresetCards();
        BuildCustomCards();
    }

    private void BuildPresetCards()
    {
        PresetsPanel.Children.Clear();
        int idx = 0;
        foreach (var preset in _state.Payload.Presets)
        {
            var compatTweaks = _state.Payload.Tweaks
                .Where(t => t.Compatible && preset.TweakIds.Contains(t.Id))
                .ToList();
            int alreadyOn = compatTweaks.Count(t => t.State == 1);

            var card = CreateScenarioCard(
                preset.Icon,
                preset.Name,
                preset.Subtitle,
                compatTweaks.Count,
                alreadyOn,
                () => RunAutomationAsync(preset.Name, preset.TweakIds, true),
                () => RunAutomationAsync(preset.Name, preset.TweakIds, false),
                null);

            Anim.FadeSlideIn(card, 12, idx * 35);
            idx++;
            PresetsPanel.Children.Add(card);
        }
    }

    private void BuildCustomCards()
    {
        CustomProfilesPanel.Children.Clear();
        var customs = _state.Payload.Memory.CustomProfiles;
        CustomProfilesHeader.Visibility = customs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        foreach (var prof in customs)
        {
            var compatTweaks = _state.Payload.Tweaks
                .Where(t => t.Compatible && prof.TweakIds.Contains(t.Id))
                .ToList();
            int alreadyOn = compatTweaks.Count(t => t.State == 1);

            var card = CreateScenarioCard(
                "★",
                prof.Name,
                prof.Description,
                compatTweaks.Count,
                alreadyOn,
                () => RunAutomationAsync(prof.Name, prof.TweakIds, true),
                () => RunAutomationAsync(prof.Name, prof.TweakIds, false),
                async () =>
                {
                    await Task.Run(() => CoreBridge.DeleteCustomProfile(_state.MemoryPath, prof.Id));
                    await _state.ReloadAsync();
                    _state.Notify($"Профиль «{prof.Name}» удалён");
                });
            CustomProfilesPanel.Children.Add(card);
        }
    }

    private Border CreateScenarioCard(
        string icon,
        string title,
        string subtitle,
        int total,
        int alreadyOn,
        Func<Task> onApply,
        Func<Task> onDisable,
        Func<Task>? onDelete)
    {
        var card = new Border
        {
            Width = 468,
            Margin = new Thickness(0, 0, 14, 14),
            Padding = new Thickness(18, 16, 18, 16),
            BorderThickness = new Thickness(1)
        };
        card.SetResourceReference(Border.BackgroundProperty, "CardBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "GlassBorderBrush");
        card.SetResourceReference(Border.CornerRadiusProperty, "GlobalCornerRadius");

        var sp = new StackPanel();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };

        var iconBox = new Border { Width = 38, Height = 38, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 12, 0) };
        iconBox.SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush");
        iconBox.Child = new TextBlock { Text = icon, FontSize = 17, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

        var countBadge = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 3, 8, 3), VerticalAlignment = VerticalAlignment.Center };
        countBadge.SetResourceReference(Border.BackgroundProperty, "SuccessSoftBrush");
        var countLbl = new TextBlock { Text = $"Включено {alreadyOn} / {total}", FontSize = 10.5, FontWeight = FontWeights.SemiBold };
        countLbl.SetResourceReference(TextBlock.ForegroundProperty, "SuccessBrush");
        countBadge.Child = countLbl;
        DockPanel.SetDock(countBadge, Dock.Right);

        head.Children.Add(countBadge);
        head.Children.Add(iconBox);
        head.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });

        var sub = new TextBlock { Text = subtitle, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, MinHeight = 34, Margin = new Thickness(0, 0, 0, 14) };
        sub.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");

        var actions = new DockPanel();
        var runBtn = new Button { Content = Loc.IsEnglish ? "▶ Apply all" : "▶ Применить всё", Style = (Style)FindResource("PrimaryBtn"), Margin = new Thickness(0, 0, 8, 0) };
        runBtn.Click += async (_, _) => await onApply();

        var offBtn = new Button { Content = Loc.IsEnglish ? "Disable" : "Отключить набор", Style = (Style)FindResource("GhostBtn"), Margin = new Thickness(0, 0, 8, 0) };
        offBtn.Click += async (_, _) => await onDisable();

        actions.Children.Add(runBtn);
        actions.Children.Add(offBtn);

        if (onDelete != null)
        {
            var expBtn = new Button { Content = "📤", ToolTip = Loc.T("auto_export_prof"), Style = (Style)FindResource("GhostBtn"), Padding = new Thickness(9, 6, 9, 6), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(4, 0, 0, 0) };
            DockPanel.SetDock(expBtn, Dock.Right);
            expBtn.Click += (_, _) => ExportProfileByName(title);
            actions.Children.Add(expBtn);

            var delBtn = new Button { Content = Loc.IsEnglish ? "Delete" : "Удалить", Style = (Style)FindResource("GhostBtn"), HorizontalAlignment = HorizontalAlignment.Right };
            DockPanel.SetDock(delBtn, Dock.Right);
            delBtn.Click += async (_, _) => await onDelete();
            actions.Children.Add(delBtn);
        }

        sp.Children.Add(head);
        sp.Children.Add(sub);
        sp.Children.Add(actions);
        card.Child = sp;

        Anim.AttachHoverLift(card);
        return card;
    }

    private async Task RunAutomationAsync(string name, IReadOnlyList<string> ids, bool enable)
    {
        if (_isRunning) return;
        if (!await _state.EnsureSafetyConsentAsync(Window.GetWindow(this))) return;
        if (enable)
        {
            var risky = _state.Payload.Tweaks
                .Where(t => ids.Contains(t.Id) && t.Risk is "Advanced" or "High" or "Moderate")
                .ToList();
            if (risky.Count > 0)
            {
                var confirm = MessageBox.Show(
                    $"Профиль «{name}» включает {risky.Count} твиков со средним/продвинутым уровнем вмешательства (в т.ч. службы, задачи или реестр).\n\n" +
                    "Перед применением будет создан снимок в memory.mts для полного отката.\nПродолжить?",
                    "Подтверждение пакета автоматизации",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Information);
                if (confirm != MessageBoxResult.Yes) return;
            }
        }
        _isRunning = true;

        try
        {
            PipelinePanel.Visibility = Visibility.Visible;
            PipelineItemsPanel.Children.Clear();
            PipelineTitle.Text = $"{(enable ? "Применение" : "Отключение")} профиля: {name}";
            PipelineStageText.Text = "Этап 1/3 — Создание снимков исходных значений в memory.mts...";
            PipelinePctText.Text = "15%";
            Anim.AnimateProgress(PipelineBar, 15);
            HighlightStep(1);
            Anim.FadeSlideIn(PipelinePanel, 10);

            await Task.Delay(220);

            PipelineStageText.Text = "Этап 2/3 — Пакетная запись оптимизаций ядром Rust...";
            PipelinePctText.Text = "55%";
            Anim.AnimateProgress(PipelineBar, 55);
            HighlightStep(2);

            var res = await Task.Run(() => CoreBridge.ApplyBatch(_state.MemoryPath, ids, enable, name));

            PipelineStageText.Text = "Этап 3/3 — Уведомление оболочки Windows и обновление состояния...";
            PipelinePctText.Text = "100%";
            Anim.AnimateProgress(PipelineBar, 100);
            HighlightStep(3);
            await Task.Delay(260);
            Anim.StopPulse(Step1Badge);
            Anim.StopPulse(Step2Badge);
            Anim.StopPulse(Step3Badge);

            int d = 0;
            foreach (var item in res.Items)
            {
                var chip = new Border
                {
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(10, 5, 10, 5),
                    Margin = new Thickness(0, 0, 8, 8),
                    BorderThickness = new Thickness(1)
                };
                chip.SetResourceReference(Border.BackgroundProperty, item.Ok ? "SuccessSoftBrush" : "DangerSoftBrush");
                chip.SetResourceReference(Border.BorderBrushProperty, item.Ok ? "SuccessBrush" : "DangerBrush");
                var tb = new TextBlock { Text = $"{(item.Ok ? "✓" : "!")} {item.Name}", FontSize = 11 };
                tb.SetResourceReference(TextBlock.ForegroundProperty, item.Ok ? "SuccessBrush" : "DangerBrush");
                chip.Child = tb;
                Anim.FadeSlideIn(chip, 8, d);
                d += 22;
                PipelineItemsPanel.Children.Add(chip);
            }

            if (res.RestartExplorer) _state.ExplorerRestartSuggested = true;
            if (res.RequiresReboot) _state.RebootSuggested = true;
            await _state.ReloadAsync();
            PipelineStageText.Text = $"{res.Message}{(res.RequiresReboot ? " (некоторые параметры потребуют перезагрузки ПК)" : "")}";
            _state.Notify(res.Message, !res.Ok);
        }
        finally
        {
            _isRunning = false;
        }
    }

    private void HighlightStep(int step)
    {
        Border[] badges = [Step1Badge, Step2Badge, Step3Badge];
        for (int i = 0; i < badges.Length; i++)
        {
            bool active = (i + 1) <= step;
            badges[i].SetResourceReference(Border.BackgroundProperty, active ? "AccentSoftBrush" : "PanelBrush");
            if ((i + 1) == step) Anim.StartPulse(badges[i], 0.72, 1.0, 550);
            else Anim.StopPulse(badges[i]);
        }
    }

    private void OnDismissPipeline(object sender, RoutedEventArgs e)
    {
        Anim.StopPulse(Step1Badge);
        Anim.StopPulse(Step2Badge);
        Anim.StopPulse(Step3Badge);
        PipelinePanel.Visibility = Visibility.Collapsed;
    }

    private void OnToggleBuilder(object sender, RoutedEventArgs e)
    {
        bool open = BuilderPanel.Visibility != Visibility.Visible;
        BuilderPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (open)
        {
            BuilderTweaksPanel.Children.Clear();
            _builderChecks.Clear();
            foreach (var t in _state.Payload.Tweaks.Where(x => x.Compatible))
            {
                var cb = new CheckBox
                {
                    Content = t.Name,
                    Width = 290,
                    Margin = new Thickness(0, 0, 10, 8),
                    FontSize = 11.5
                };
                cb.SetResourceReference(CheckBox.ForegroundProperty, "TextBrush");
                _builderChecks[t.Id] = cb;
                BuilderTweaksPanel.Children.Add(cb);
            }
            foreach (var ct in _state.Payload.CustomTweaks)
            {
                var cb = new CheckBox
                {
                    Content = $"★ {ct.Name}",
                    Width = 290,
                    Margin = new Thickness(0, 0, 10, 8),
                    FontSize = 11.5
                };
                cb.SetResourceReference(CheckBox.ForegroundProperty, "AccentBrush");
                _builderChecks[ct.Id] = cb;
                BuilderTweaksPanel.Children.Add(cb);
            }
            Anim.FadeSlideIn(BuilderPanel, 10);
        }
    }

    private async void OnSaveCustomProfile(object sender, RoutedEventArgs e)
    {
        var name = ProfileNameBox.Text.Trim();
        var ids = _builderChecks.Where(kv => kv.Value.IsChecked == true).Select(kv => kv.Key).ToList();
        if (string.IsNullOrEmpty(name) || ids.Count == 0)
        {
            _state.Notify("Укажите название и выберите хотя бы 1 твик", true);
            return;
        }

        var profile = new CustomProfile
        {
            Id = $"custom-{Guid.NewGuid().ToString("N")[..8]}",
            Name = name,
            Description = ProfileDescBox.Text.Trim(),
            TweakIds = ids
        };
        var res = await Task.Run(() => CoreBridge.SaveCustomProfile(_state.MemoryPath, profile));
        BuilderPanel.Visibility = Visibility.Collapsed;
        await _state.ReloadAsync();
        _state.Notify(res.Message, !res.Ok);
    }

    private async void OnImportProfile(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Filter = "Профиль MyTweakerStudio (*.mtsprofile;*.json)|*.mtsprofile;*.json"
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var json = await File.ReadAllTextAsync(dlg.FileName);
            var prof = JsonSerializer.Deserialize<CustomProfile>(json);
            if (prof == null || string.IsNullOrWhiteSpace(prof.Name) || prof.TweakIds.Count == 0)
            {
                _state.Notify(Loc.IsEnglish ? "Invalid profile file" : "Некорректный файл профиля", true);
                return;
            }
            prof.Id = $"imp-{Guid.NewGuid().ToString("N")[..8]}";
            var res = await Task.Run(() => CoreBridge.SaveCustomProfile(_state.MemoryPath, prof));
            await _state.ReloadAsync();
            _state.Notify(res.Message, !res.Ok);
        }
        catch (Exception ex)
        {
            _state.Notify(ex.Message, true);
        }
    }

    private void ExportProfileByName(string name)
    {
        var prof = _state.Payload.Memory.CustomProfiles.FirstOrDefault(p => p.Name == name);
        if (prof == null) return;
        var dlg = new SaveFileDialog
        {
            Filter = "Профиль MyTweakerStudio (*.mtsprofile)|*.mtsprofile",
            FileName = $"{prof.Id}.mtsprofile"
        };
        if (dlg.ShowDialog() == true)
        {
            File.WriteAllText(dlg.FileName, JsonSerializer.Serialize(prof, new JsonSerializerOptions { WriteIndented = true }));
            _state.Notify(Loc.IsEnglish ? $"Profile exported: {Path.GetFileName(dlg.FileName)}" : $"Профиль экспортирован: {Path.GetFileName(dlg.FileName)}");
        }
    }
}
