using System.Diagnostics;
using System.IO;
using System.Media;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WinTweakStudio.Services;

public enum AchievementRarity
{
    Common,
    Rare,
    UltraRare,
    Epic,
    Mythic,
    Legendary,
    Secret
}

public sealed record AchievementDefinition(
    string Id,
    string TitleRu,
    string TitleEn,
    string DescriptionRu,
    string DescriptionEn,
    AchievementRarity Rarity,
    string ImageAsset,
    bool IsHiddenUntilUnlocked = false);

public sealed class UnlockedAchievementEntry
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("unlocked_at_utc")] public string UnlockedAtUtc { get; set; } = "";
    [JsonPropertyName("dynamic_description")] public string? DynamicDescription { get; set; }
    [JsonPropertyName("synced_to_account")] public bool SyncedToAccount { get; set; }
}

public sealed class AchievementProgress
{
    [JsonPropertyName("themes_changed")] public int ThemesChanged { get; set; }
    [JsonPropertyName("ram_trims")] public int RamTrims { get; set; }
    [JsonPropertyName("tweaks_applied")] public int TweaksApplied { get; set; }
    [JsonPropertyName("arg_archive_opened")] public bool ArgArchiveOpened { get; set; }
    [JsonPropertyName("arg_solved")] public bool ArgSolved { get; set; }
}

public sealed class AchievementStoreFile
{
    [JsonPropertyName("schema_version")] public int SchemaVersion { get; set; } = 1;
    [JsonPropertyName("local_profile_id")] public string LocalProfileId { get; set; } = Guid.NewGuid().ToString("N");
    [JsonPropertyName("account_id")] public string? AccountId { get; set; }
    [JsonPropertyName("account_username")] public string? AccountUsername { get; set; }
    [JsonPropertyName("sync_pending")] public bool SyncPending { get; set; } = true;
    [JsonPropertyName("updated_at_utc")] public string UpdatedAtUtc { get; set; } = DateTime.UtcNow.ToString("O");
    [JsonPropertyName("progress")] public AchievementProgress Progress { get; set; } = new();
    [JsonPropertyName("unlocked")] public List<UnlockedAchievementEntry> Unlocked { get; set; } = [];
}

public sealed class AchievementService
{
    // SHA-256 of normalized uppercase keys
    private const string ArgKeySha256Hex = "D198544901A8A2230607B5BB810E6A9C2546567292D05173E4195FF3E136BB71";
    private const string ArgDirtyKeySha256Hex = "62CB297AABC2E2DDB1F1012F6A8476CEB2D6D6A6C00FDFD93D7EFDA3AD859786";

    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    private readonly object _lock = new();
    private SoundPlayer? _player;

    public string StorePath { get; }
    public string ArgDirectory { get; }
    public AchievementStoreFile Store { get; private set; } = new();

    public event Action<AchievementDefinition, string>? AchievementUnlocked;
    public event Action? AchievementsChanged;

    public static string DefaultStorePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyTweakerStudio", "achievements.json");

    public static string DefaultArgDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyTweakerStudio", "signal_archive");

    public static readonly IReadOnlyList<AchievementDefinition> Catalog =
    [
        new("first_meeting",
            "Первое знакомство", "First Meeting",
            "Здарова уеба с крутыми характеристиками ПК!", "Hey there, nice PC specs!",
            AchievementRarity.Common,
            "pack://application:,,,/Assets/Achievements/first_meeting.png"),
        new("steam_kz_tenge",
            "Казахский тенге", "Kazakh Tenge",
            "Казахский тенге капнул тебе на баланс.", "Kazakh tenge dropped into your Steam wallet.",
            AchievementRarity.Rare,
            "pack://application:,,,/Assets/Achievements/steam_kz_tenge.png"),
        new("ram_cleaner",
            "Пылесос оперативки", "RAM Vacuum",
            "Выжал лишние мегабайты из ОЗУ. Браузер в лёгком шоке.", "Squeezed stray megabytes out of RAM. Your browser is stunned.",
            AchievementRarity.Common,
            "pack://application:,,,/Assets/Achievements/ram_cleaner.png"),
        new("first_tweak",
            "Юный твикер", "Young Tweaker",
            "Первый переключатель щёлкнул — Windows уже чуть послушнее.", "First toggle flipped — Windows is already a bit calmer.",
            AchievementRarity.Common,
            "pack://application:,,,/Assets/Achievements/first_tweak.png"),
        new("style_master",
            "Архитектор стиля", "Style Architect",
            "Даже иконка в трее переоделась под твою новую тему.", "Even the tray icon dressed up for your new theme.",
            AchievementRarity.Rare,
            "pack://application:,,,/Assets/Achievements/style_master.png"),
        new("rollback_guardian",
            "Хранитель откатов", "Rollback Guardian",
            "Пять снимков в memory.mts — можно смело крутить гайки.", "Five snapshots saved in memory.mts — tune fearlessly.",
            AchievementRarity.Epic,
            "pack://application:,,,/Assets/Achievements/rollback_guardian.png"),
        new("night_owl",
            "Ночной оптимизатор", "Night Owl Optimizer",
            "В 3 часа ночи нормальные люди спят, а ты твикаешь реестр.", "Normal people sleep at 3 AM; you tune the registry.",
            AchievementRarity.UltraRare,
            "pack://application:,,,/Assets/Achievements/night_owl.png"),
        new("workshop_explorer",
            "Мастер на все руки", "Workshop Explorer",
            "Моды, плагины и кастомные твики — ты уже почти разработчик.", "Mods, plugins, and custom tweaks — practically a dev now.",
            AchievementRarity.Mythic,
            "pack://application:,,,/Assets/Achievements/workshop_explorer.png"),
        new("legend_of_tweaks",
            "Повелитель ядра", "Core Overlord",
            "Десяток твиков под полным контролем. Windows шепчет спасибо.", "Ten tweaks under control. Windows whispers thank you.",
            AchievementRarity.Legendary,
            "pack://application:,,,/Assets/Achievements/legend_of_tweaks.png"),
        new("arg_mtp_secret",
            "ты скачал крутой arg .mtp", "you downloaded a cool arg .mtp",
            "Ты прошёл след Цикады сквозь звуки и файлы — и получил легендарный рикролл.", "You followed Cicada's trail through sound and files — and earned the Rickroll.",
            AchievementRarity.Secret,
            "pack://application:,,,/Assets/Achievements/arg_mtp_secret.png",
            IsHiddenUntilUnlocked: true),
        new("shortcut_dirty_path",
            "Обходной путь", "Dirty Shortcut",
            "Нашёл папку «не читать» и схитрил с ключом. Получай баттл!", "Found the 'do not read' folder and took the shortcut key.",
            AchievementRarity.Secret,
            "pack://application:,,,/Assets/Achievements/arg_mtp_secret.png",
            IsHiddenUntilUnlocked: true)
    ];

    public AchievementService(string? storePath = null, string? argDirectory = null)
    {
        StorePath = string.IsNullOrWhiteSpace(storePath) ? DefaultStorePath : storePath;
        ArgDirectory = string.IsNullOrWhiteSpace(argDirectory) ? DefaultArgDirectory : argDirectory;
        Load();
    }

    public static string GetRarityLabel(AchievementRarity r) => r switch
    {
        AchievementRarity.Common => Loc.T("Common", "Обычное"),
        AchievementRarity.Rare => Loc.T("Rare", "Редкое"),
        AchievementRarity.UltraRare => Loc.T("Ultra Rare", "Ультра редкое"),
        AchievementRarity.Epic => Loc.T("Epic", "Эпическое"),
        AchievementRarity.Mythic => Loc.T("Mythic", "Мифическое"),
        AchievementRarity.Legendary => Loc.T("Legendary", "Легендарное"),
        AchievementRarity.Secret => Loc.T("Secret", "Секретное"),
        _ => r.ToString()
    };

    public static string GetRarityColorHex(AchievementRarity r) => r switch
    {
        AchievementRarity.Common => "#94A3B8",
        AchievementRarity.Rare => "#38BDF8",
        AchievementRarity.UltraRare => "#2DD4BF",
        AchievementRarity.Epic => "#C084FC",
        AchievementRarity.Mythic => "#FB7185",
        AchievementRarity.Legendary => "#FBBF24",
        AchievementRarity.Secret => "#34D399",
        _ => "#94A3B8"
    };

    public void Load()
    {
        lock (_lock)
        {
            try
            {
                if (File.Exists(StorePath))
                {
                    var json = File.ReadAllText(StorePath, Encoding.UTF8);
                    var loaded = JsonSerializer.Deserialize<AchievementStoreFile>(json);
                    if (loaded != null)
                    {
                        loaded.Progress ??= new AchievementProgress();
                        loaded.Unlocked ??= [];
                        if (string.IsNullOrWhiteSpace(loaded.LocalProfileId))
                            loaded.LocalProfileId = Guid.NewGuid().ToString("N");
                        Store = loaded;
                        return;
                    }
                }
            }
            catch { }

            Store = new AchievementStoreFile();
            SaveLocked();
        }
    }

    private void SaveLocked()
    {
        try
        {
            var dir = Path.GetDirectoryName(StorePath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);
            Store.UpdatedAtUtc = DateTime.UtcNow.ToString("O");
            var tmp = StorePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Store, JsonOpts), Encoding.UTF8);
            File.Move(tmp, StorePath, overwrite: true);
        }
        catch { }
    }

    public bool IsUnlocked(string id)
    {
        lock (_lock)
        {
            return Store.Unlocked.Any(u => string.Equals(u.Id, id, StringComparison.OrdinalIgnoreCase));
        }
    }

    public UnlockedAchievementEntry? GetUnlockedEntry(string id)
    {
        lock (_lock)
        {
            return Store.Unlocked.FirstOrDefault(u => string.Equals(u.Id, id, StringComparison.OrdinalIgnoreCase));
        }
    }

    public int UnlockedCount
    {
        get { lock (_lock) return Store.Unlocked.Count; }
    }

    public bool TryUnlock(string id, string? dynamicDescription = null)
    {
        var def = Catalog.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase));
        if (def == null) return false;

        bool newlyUnlocked = false;
        lock (_lock)
        {
            if (Store.Unlocked.Any(u => string.Equals(u.Id, def.Id, StringComparison.OrdinalIgnoreCase)))
                return false;

            Store.Unlocked.Add(new UnlockedAchievementEntry
            {
                Id = def.Id,
                UnlockedAtUtc = DateTime.UtcNow.ToString("O"),
                DynamicDescription = dynamicDescription,
                SyncedToAccount = false
            });
            Store.SyncPending = true;
            SaveLocked();
            newlyUnlocked = true;
        }

        if (newlyUnlocked)
        {
            var desc = !string.IsNullOrWhiteSpace(dynamicDescription)
                ? dynamicDescription
                : (Loc.IsEnglish ? def.DescriptionEn : def.DescriptionRu);
            AchievementUnlocked?.Invoke(def, desc);
            AchievementsChanged?.Invoke();
        }
        return newlyUnlocked;
    }

    public void BindAccountForFutureSync(string accountId, string username)
    {
        lock (_lock)
        {
            Store.AccountId = accountId;
            Store.AccountUsername = username;
            Store.SyncPending = true;
            SaveLocked();
        }
        AchievementsChanged?.Invoke();
    }

    public void EvaluateStartup(string memoryPath, string? cachedPcSpecs = null)
    {
        // #1: First meeting with dynamic PC specs
        if (!IsUnlocked("first_meeting"))
        {
            var specs = string.IsNullOrWhiteSpace(cachedPcSpecs) ? BuildShortPcSpecs(memoryPath) : cachedPcSpecs;
            var desc = $"Здарова уеба с крутыми {specs}";
            TryUnlock("first_meeting", desc);
        }

        // #2: Steam running in background / tray
        CheckSteamRunning();

        // #7: Night Owl (00:00 - 05:00 local time)
        var hour = DateTime.Now.Hour;
        if (hour >= 0 && hour < 5)
            TryUnlock("night_owl");
    }

    public void CheckSteamRunning()
    {
        if (IsUnlocked("steam_kz_tenge")) return;
        try
        {
            var steamProcs = Process.GetProcessesByName("steam");
            bool running = steamProcs.Length > 0;
            foreach (var p in steamProcs) p.Dispose();
            if (!running)
            {
                var webProcs = Process.GetProcessesByName("steamwebhelper");
                running = webProcs.Length > 0;
                foreach (var p in webProcs) p.Dispose();
            }
            if (running)
                TryUnlock("steam_kz_tenge");
        }
        catch { }
    }

    public void RecordRamTrim()
    {
        lock (_lock)
        {
            Store.Progress.RamTrims++;
            SaveLocked();
        }
        TryUnlock("ram_cleaner");
    }

    public void RecordTweakApplied(int totalBaselines)
    {
        lock (_lock)
        {
            Store.Progress.TweaksApplied++;
            SaveLocked();
        }
        TryUnlock("first_tweak");
        if (totalBaselines >= 5) TryUnlock("rollback_guardian");
        if (totalBaselines >= 10 || Store.Progress.TweaksApplied >= 10) TryUnlock("legend_of_tweaks");
    }

    public void RecordThemeChanged()
    {
        lock (_lock)
        {
            Store.Progress.ThemesChanged++;
            SaveLocked();
        }
        TryUnlock("style_master");
    }

    public void EvaluateMemoryState(int baselinesCount, int customTweaksCount, int enabledModsCount)
    {
        if (baselinesCount >= 1) TryUnlock("first_tweak");
        if (baselinesCount >= 5) TryUnlock("rollback_guardian");
        if (baselinesCount >= 10) TryUnlock("legend_of_tweaks");
        if (customTweaksCount > 0 || enabledModsCount > 0) TryUnlock("workshop_explorer");
    }

    public void RecordWorkshopActivity() => TryUnlock("workshop_explorer");

    private static string BuildShortPcSpecs(string memoryPath)
    {
        try
        {
            var sys = WorkshopBridge.GetSystemDetails(memoryPath);
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(sys.CpuName))
                parts.Add(ShortenCpu(sys.CpuName));
            if (sys.RamTotalMb > 0)
                parts.Add($"{Math.Round(sys.RamTotalMb / 1024.0)} ГБ RAM");
            var firstGpu = sys.Gpus.FirstOrDefault()?.Name;
            if (!string.IsNullOrWhiteSpace(firstGpu))
                parts.Add(ShortenGpu(firstGpu));
            if (parts.Count > 0)
                return string.Join(" · ", parts);
        }
        catch { }

        var cores = Environment.ProcessorCount;
        return $"{cores} потоками CPU · Windows {Environment.OSVersion.Version.Major}";
    }

    private static string ShortenCpu(string raw)
    {
        var s = raw.Replace("(R)", "").Replace("(TM)", "").Replace("CPU", "").Replace("Processor", "").Trim();
        while (s.Contains("  ")) s = s.Replace("  ", " ");
        int atIdx = s.IndexOf('@');
        if (atIdx > 0) s = s[..atIdx].Trim();
        return s.Length > 34 ? s[..34].Trim() : s;
    }

    private static string ShortenGpu(string raw)
    {
        var s = raw.Replace("NVIDIA ", "").Replace("AMD ", "").Replace("Intel(R) ", "").Trim();
        return s.Length > 28 ? s[..28].Trim() : s;
    }

    // -----------------------------------------------------------------------
    // Cicada 3301-style ARG helpers
    // -----------------------------------------------------------------------
    public string ExtractArgArchive()
    {
        Directory.CreateDirectory(ArgDirectory);
        var asm = Assembly.GetExecutingAssembly();
        var map = new (string ResName, string FileName)[]
        {
            ("arg_01_manifest.txt", "01_manifest.txt"),
            ("arg_02_echo.wav", "02_echo.wav"),
            ("arg_03_layers.mtp.note", "03_layers.mtp.note"),
            ("arg_04_checksum.txt", "04_checksum.txt"),
            ("arg_truth.html", "truth.html"),
        };

        foreach (var (resName, fileName) in map)
        {
            var target = Path.Combine(ArgDirectory, fileName);
            using var stream = asm.GetManifestResourceStream(resName);
            if (stream == null) continue;
            // Don't spoil truth.html in the visible folder before solving!
            if (fileName == "truth.html") continue;
            using var fs = File.Create(target);
            stream.CopyTo(fs);
        }

        // Also extract the "не читать" folder with the shortcut key
        var dirtyDir = Path.Combine(ArgDirectory, "не читать");
        Directory.CreateDirectory(dirtyDir);
        using (var ds = asm.GetManifestResourceStream("arg_dirty_key.txt"))
        {
            if (ds != null)
            {
                using var fs = File.Create(Path.Combine(dirtyDir, "secret_key.txt"));
                ds.CopyTo(fs);
            }
        }

        lock (_lock)
        {
            Store.Progress.ArgArchiveOpened = true;
            SaveLocked();
        }
        return ArgDirectory;
    }

    public string EnsureAndGetTruthHtmlPath()
    {
        Directory.CreateDirectory(ArgDirectory);
        var target = Path.Combine(ArgDirectory, "truth.html");
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("arg_truth.html");
        if (stream != null)
        {
            using var fs = File.Create(target);
            stream.CopyTo(fs);
        }
        return target;
    }

    public void PlayArgSignalAudio()
    {
        try
        {
            ExtractArgArchive();
            var wav = Path.Combine(ArgDirectory, "02_echo.wav");
            if (!File.Exists(wav)) return;
            _player?.Stop();
            _player?.Dispose();
            _player = new SoundPlayer(wav);
            _player.Load();
            _player.Play();
        }
        catch { }
    }

    public void StopArgAudio()
    {
        try { _player?.Stop(); } catch { }
    }

    public string EnsureAndGetDirtyHtmlPath()
    {
        Directory.CreateDirectory(ArgDirectory);
        var target = Path.Combine(ArgDirectory, "dirty.html");
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("arg_dirty.html");
        if (stream != null)
        {
            using var fs = File.Create(target);
            stream.CopyTo(fs);
        }
        return target;
    }

    public (bool Ok, string Message) SubmitArgPassword(string? input, bool openBrowser = true)
    {
        var norm = (input ?? "").Trim().ToUpperInvariant().Replace(" ", "");
        if (string.IsNullOrEmpty(norm))
            return (false, Loc.T("Enter the signal key.", "Введите ключ сигнала."));

        var hashHex = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(norm)));
        if (string.Equals(hashHex, ArgDirtyKeySha256Hex, StringComparison.OrdinalIgnoreCase))
        {
            lock (_lock)
            {
                Store.Progress.ArgSolved = true;
                SaveLocked();
            }
            TryUnlock("shortcut_dirty_path");
            var dirtyPath = EnsureAndGetDirtyHtmlPath();
            if (openBrowser && File.Exists(dirtyPath))
            {
                try { Process.Start(new ProcessStartInfo(dirtyPath) { UseShellExecute = true }); } catch { }
            }
            return (true, Loc.T(
                "Dirty shortcut detected! Opening dirty.html and unlocking «Dirty Shortcut».",
                "Пойман на обходном пути! Открываю dirty.html и выдаю достижение «Обходной путь»!"));
        }

        bool matches = string.Equals(hashHex, ArgKeySha256Hex, StringComparison.OrdinalIgnoreCase);

        if (!matches)
        {
            return (false, Loc.T(
                "Signal rejected. Check all 4 clues inside the archive.",
                "Сигнал отклонён. Проверь все 4 подсказки в архиве (Base64, Морзе, спектрограмма, ROT13+HEX)."));
        }

        lock (_lock)
        {
            Store.Progress.ArgSolved = true;
            SaveLocked();
        }
        TryUnlock("arg_mtp_secret");

        var truthPath = EnsureAndGetTruthHtmlPath();
        if (openBrowser && File.Exists(truthPath))
        {
            try
            {
                Process.Start(new ProcessStartInfo(truthPath) { UseShellExecute = true });
            }
            catch { }
        }

        return (true, Loc.T(
            "Access granted! Truth revealed and secret achievement unlocked!",
            "Доступ разрешён! Открываю truth.html и выдаю секретное достижение «ты скачал крутой arg .mtp»!"));
    }
}
