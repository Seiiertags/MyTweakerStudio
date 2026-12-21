using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinTweakStudio.Controls;
using WinTweakStudio.Services;
using WinTweakStudio.Themes;

namespace WinTweakStudio.Views;

public partial class AchievementsView : UserControl
{
    private readonly AppState _state;
    private AchievementRarity? _selectedRarity;

    public AchievementsView(AppState state)
    {
        InitializeComponent();
        _state = state;
        _state.Achievements.AchievementsChanged += () =>
        {
            if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
            Dispatcher.BeginInvoke(Refresh);
        };
        Loc.LanguageChanged += () =>
        {
            if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
            Dispatcher.BeginInvoke(Refresh);
        };
        Loaded += (_, _) =>
        {
            _state.Achievements.CheckSteamRunning();
            Refresh();
        };
    }

    private void Refresh()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(Refresh); return; }

        TitleText.Text = Loc.T("Achievements", "Достижения");
        SubTitleText.Text = Loc.T(
            "Unlock Common, Rare, Ultra Rare, Epic, Mythic, Legendary, and Secret rewards.",
            "Открывай обычные, редкие, ультра редкие, эпические, мифические, легендарные и секретные награды.");
        ProgressLabel.Text = Loc.T("Collection progress", "Прогресс коллекции");

        int unlocked = _state.Achievements.UnlockedCount;
        int total = AchievementService.Catalog.Count;
        int pct = total > 0 ? (int)Math.Round(unlocked * 100.0 / total) : 0;
        SummaryCountText.Text = $"{unlocked} / {total}";
        ProgressPctText.Text = $"{pct}%";
        Anim.AnimateProgress(CollectionBar, pct, 260);

        var acc = _state.ActiveAccount;
        SyncHintText.Text = acc != null
            ? Loc.T(
                $"Stored locally ({_state.Achievements.StorePath}) · Ready to sync with account «{acc.Username}».",
                $"Сохраняется локально ({_state.Achievements.StorePath}) · Готово к переносу в аккаунт «{acc.Username}».")
            : Loc.T(
                $"Stored locally ({_state.Achievements.StorePath}) — persists across updates and ready to transfer to your future account.",
                $"Сохраняется локально ({_state.Achievements.StorePath}) — не удаляется после обновлений и готово к переносу на будущий аккаунт.");

        BuildFilters();
        BuildCards();

        ArgHintTitle.Text = Loc.T("Secret Achievements", "Секретные достижения");
        ArgHintDesc.Text = Loc.T(
            "Download the latest .mtp plugin (Protocol 3301) to unlock the separate riddles tab and secret achievements.",
            "Скачайте последний .mtp плагин (Протокол 3301), чтобы открыть отдельную вкладку с вопросами, загадками и секретными достижениями.");
    }

    private void BuildFilters()
    {
        FilterPanel.Children.Clear();
        AddFilterChip(Loc.T("All", "Все"), null, "#8B7CFF");
        foreach (AchievementRarity r in Enum.GetValues<AchievementRarity>())
        {
            AddFilterChip(AchievementService.GetRarityLabel(r), r, AchievementService.GetRarityColorHex(r));
        }
    }

    private void AddFilterChip(string label, AchievementRarity? rarity, string colorHex)
    {
        bool active = _selectedRarity == rarity;
        var col = ThemeManager.ParseColor(colorHex, Colors.MediumPurple);
        var btn = new Button
        {
            Content = label,
            Padding = new Thickness(11, 5, 11, 5),
            Margin = new Thickness(0, 0, 7, 6),
            FontSize = 11.5,
            FontWeight = active ? FontWeights.Bold : FontWeights.Medium,
            Cursor = Cursors.Hand,
            Style = (Style)Application.Current.Resources["GhostBtn"]
        };
        if (active)
        {
            var bg = new SolidColorBrush(Color.FromArgb(46, col.R, col.G, col.B)); bg.Freeze();
            var bd = new SolidColorBrush(Color.FromArgb(180, col.R, col.G, col.B)); bd.Freeze();
            var fg = new SolidColorBrush(col); fg.Freeze();
            btn.Background = bg;
            btn.BorderBrush = bd;
            btn.Foreground = fg;
        }
        btn.Click += (_, _) =>
        {
            _selectedRarity = rarity;
            BuildFilters();
            BuildCards();
        };
        FilterPanel.Children.Add(btn);
    }

    private void BuildCards()
    {
        CardsGrid.Children.Clear();
        var items = _selectedRarity.HasValue
            ? AchievementService.Catalog.Where(a => a.Rarity == _selectedRarity.Value)
            : AchievementService.Catalog;

        foreach (var def in items)
        {
            var entry = _state.Achievements.GetUnlockedEntry(def.Id);
            bool unlocked = entry != null;
            bool maskSecret = def.IsHiddenUntilUnlocked && !unlocked;

            var rarityColor = ThemeManager.ParseColor(AchievementService.GetRarityColorHex(def.Rarity), Colors.MediumPurple);
            var rarityBrush = new SolidColorBrush(rarityColor); rarityBrush.Freeze();
            var raritySoft = new SolidColorBrush(Color.FromArgb(unlocked ? (byte)36 : (byte)18, rarityColor.R, rarityColor.G, rarityColor.B)); raritySoft.Freeze();
            var borderBrush = new SolidColorBrush(Color.FromArgb(unlocked ? (byte)150 : (byte)55, rarityColor.R, rarityColor.G, rarityColor.B)); borderBrush.Freeze();

            var card = new Border
            {
                Style = (Style)Application.Current.Resources["AppCard"],
                Margin = new Thickness(0, 0, 12, 12),
                Padding = new Thickness(14, 13, 14, 13),
                BorderBrush = borderBrush,
                Opacity = unlocked ? 1.0 : 0.72
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Badge image
            var imgBox = new Border
            {
                Width = 68,
                Height = 68,
                CornerRadius = new CornerRadius(14),
                Margin = new Thickness(0, 0, 13, 0),
                Background = raritySoft,
                BorderBrush = borderBrush,
                BorderThickness = new Thickness(1),
                ClipToBounds = true
            };
            if (maskSecret)
            {
                imgBox.Child = new TextBlock
                {
                    Text = "?",
                    FontSize = 30,
                    FontWeight = FontWeights.Bold,
                    FontFamily = ThemeManager.ResolveMonoFont(),
                    Foreground = rarityBrush,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
            }
            else
            {
                try
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.UriSource = new Uri(def.ImageAsset, UriKind.Absolute);
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.DecodePixelWidth = 136;
                    bmp.EndInit();
                    bmp.Freeze();
                    var img = new Image
                    {
                        Source = bmp,
                        Width = 66,
                        Height = 66,
                        Stretch = Stretch.UniformToFill,
                        Opacity = unlocked ? 1.0 : 0.35
                    };
                    RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                    imgBox.Child = img;
                }
                catch
                {
                    imgBox.Child = AppIcons.Create("IconTrophy", 26);
                }
            }
            Grid.SetColumn(imgBox, 0);
            grid.Children.Add(imgBox);

            // Text info
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };

            var topRow = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            var rarityBadge = new Border
            {
                Background = raritySoft,
                BorderBrush = borderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(6, 1.5, 6, 1.5),
                Margin = new Thickness(0, 0, 6, 0)
            };
            rarityBadge.Child = new TextBlock
            {
                Text = AchievementService.GetRarityLabel(def.Rarity).ToUpperInvariant(),
                FontSize = 8.5,
                FontWeight = FontWeights.Bold,
                FontFamily = ThemeManager.ResolveMonoFont(),
                Foreground = rarityBrush
            };
            DockPanel.SetDock(rarityBadge, Dock.Left);
            topRow.Children.Add(rarityBadge);

            var statusTb = new TextBlock
            {
                Text = unlocked ? Loc.T("UNLOCKED", "ОТКРЫТО") : Loc.T("LOCKED", "ЗАКРЫТО"),
                FontSize = 8.5,
                FontWeight = FontWeights.SemiBold,
                FontFamily = ThemeManager.ResolveMonoFont(),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            statusTb.SetResourceReference(TextBlock.ForegroundProperty, unlocked ? "SuccessBrush" : "TextMutedBrush");
            DockPanel.SetDock(statusTb, Dock.Right);
            topRow.Children.Add(statusTb);
            sp.Children.Add(topRow);

            var title = maskSecret
                ? Loc.T("Secret Achievement", "Секретное достижение")
                : (Loc.IsEnglish ? def.TitleEn : def.TitleRu);
            var titleTb = new TextBlock
            {
                Text = title,
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            titleTb.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            sp.Children.Add(titleTb);

            var desc = maskSecret
                ? Loc.T("Solve Protocol 3301 below to reveal this secret.", "Разгадай «Протокол 3301» ниже, чтобы раскрыть секрет.")
                : (!string.IsNullOrWhiteSpace(entry?.DynamicDescription)
                    ? entry.DynamicDescription!
                    : (Loc.IsEnglish ? def.DescriptionEn : def.DescriptionRu));
            var descTb = new TextBlock
            {
                Text = desc,
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 3, 0, 0)
            };
            descTb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            sp.Children.Add(descTb);

            if (unlocked && DateTime.TryParse(entry!.UnlockedAtUtc, out var dt))
            {
                var dateTb = new TextBlock
                {
                    Text = $"{dt.ToLocalTime():dd.MM.yyyy HH:mm} · {(entry.SyncedToAccount ? Loc.T("synced", "синхронизировано") : Loc.T("local", "локально"))}",
                    FontSize = 9.5,
                    FontFamily = ThemeManager.ResolveMonoFont(),
                    Margin = new Thickness(0, 5, 0, 0),
                    Opacity = 0.72
                };
                dateTb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                sp.Children.Add(dateTb);
            }

            Grid.SetColumn(sp, 1);
            grid.Children.Add(sp);
            card.Child = grid;
            Anim.AttachHoverLift(card, -1.5);
            CardsGrid.Children.Add(card);
        }
    }
}
