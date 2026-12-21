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
    private List<TweakSnapshot> _filteredItems = [];
    private int _renderedCount;
    private int _renderGeneration;
    private bool _isLoadingBatch;
    private bool _loadMoreQueued;
    private double _currentCardWidth = 440;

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
        ("Custom", "Пользовательские")
    ];

    public TweaksView(AppState state)
    {
        InitializeComponent();
        _state = state;
        _state.StateUpdated += () => RenderFull(animate: false, resetScroll: false);
        _state.SingleTweakUpdated += UpdateSingleCardInPlace;
        Loc.LanguageChanged += () => RenderFull(animate: false, resetScroll: false);
        Unloaded += (_, _) =>
        {
            _searchDebounce?.Cancel();
            _renderGeneration++;
            _loadMoreQueued = false;
        };
        Loaded += (_, _) => RenderFull(animate: true, resetScroll: true);
    }

    public void SelectCategory(string category)
    {
        _selectedCategory = category;
        if (IsLoaded) RenderFull(animate: true, resetScroll: true);
    }

    private void OnFilterChanged(object sender, RoutedEventArgs e) => RenderFull(animate: true, resetScroll: true);
    private async void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        if (SearchPlaceholder != null)
            SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        _searchDebounce?.Cancel();
        var cts = _searchDebounce = new CancellationTokenSource();
        try
        {
            await Task.Delay(140, cts.Token);
            RenderCardsOnly(animate: true, resetScroll: true);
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
            double cardWidth = isList ? avail - 8 : (avail > 860 ? Math.Floor((avail - 28) / 2.0) : avail - 8);
            _currentCardWidth = cardWidth;
            foreach (var v in _cardMap.Values)
            {
                v.Card.Width = cardWidth;
            }
        }
        if (IsLoaded && _renderedCount < _filteredItems.Count)
        {
            ScheduleLoadMoreIfNeeded(animate: true);
        }
    }

    private void OnCardsScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (!IsLoaded || _isLoadingBatch || _renderedCount >= _filteredItems.Count) return;
        if (e.VerticalChange <= 0 && e.ViewportHeightChange <= 0) return;

        double remaining = CardsScroll.ScrollableHeight - CardsScroll.VerticalOffset;
        if (remaining <= 260 || CardsScroll.ScrollableHeight <= 1)
        {
            LoadNextBatch(GetScrollBatchSize(), animate: true);
        }
    }

    private void RenderFull(bool animate = true, bool resetScroll = true)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(() => RenderFull(animate, resetScroll)); return; }
        if (!IsLoaded) return;
        TitleText.Text = Loc.T("tweaks_title");
        OnlyActiveCheck.Content = Loc.T("only_active");
        AppIcons.SetCheckContent(OnlyFavCheck, "IconStar", Loc.T("only_fav"), 13, 6);
        SearchBox.ToolTip = Loc.T("search_hint");
        if (SearchPlaceholder != null)
        {
            SearchPlaceholder.Text = Loc.T("Search tweaks or registry...", "Поиск твика или параметра...");
            SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        }
        System.Windows.Automation.AutomationProperties.SetName(SearchBox, Loc.T("search_hint"));
        BuildCategoryBar();
        RenderCardsOnly(animate: animate, resetScroll: resetScroll);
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
                FontSize = 12,
                FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                BorderThickness = new Thickness(1),
                Style = (Style)FindResource("GhostBtn")
            };
            string pillText = $"{label}  ({count})";
            if (key == "Custom")
                AppIcons.SetButtonContent(btn, "IconStar", pillText, 12.5, 6);
            else
                btn.Content = pillText;
            if (active)
            {
                btn.SetResourceReference(BackgroundProperty, "AccentSoftBrush");
                btn.SetResourceReference(ForegroundProperty, "AccentBrush");
                btn.SetResourceReference(BorderBrushProperty, "AccentBorderBrush");
            }
            else
            {
                btn.SetResourceReference(BackgroundProperty, "BtnBgBrush");
                btn.SetResourceReference(ForegroundProperty, "TextBrush");
                btn.SetResourceReference(BorderBrushProperty, "BtnBorderBrush");
            }
            btn.Click += (_, _) =>
            {
                _selectedCategory = key;
                BuildCategoryBar();
                RenderCardsOnly(animate: true, resetScroll: true);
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

    private void RenderCardsOnly(bool animate, bool resetScroll = false)
    {
        int prevRendered = _renderedCount;
        int gen = ++_renderGeneration;
        _loadMoreQueued = false;
        CardsPanel.Children.Clear();
        _cardMap.Clear();
        _filteredItems = [];
        _renderedCount = 0;

        if (resetScroll)
        {
            CardsScroll?.ScrollToTop();
        }

        var q = SearchBox.Text.Trim();
        bool onlyActive = OnlyActiveCheck.IsChecked == true;
        bool onlyFav = OnlyFavCheck.IsChecked == true;
        var favs = _state.Payload.Memory.Favorites;
        bool isList = _state.Payload.Memory.Customization.CardLayout == "list";

        var all = UnifiedTweaks().ToList();
        _filteredItems = all
            .Where(t => _selectedCategory == "All" ||
                        (_selectedCategory == "Custom" ? t.IsCustom : t.Category == _selectedCategory))
            .Where(t => !onlyActive || t.State == 1)
            .Where(t => !onlyFav || favs.Contains(t.Id))
            .Where(t => string.IsNullOrEmpty(q) ||
                         t.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                         t.Id.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                         t.Description.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                         t.RegistryPath.Contains(q, StringComparison.OrdinalIgnoreCase))
            .ToList();

        SubTitleText.Text = Loc.IsEnglish
            ? $"Available for your OS: {all.Count} · Found: {_filteredItems.Count}"
            : $"Доступно для вашей системы: {all.Count} · Найдено: {_filteredItems.Count}";

        double avail = Math.Max(420, _lastWidth - 28);
        _currentCardWidth = isList ? avail - 8 : (avail > 860 ? Math.Floor((avail - 28) / 2.0) : avail - 8);

        if (_filteredItems.Count == 0)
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
            UpdateLoadMoreHint();
            return;
        }

        int initialCount = GetInitialBatchSize(isList, avail);
        int targetCount = resetScroll ? initialCount : Math.Max(initialCount, prevRendered);
        LoadNextBatch(targetCount, animate);

        // After initial layout pass, fill any remaining vertical viewport space automatically
        ScheduleLoadMoreIfNeeded(animate, gen);
    }

    private int GetInitialBatchSize(bool isList, double avail)
    {
        double viewportH = CardsScroll?.ViewportHeight > 1 ? CardsScroll.ViewportHeight : 640;
        bool compact = _state.Payload.Memory.Customization.Density == "compact";
        double rowHeight = compact ? 128 : 152;
        int cols = isList || avail <= 860 ? 1 : 2;
        int rows = Math.Max(3, (int)Math.Ceiling(viewportH / rowHeight) + 1);
        return cols * rows;
    }

    private int GetScrollBatchSize()
    {
        bool isList = _state.Payload.Memory.Customization.CardLayout == "list";
        double avail = Math.Max(420, _lastWidth - 28);
        return isList || avail <= 860 ? 6 : 8;
    }

    private void LoadNextBatch(int count, bool animate)
    {
        if (_isLoadingBatch || _renderedCount >= _filteredItems.Count || count <= 0) return;

        _isLoadingBatch = true;
        try
        {
            var favs = _state.Payload.Memory.Favorites;
            var baselines = _state.Payload.Memory.Baselines;
            int end = Math.Min(_filteredItems.Count, _renderedCount + count);
            int localIdx = 0;

            for (int i = _renderedCount; i < end; i++)
            {
                var t = _filteredItems[i];
                var visual = BuildTweakCard(t, _currentCardWidth, favs.Contains(t.Id), baselines.ContainsKey(t.Id));
                if (animate)
                {
                    Anim.FadeSlideIn(visual.Card, 12, Math.Min(localIdx * 28, 180), fromScale: 0.985);
                }
                localIdx++;
                _cardMap[t.Id] = visual;
                CardsPanel.Children.Add(visual.Card);
            }

            _renderedCount = end;
            UpdateLoadMoreHint();
        }
        finally
        {
            _isLoadingBatch = false;
        }
    }

    private void ScheduleLoadMoreIfNeeded(bool animate, int? expectedGen = null)
    {
        int gen = expectedGen ?? _renderGeneration;
        if (_loadMoreQueued || _renderedCount >= _filteredItems.Count) return;

        _loadMoreQueued = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
        {
            _loadMoreQueued = false;
            if (!IsLoaded || gen != _renderGeneration || _renderedCount >= _filteredItems.Count) return;
            if (CardsScroll == null) return;

            double remaining = CardsScroll.ScrollableHeight - CardsScroll.VerticalOffset;
            if (CardsScroll.ScrollableHeight <= 1 || remaining <= 220)
            {
                LoadNextBatch(GetScrollBatchSize(), animate);
                if (_renderedCount < _filteredItems.Count && CardsScroll.ScrollableHeight <= 1)
                {
                    ScheduleLoadMoreIfNeeded(animate, gen);
                }
            }
        }));
    }

    private void UpdateLoadMoreHint()
    {
        if (LoadMoreHint == null) return;
        if (_renderedCount < _filteredItems.Count)
        {
            LoadMoreHint.Text = Loc.IsEnglish
                ? $"Loaded {_renderedCount} of {_filteredItems.Count} — scroll down to load more"
                : $"Загружено {_renderedCount} из {_filteredItems.Count} — листайте ниже для продолжения";
            LoadMoreHint.Visibility = Visibility.Visible;
        }
        else
        {
            LoadMoreHint.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdateSingleCardInPlace(string tweakId, int newState)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(() => UpdateSingleCardInPlace(tweakId, newState)); return; }
        if (OnlyActiveCheck.IsChecked == true && newState != 1)
        {
            RenderCardsOnly(animate: false, resetScroll: false);
            return;
        }

        var queuedItem = _filteredItems.FirstOrDefault(x => x.Id == tweakId);
        if (queuedItem != null) queuedItem.State = newState;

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
            ToolTip = string.IsNullOrWhiteSpace(t.RegistryPath) ? t.Id : Loc.T($"Key: {t.RegistryPath}", $"Ключ: {t.RegistryPath}")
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
            badges.Children.Add(MakeBadge(Loc.IsEnglish ? $"MY · {t.AuthorName}" : $"МОЙ · {t.AuthorName}", "WarningSoftBrush", "WarningBrush"));
        }
        else
        {
            var (riskText, riskBg, riskFg) = t.Risk switch
            {
                "Advanced" or "High" => (Loc.T("risk_advanced"), "DangerSoftBrush", "DangerBrush"),
                "Moderate" => (Loc.T("risk_moderate"), "WarningSoftBrush", "WarningBrush"),
                _ => (Loc.T("risk_safe"), "SuccessSoftBrush", "SuccessBrush")
            };
            badges.Children.Add(MakeBadge(riskText, riskBg, riskFg));
        }

        if (t.RequiresReboot) badges.Children.Add(MakeBadge(Loc.T("reboot_badge"), "WarningSoftBrush", "WarningBrush"));
        if (t.RestartExplorer) badges.Children.Add(MakeBadge("EXPLORER", "PanelBrush", "MutedBrush"));

        var rightControls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(rightControls, Dock.Right);

        var favBtn = new Button
        {
            Width = 28,
            Height = 26,
            Padding = new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand,
            Margin = new Thickness(0, 0, 8, 0),
            Tag = isFav,
            FocusVisualStyle = null,
            ToolTip = Loc.T("fav_tooltip"),
            Template = BuildIconButtonTemplate()
        };
        System.Windows.Automation.AutomationProperties.SetName(favBtn, Loc.T("fav_tooltip"));
        UpdateFavoriteButtonVisual(favBtn, isFav);
        Anim.SetButtonMotion(favBtn, "icon");
        favBtn.Click += async (_, _) =>
        {
            if (!favBtn.IsEnabled) return;
            favBtn.IsEnabled = false;
            try
            {
                bool nowFav = !Equals(favBtn.Tag, true);
                var res = await Task.Run(() => CoreBridge.ToggleFavorite(_state.MemoryPath, t.Id));
                if (!res.Ok) { _state.Notify(res.Message, true); return; }
                var list = _state.Payload.Memory.Favorites;
                if (nowFav)
                {
                    if (!list.Contains(t.Id)) list.Add(t.Id);
                }
                else
                {
                    list.Remove(t.Id);
                }
                favBtn.Tag = nowFav;
                UpdateFavoriteButtonVisual(favBtn, nowFav);
                if (OnlyFavCheck.IsChecked == true && !nowFav)
                {
                    RenderCardsOnly(animate: false);
                }
            }
            catch (Exception ex) { _state.Notify(ex.Message, true); }
            finally { favBtn.IsEnabled = true; }
        };

        var toggle = new AnimatedToggleSwitch { IsChecked = t.State == 1 };
        System.Windows.Automation.AutomationProperties.SetName(toggle, t.Name);
        toggle.Click += async (_, _) =>
        {
            if (!toggle.IsEnabled) return;
            toggle.IsEnabled = false;
            try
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
                await _state.ApplyTweakAsync(t.Id, target);
            }
            catch (Exception ex)
            {
                toggle.IsChecked = t.State == 1;
                _state.Notify(ex.Message, true);
            }
            finally { toggle.IsEnabled = true; }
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
        var statusRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var dot = new System.Windows.Shapes.Ellipse
        {
            Width = 7.5,
            Height = 7.5,
            StrokeThickness = 1.5,
            Margin = new Thickness(0, 0, 7, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        string brushKey = t.State == 1 ? "SuccessBrush" : t.State == 0 ? "MutedBrush" : "WarningBrush";
        dot.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, brushKey);
        if (t.State == 1)
            dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, brushKey);
        else if (t.State == 0)
            dot.Fill = Brushes.Transparent;
        else
            dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "WarningSoftBrush");

        stateLbl.Text = t.State == 1 ? t.OnLabel : t.State == 0 ? t.OffLabel : Loc.T("state_custom");
        stateLbl.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
        statusRow.Children.Add(dot);
        statusRow.Children.Add(stateLbl);
        bottom.Children.Add(statusRow);

        if (hasBaseline)
        {
            var revertBtn = new Button
            {
                Padding = new Thickness(9, 4, 9, 4),
                FontSize = 10.5,
                HorizontalAlignment = HorizontalAlignment.Right,
                ToolTip = Loc.T("Restore the original value from memory", "Вернуть исходное значение из файла памяти"),
                Style = (Style)FindResource("GhostBtn")
            };
            AppIcons.SetButtonContent(revertBtn, "IconRevert", Loc.T("revert_btn"), 11.5, 5);
            DockPanel.SetDock(revertBtn, Dock.Right);
            revertBtn.Click += async (_, _) =>
            {
                revertBtn.IsEnabled = false;
                try { await _state.RevertTweakAsync(t.Id); }
                catch (Exception ex) { _state.Notify(ex.Message, true); }
                finally { revertBtn.IsEnabled = true; }
            };
            bottom.Children.Add(revertBtn);
        }
    }

    private static void UpdateFavoriteButtonVisual(Button favBtn, bool isFav)
    {
        favBtn.Content = AppIcons.Create("IconStar", 14, isFav ? "WarningBrush" : "MutedBrush", 1.65, filled: isFav);
    }

    private static ControlTemplate BuildIconButtonTemplate()
    {
        var template = new ControlTemplate(typeof(Button));
        var bd = new FrameworkElementFactory(typeof(Border), "bd");
        bd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        bd.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
        bd.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));

        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        cp.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        bd.AppendChild(cp);
        template.VisualTree = bd;

        var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("CardHoverBrush"), "bd"));
        hover.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("BorderBrushKey"), "bd"));
        template.Triggers.Add(hover);

        var focus = new Trigger { Property = IsKeyboardFocusedProperty, Value = true };
        focus.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("AccentBorderBrush"), "bd"));
        template.Triggers.Add(focus);

        var disabled = new Trigger { Property = IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(OpacityProperty, 0.45, "bd"));
        template.Triggers.Add(disabled);

        return template;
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
