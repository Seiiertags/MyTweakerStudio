using System.Diagnostics;
using System.IO;
using System.Media;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WinTweakStudio.Controls;
using WinTweakStudio.Models;
using WinTweakStudio.Services;

namespace WinTweakStudio.Views;

public partial class PluginTabView : UserControl
{
    private sealed class PluginQuestionItem
    {
        [JsonPropertyName("id")] public string Id { get; set; } = "";
        [JsonPropertyName("title")] public string Title { get; set; } = "";
        [JsonPropertyName("prompt")] public string Prompt { get; set; } = "";
        [JsonPropertyName("hint")] public string Hint { get; set; } = "";
        [JsonPropertyName("answer_sha256")] public string AnswerSha256 { get; set; } = "";
        [JsonPropertyName("fragment_reveal")] public string FragmentReveal { get; set; } = "";
    }

    private sealed class PluginArchiveFile
    {
        [JsonPropertyName("encoding")] public string Encoding { get; set; } = "utf8";
        [JsonPropertyName("content")] public string Content { get; set; } = "";
    }

    private readonly AppState _state;
    private readonly WorkshopMod _mod;
    private readonly string _extractDir;
    private SoundPlayer? _player;

    public PluginTabView(AppState state, WorkshopMod mod)
    {
        InitializeComponent();
        _state = state;
        _mod = mod;
        var safeId = new string(mod.Id.Select(c => char.IsLetterOrDigit(c) || c is '.' or '_' or '-' ? c : '_').ToArray());
        _extractDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MyTweakerStudio",
            "plugins",
            string.IsNullOrWhiteSpace(safeId) ? "plugin_tab" : safeId);

        BindMod();
        Unloaded += (_, _) => StopAudio();
    }

    private string Setting(string key, string fallback = "") =>
        _mod.SettingsValues != null && _mod.SettingsValues.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val)
            ? val
            : fallback;

    private void BindMod()
    {
        PluginTitleText.Text = Setting("tab_title", _mod.Name);
        PluginBadgeText.Text = Setting("tab_badge", ".MTP TAB").ToUpperInvariant();
        PluginMetaText.Text = $"v{_mod.Version} · {(string.IsNullOrWhiteSpace(_mod.Author) ? _mod.AuthorName : _mod.Author)}";
        PluginDescText.Text = Setting("tab_subtitle", _mod.Description);

        if (!string.IsNullOrWhiteSpace(_mod.Readme))
        {
            ReadmeText.Text = _mod.Readme;
            ReadmeCard.Visibility = Visibility.Visible;
        }

        // Archive / audio controls
        if (!string.IsNullOrWhiteSpace(Setting("archive_files_json")))
        {
            ArchiveCard.Visibility = Visibility.Visible;
            AppIcons.SetButtonContent(ExtractBtn, "IconFolder", Loc.T("Open Plugin Archive", "Открыть архив плагина"), 13, 6);
            var audioFile = Setting("audio_file");
            if (!string.IsNullOrWhiteSpace(audioFile))
            {
                PlayAudioBtn.Visibility = Visibility.Visible;
                StopAudioBtn.Visibility = Visibility.Visible;
                AppIcons.SetButtonContent(PlayAudioBtn, "IconPlay", Loc.T($"Play {audioFile}", $"Проиграть {audioFile}"), 13, 6);
                AppIcons.SetButtonContent(StopAudioBtn, "IconStop", Loc.T("Stop", "Стоп"), 12, 5);
            }
        }

        // Interactive questions / riddles
        QuestionsPanel.Children.Clear();
        var qJson = Setting("questions_json");
        if (!string.IsNullOrWhiteSpace(qJson))
        {
            try
            {
                var questions = JsonSerializer.Deserialize<List<PluginQuestionItem>>(qJson) ?? [];
                foreach (var q in questions)
                    QuestionsPanel.Children.Add(BuildQuestionCard(q));
            }
            catch { }
        }

        // Final key box
        if (!string.IsNullOrWhiteSpace(Setting("final_key_sha256")) || !string.IsNullOrWhiteSpace(Setting("dirty_key_sha256")))
        {
            FinalKeyCard.Visibility = Visibility.Visible;
            FinalKeyTitle.Text = Setting("final_key_title", Loc.T("Final Key", "Финальный ключ"));
            FinalKeyHint.Text = Setting("final_key_hint", Loc.T("Combine all fragments with dashes (XXXX-XXXX-XXXX-XXXX).", "Собери все части ключа через дефис (XXXX-XXXX-XXXX-XXXX)."));
        }
    }

    private Border BuildQuestionCard(PluginQuestionItem q)
    {
        var card = new Border
        {
            Style = (Style)Application.Current.Resources["AppCard"],
            Margin = new Thickness(0, 0, 0, 10),
            Padding = new Thickness(16, 13, 16, 13)
        };

        var sp = new StackPanel();
        var title = new TextBlock
        {
            Text = q.Title,
            FontSize = 13.5,
            FontWeight = FontWeights.Bold
        };
        title.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        sp.Children.Add(title);

        var prompt = new TextBlock
        {
            Text = q.Prompt,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 8)
        };
        prompt.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        sp.Children.Add(prompt);

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var input = new TextBox
        {
            FontFamily = ThemeManagerFont(),
            FontSize = 12,
            Margin = new Thickness(0, 0, 8, 0)
        };
        Grid.SetColumn(input, 0);
        row.Children.Add(input);

        var checkBtn = new Button
        {
            Style = (Style)Application.Current.Resources["GhostBtn"],
            Content = Loc.T("Check", "Проверить"),
            Padding = new Thickness(12, 6, 12, 6),
            FontSize = 11.5,
            Margin = new Thickness(0, 0, 6, 0)
        };
        Grid.SetColumn(checkBtn, 1);
        row.Children.Add(checkBtn);

        var hintBtn = new Button
        {
            Style = (Style)Application.Current.Resources["GhostBtn"],
            Content = Loc.T("Hint", "Подсказка"),
            Padding = new Thickness(10, 6, 10, 6),
            FontSize = 11.5
        };
        Grid.SetColumn(hintBtn, 2);
        row.Children.Add(hintBtn);
        sp.Children.Add(row);

        var status = new TextBlock
        {
            Text = "",
            FontSize = 11,
            FontFamily = ThemeManagerFont(),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0)
        };
        status.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        sp.Children.Add(status);

        void DoCheck()
        {
            var norm = (input.Text ?? "").Trim().ToUpperInvariant().Replace(" ", "");
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(norm)));
            if (string.Equals(hash, q.AnswerSha256, StringComparison.OrdinalIgnoreCase))
            {
                status.Text = string.IsNullOrWhiteSpace(q.FragmentReveal)
                    ? Loc.T("✓ Correct!", "✓ Верно!")
                    : $"✓ {q.FragmentReveal}";
                status.SetResourceReference(TextBlock.ForegroundProperty, "SuccessBrush");
            }
            else
            {
                status.Text = Loc.T("✗ Incorrect answer. Try again.", "✗ Неверно. Попробуй ещё раз.");
                status.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
            }
        }

        checkBtn.Click += (_, _) => DoCheck();
        input.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; DoCheck(); } };
        hintBtn.Click += (_, _) =>
        {
            status.Text = string.IsNullOrWhiteSpace(q.Hint)
                ? Loc.T("Look closely at the archive files.", "Внимательно проверь файлы в архиве.")
                : q.Hint;
            status.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");
        };

        card.Child = sp;
        return card;
    }

    private static System.Windows.Media.FontFamily ThemeManagerFont() =>
        Themes.ThemeManager.ResolveMonoFont();

    private void ExtractArchiveFiles()
    {
        var raw = Setting("archive_files_json");
        if (string.IsNullOrWhiteSpace(raw)) return;
        var map = JsonSerializer.Deserialize<Dictionary<string, PluginArchiveFile>>(raw);
        if (map == null) return;

        Directory.CreateDirectory(_extractDir);
        var finalHtml = Setting("final_html_file", "truth.html");
        var dirtyHtml = Setting("dirty_html_file", "dirty.html");
        foreach (var (relPath, item) in map)
        {
            var normalized = relPath.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
            // Don't spoil truth.html / dirty.html in the root of the archive before solving!
            if (string.Equals(normalized, finalHtml, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, dirtyHtml, StringComparison.OrdinalIgnoreCase))
                continue;
            var full = Path.GetFullPath(Path.Combine(_extractDir, normalized));
            // Block path traversal outside plugin folder!
            if (!full.StartsWith(Path.GetFullPath(_extractDir) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                continue;
            var dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
            if (string.Equals(item.Encoding, "base64", StringComparison.OrdinalIgnoreCase))
                File.WriteAllBytes(full, Convert.FromBase64String(item.Content));
            else
                File.WriteAllText(full, item.Content, Encoding.UTF8);
        }
    }

    private void OnExtractArchiveClick(object sender, RoutedEventArgs e)
    {
        try
        {
            ExtractArchiveFiles();
            ArchiveStatusText.Text = Loc.T($"Extracted to: {_extractDir}", $"Архив распакован в: {_extractDir}");
            ArchiveStatusText.SetResourceReference(TextBlock.ForegroundProperty, "SuccessBrush");
            Process.Start(new ProcessStartInfo("explorer.exe", _extractDir) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ArchiveStatusText.Text = ex.Message;
            ArchiveStatusText.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
        }
    }

    private void OnPlayAudioClick(object sender, RoutedEventArgs e)
    {
        try
        {
            ExtractArchiveFiles();
            var audioFile = Setting("audio_file");
            var path = Path.Combine(_extractDir, audioFile);
            if (!File.Exists(path)) return;
            StopAudio();
            _player = new SoundPlayer(path);
            _player.Load();
            _player.Play();
            ArchiveStatusText.Text = Loc.T($"Playing {audioFile}...", $"Воспроизводится {audioFile}...");
            ArchiveStatusText.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");
        }
        catch (Exception ex)
        {
            ArchiveStatusText.Text = ex.Message;
        }
    }

    private void OnStopAudioClick(object sender, RoutedEventArgs e) => StopAudio();

    private void StopAudio()
    {
        try { _player?.Stop(); _player?.Dispose(); _player = null; } catch { }
    }

    private void OnFinalKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            VerifyFinalKey();
        }
    }

    private void OnSubmitFinalKeyClick(object sender, RoutedEventArgs e) => VerifyFinalKey();

    private void VerifyFinalKey()
    {
        var norm = (FinalKeyInput.Text ?? "").Trim().ToUpperInvariant().Replace(" ", "");
        if (string.IsNullOrEmpty(norm))
        {
            FinalKeyStatusText.Text = Loc.T("Enter the key first.", "Сначала введи ключ.");
            FinalKeyStatusText.SetResourceReference(TextBlock.ForegroundProperty, "WarningBrush");
            return;
        }

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(norm)));
        var cleanHash = Setting("final_key_sha256");
        var dirtyHash = Setting("dirty_key_sha256");

        if (!string.IsNullOrWhiteSpace(dirtyHash) && string.Equals(hash, dirtyHash, StringComparison.OrdinalIgnoreCase))
        {
            var achId = Setting("dirty_achievement_id", "shortcut_dirty_path");
            _state.Achievements.TryUnlock(achId);
            OpenPluginHtml(Setting("dirty_html_file", "dirty.html"));
            var msg = Loc.T("Dirty shortcut detected! Opening video & unlocking «Dirty Shortcut».",
                "Пойман на обходном пути! Открываю видео и выдаю достижение «Обходной путь»!");
            FinalKeyStatusText.Text = msg;
            FinalKeyStatusText.SetResourceReference(TextBlock.ForegroundProperty, "WarningBrush");
            _state.Notify(msg, false);
            return;
        }

        if (!string.IsNullOrWhiteSpace(cleanHash) && string.Equals(hash, cleanHash, StringComparison.OrdinalIgnoreCase))
        {
            var achId = Setting("final_achievement_id", "arg_mtp_secret");
            _state.Achievements.TryUnlock(achId);
            OpenPluginHtml(Setting("final_html_file", "truth.html"));
            var msg = Loc.T("Access granted! Opening truth.html and unlocking secret achievement.",
                "Доступ разрешён! Открываю truth.html и выдаю секретное достижение «ты скачал крутой arg .mtp»!");
            FinalKeyStatusText.Text = msg;
            FinalKeyStatusText.SetResourceReference(TextBlock.ForegroundProperty, "SuccessBrush");
            _state.Notify(msg, false);
            return;
        }

        FinalKeyStatusText.Text = Loc.T("Signal rejected. Check your answers and archive files.",
            "Ключ не подходит. Перепроверь ответы и файлы архива.");
        FinalKeyStatusText.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
    }

    private void OpenPluginHtml(string fileName)
    {
        try
        {
            var raw = Setting("archive_files_json");
            if (!string.IsNullOrWhiteSpace(raw))
            {
                var map = JsonSerializer.Deserialize<Dictionary<string, PluginArchiveFile>>(raw);
                if (map != null && map.TryGetValue(fileName, out var item))
                {
                    Directory.CreateDirectory(_extractDir);
                    var target = Path.Combine(_extractDir, fileName);
                    if (string.Equals(item.Encoding, "base64", StringComparison.OrdinalIgnoreCase))
                        File.WriteAllBytes(target, Convert.FromBase64String(item.Content));
                    else
                        File.WriteAllText(target, item.Content, Encoding.UTF8);
                    Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
                    return;
                }
            }

            var html = fileName.Contains("dirty", StringComparison.OrdinalIgnoreCase)
                ? _state.Achievements.EnsureAndGetDirtyHtmlPath()
                : _state.Achievements.EnsureAndGetTruthHtmlPath();
            if (File.Exists(html))
                Process.Start(new ProcessStartInfo(html) { UseShellExecute = true });
        }
        catch { }
    }

    private async void OnDisableTabClick(object sender, RoutedEventArgs e)
    {
        await Task.Run(() => CoreBridge.ToggleMod(_state.MemoryPath, _mod.Id, false));
        await _state.ReloadAsync();
        _state.Navigate("home");
        _state.Notify(Loc.T("Plugin tab hidden. Re-enable it in Workshop.", "Вкладка плагина скрыта. Включить обратно можно в Мастерской."));
    }
}
