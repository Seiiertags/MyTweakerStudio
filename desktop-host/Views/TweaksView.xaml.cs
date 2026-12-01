using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WinTweakStudio.Controls;
using WinTweakStudio.Models;
using WinTweakStudio.Services;

namespace WinTweakStudio.Views;

public partial class TweaksView : UserControl
{
    private readonly AppState _state;
    private string _selectedCategory = "All";
    private double _lastWidth = 960;
    private CancellationTokenSource? _searchDebounce;

    private sealed record CardVisual(
        Border Card,
        AnimatedToggleSwitch Toggle,
        TextBlock StateLabel,
        DockPanel BottomRow,
        TweakSnapshot Tweak);

    private readonly Dictionary<string, CardVisual> _cardMap = new();

    private static readonly (string Key, string Label)[] Categories =
    [
        ("All", "Все"),
        ("Appearance", "Облик"),
        ("Taskbar", "Панель задач"),
        ("Explorer", "Проводник"),
        ("Performance", "Производительность"),
        ("Memory", "Память и SSD"),
        ("Privacy", "Приватность"),
        ("Network", "Сеть и Система"),
        ("Services", "Службы и Задачи"),
        ("Custom", "★ Пользовательские")
    ];

    public TweaksView(AppState state)
    {
        InitializeComponent();
        _state = state;
        _state.StateUpdated += RenderFull;
        _state.SingleTweakUpdated += UpdateSingleCardInPlace;
        Loc.LanguageChanged += RenderFull;
        Unloaded += (_, _) => _searchDebounce?.Cancel();
        Loaded += (_, _) => RenderFull();
    }

    public void SelectCategory(string category)
    {
        _selectedCategory = category;
        RenderFull();
    }

    private void OnFilterChanged(object sender, RoutedEventArgs e) => RenderFull();
    private async void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        _searchDebounce?.Cancel();
        var cts = _searchDebounce = new CancellationTokenSource();
        try
        {
            await Task.Delay(140, cts.Token);
            RenderCardsOnly(animate: false);
        }
        catch (TaskCanceledException) { }
    }

    private void OnHostSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (Math.Abs(e.NewSize.Width - _lastWidth) > 28)
        {
            _lastWidth = e.NewSize.Width;
            bool isList = _state.Payload.Memory.Customization.CardLayout == "list";
            double avail = Math.Max(420, _lastWidth - 28);
            double cardWidth = isList ? avail - 8 : (avail > 860 ? (avail - 28) / 2.0 : avail - 8);
            foreach (var v in _cardMap.Values)
            {
                v.Card.Width = cardWidth;
            }
        }
    }

    private void RenderFull()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(RenderFull); return; }
        TitleText.Text = Loc.T("tweaks_title");
        OnlyActiveCheck.Content = Loc.T("only_active");
        OnlyFavCheck.Content = Loc.T("only_fav");
        BuildCategoryBar();
        RenderCardsOnly(animate: true);
    }

    private void BuildCategoryBar()
    {
        CategoryBar.Children.Clear();
        var compat = _state.Payload.Tweaks.Where(t => t.Compatible).ToList();
        var customCount = _state.Payload.CustomTweaks.Count;

        foreach (var (key, _) in Categories)
        {
            string label = Loc.CategoryLabel(key);
            int count = key switch
            {
                "All" => compat.Count + customCount,
                "Custom" => customCount,
                _ => compat.Count(t => t.Category == key)
            };

            bool active = _selectedCategory == key;
            var btn = new Button
            {
                Margin = new Thickness(0, 0, 8, 0),
                Padding = new Thickness(13, 7, 13, 7),
                Cursor = System.Windows.Input.Cursors.Hand,
                Content = $"{label}  ({count})",
                FontSize = 12,
                FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                BorderThickness = new Thickness(1),
                Style = (Style)FindResource("GhostBtn")
            };
            if (active)
            {
                btn.SetResourceReference(BackgroundProperty, "AccentSoftBrush");
                btn.SetResourceReference(ForegroundProperty, "AccentBrush");
                btn.SetResourceReference(BorderBrushProperty, "AccentBorderBrush");
            }
            btn.Click += (_, _) =>
            {
                _selectedCategory = key;
                BuildCategoryBar();
                RenderCardsOnly(animate: true);
            };
            CategoryBar.Children.Add(btn);
        }
    }

    private IEnumerable<TweakSnapshot> UnifiedTweaks()
    {
        foreach (var t in _state.Payload.Tweaks.Where(x => x.Compatible))
            yield return t;

        foreach (var c in _state.Payload.CustomTweaks)
        {
            var first = c.Ops.FirstOrDefault();
            string regPath = first == null ? "" : $"{first.Hive}\\{first.Path}\\{first.ValueName}";
            yield return new TweakSnapshot
            {
                Id = c.Id,
                Name = c.Name,
                Description = c.Description,
                Category = c.Category,
                Os = c.Os,
                Compatible = true,
                Risk = "Moderate",
                OffLabel = "Выкл.",
                OnLabel = "Вкл.",
                State = c.State,
                RegistryPath = regPath,
                IsCustom = true,
                AuthorName = c.AuthorName
            };
        }
    }

    private void RenderCardsOnly(bool animate)
    {
        CardsPanel.Children.Clear();
        _cardMap.Clear();

        var q = SearchBox.Text.Trim();
        bool onlyActive = OnlyActiveCheck.IsChecked == true;
        bool onlyFav = OnlyFavCheck.IsChecked == true;
        var favs = _state.Payload.Memory.Favorites;
        var baselines = _state.Payload.Memory.Baselines;
        bool isList = _state.Payload.Memory.Customization.CardLayout == "list";

        var all = UnifiedTweaks().ToList();
        var items = all
            .Where(t => _selectedCategory == "All" ||
                        (_selectedCategory == "Custom" ? t.IsCustom : t.Category == _selectedCategory))
            .Where(t => !onlyActive || t.State == 1)
            .Where(t => !onlyFav || favs.Contains(t.Id))
            .Where(t => string.IsNullOrEmpty(q) ||
                        t.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                        t.Description.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                        t.RegistryPath.Contains(q, StringComparison.OrdinalIgnoreCase))
            .ToList();

        SubTitleText.Text = Loc.IsEnglish
            ? $"Available for your OS: {all.Count} · Showing: {items.Count}"
            : $"Доступно для вашей системы: {all.Count} · Показано: {items.Count}";

        double avail = Math.Max(420, _lastWidth - 28);
        double cardWidth = isList ? avail - 8 : (avail > 860 ? Math.Floor((avail - 28) / 2.0) : avail - 8);

        if (items.Count == 0)
        {
            var empty = new Border
            {
                Width = avail - 8,
                Padding = new Thickness(32),
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = Loc.T("empty_filter"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    FontSize = 13
                }
            };
            empty.SetResourceReference(Border.BackgroundProperty, "CardBrush");
            empty.SetResourceReference(Border.BorderBrushProperty, "BorderBrushKey");
            empty.SetResourceReference(Border.CornerRadiusProperty, "GlobalCornerRadius");
            CardsPanel.Children.Add(empty);
            return;
        }

        int i = 0;
        foreach (var t in items)
        {
            var visual = BuildTweakCard(t, cardWidth, favs.Contains(t.Id), baselines.ContainsKey(t.Id));
            if (animate && i < 12) Anim.FadeSlideIn(visual.Card, 8, i * 10);
            i++;
            _cardMap[t.Id] = visual;
            CardsPanel.Children.Add(visual.Card);
        }
    }

    private void UpdateSingleCardInPlace(string tweakId, int newState)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(() => UpdateSingleCardInPlace(tweakId, newState)); return; }
        if (!_cardMap.TryGetValue(tweakId, out var v)) return;

        v.Tweak.State = newState;
        v.Toggle.IsEnabled = true;
        v.Toggle.IsChecked = newState == 1;
        v.Card.SetResourceReference(Border.BorderBrushProperty, newState == 1 ? "AccentBorderBrush" : "GlassBorderBrush");
        ApplyStatusAndRevertButton(v.BottomRow, v.StateLabel, v.Tweak, _state.Payload.Memory.Baselines.ContainsKey(tweakId));
    }

    private CardVisual BuildTweakCard(TweakSnapshot t, double width, bool isFav, bool hasBaseline)
    {
        var card = new Border
        {
            Width = width,
            BorderThickness = new Thickness(1),
            ToolTip = $"Ключ: {t.RegistryPath}"
        };
        card.SetResourceReference(Border.BackgroundProperty, "CardBrush");
        card.SetResourceReference(Border.BorderBrushProperty, t.State == 1 ? "AccentBorderBrush" : "GlassBorderBrush");
        card.SetResourceReference(Border.CornerRadiusProperty, "GlobalCornerRadius");
        card.SetResourceReference(Border.PaddingProperty, "CardPadding");
        card.SetResourceReference(Border.MarginProperty, "CardMargin");

        var root = new StackPanel();
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };

        var badges = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        badges.Children.Add(MakeBadge(t.Os switch { "Win11" => "WIN 11", "Win10" => "WIN 10", _ => "WIN 10/11" }, "AccentSoftBrush", "AccentBrush"));

        if (t.IsCustom)
        {
            badges.Children.Add(MakeBadge($"МОЙ · {t.AuthorName}", "WarningSoftBrush", "WarningBrush"));
        }
        else
        {
            var (riskText, riskBg, riskFg) = t.Risk switch
            {
                "Advanced" => ("ПРОДВИНУТЫЙ", "DangerSoftBrush", "DangerBrush"),
                "Moderate" => ("СРЕДНИЙ РИСК", "WarningSoftBrush", "WarningBrush"),
                _ => ("БЕЗОПАСНО", "SuccessSoftBrush", "SuccessBrush")
            };
            badges.Children.Add(MakeBadge(riskText, riskBg, riskFg));
        }

        if (t.RequiresReboot) badges.Children.Add(MakeBadge("РЕБУТ", "WarningSoftBrush", "WarningBrush"));
        if (t.RestartExplorer) badges.Children.Add(MakeBadge("EXPLORER", "PanelBrush", "MutedBrush"));

        var rightControls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(rightControls, Dock.Right);

        var favBtn = new Button
        {
            Content = isFav ? "★" : "☆",
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            FontSize = 15,
            Cursor = System.Windows.Input.Cursors.Hand,
            Margin = new Thickness(0, 0, 8, 0),
            ToolTip = Loc.T("fav_tooltip")
        };
        favBtn.SetResourceReference(ForegroundProperty, isFav ? "WarningBrush" : "MutedBrush");
        favBtn.Click += async (_, _) =>
        {
            bool nowFav = favBtn.Content?.ToString() == "☆";
            var res = await Task.Run(() => CoreBridge.ToggleFavorite(_state.MemoryPath, t.Id));
            var list = _state.Payload.Memory.Favorites;
            if (nowFav)
            {
                if (!list.Contains(t.Id)) list.Add(t.Id);
            }
            else
            {
                list.Remove(t.Id);
            }
            favBtn.Content = nowFav ? "★" : "☆";
            favBtn.SetResourceReference(ForegroundProperty, nowFav ? "WarningBrush" : "MutedBrush");
            if (OnlyFavCheck.IsChecked == true && !nowFav)
            {
                RenderCardsOnly(animate: false);
            }
            if (!res.Ok) _state.Notify(res.Message, true);
        };

        var toggle = new AnimatedToggleSwitch { IsChecked = t.State == 1 };
        toggle.Click += async (_, _) =>
        {
            bool target = toggle.IsChecked == true;
            if (!await _state.EnsureSafetyConsentAsync(Window.GetWindow(this)))
            {
                toggle.IsChecked = t.State == 1;
                return;
            }
            if (target && (t.Risk is "Advanced" or "High" or "Moderate"))
            {
                string level = Loc.RiskLabel(t.Risk);
                string extra = t.RequiresReboot
                    ? (Loc.IsEnglish ? "\n• System reboot may be required." : "\n• Может потребоваться перезагрузка ПК.")
                    : "";
                var res = MessageBox.Show(
                    Loc.IsEnglish
                        ? $"Tweak «{t.Name}» is marked as {level}.\n\n{t.Description}{extra}\n\nOriginal state is saved in memory.mts for rollback.\nApply this change?"
                        : $"Твик «{t.Name}» имеет уровень: {level}.\n\n{t.Description}{extra}\n\nИсходное состояние будет сохранено в memory.mts для отката.\nПрименить изменение?",
                    Loc.IsEnglish ? "Confirm tweak change" : "Подтверждение твика",
                    MessageBoxButton.YesNo,
                    t.Risk == "Moderate" ? MessageBoxImage.Information : MessageBoxImage.Warning);
                if (res != MessageBoxResult.Yes)
                {
                    toggle.IsChecked = t.State == 1;
                    return;
                }
            }
            toggle.IsEnabled = false;
            await _state.ApplyTweakAsync(t.Id, target);
        };

        rightControls.Children.Add(favBtn);
        rightControls.Children.Add(toggle);

        top.Children.Add(rightControls);
        top.Children.Add(badges);

        var title = new TextBlock { Text = t.Name, FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };
        var desc = new TextBlock { Text = t.Description, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, MinHeight = 32 };
        desc.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");

        var bottom = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var stateLbl = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        ApplyStatusAndRevertButton(bottom, stateLbl, t, hasBaseline);

        root.Children.Add(top);
        root.Children.Add(title);
        root.Children.Add(desc);
        root.Children.Add(bottom);

        card.Child = root;
        Anim.AttachHoverLift(card, -2);
        return new CardVisual(card, toggle, stateLbl, bottom, t);
    }

    private void ApplyStatusAndRevertButton(DockPanel bottom, TextBlock stateLbl, TweakSnapshot t, bool hasBaseline)
    {
        bottom.Children.Clear();
        stateLbl.Text = t.State == 1 ? $"● {t.OnLabel}" : t.State == 0 ? $"○ {t.OffLabel}" : "◐ Своё / по умолчанию";
        stateLbl.SetResourceReference(TextBlock.ForegroundProperty, t.State == 1 ? "SuccessBrush" : t.State == 0 ? "MutedBrush" : "WarningBrush");
        bottom.Children.Add(stateLbl);

        if (hasBaseline)
        {
            var revertBtn = new Button
            {
                Content = "↺ Откатить",
                Padding = new Thickness(9, 4, 9, 4),
                FontSize = 10.5,
                HorizontalAlignment = HorizontalAlignment.Right,
                ToolTip = "Вернуть исходное значение из файла памяти",
                Style = (Style)FindResource("GhostBtn")
            };
            DockPanel.SetDock(revertBtn, Dock.Right);
            revertBtn.Click += async (_, _) =>
            {
                revertBtn.IsEnabled = false;
                await _state.RevertTweakAsync(t.Id);
            };
            bottom.Children.Add(revertBtn);
        }
    }

    private static Border MakeBadge(string text, string bgKey, string fgKey)
    {
        var b = new Border
        {
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(7, 2.5, 7, 2.5),
            Margin = new Thickness(0, 0, 6, 0)
        };
        b.SetResourceReference(Border.BackgroundProperty, bgKey);
        var tb = new TextBlock { Text = text, FontSize = 9.5, FontWeight = FontWeights.Bold };
        tb.SetResourceReference(TextBlock.ForegroundProperty, fgKey);
        b.Child = tb;
        return b;
    }
}
