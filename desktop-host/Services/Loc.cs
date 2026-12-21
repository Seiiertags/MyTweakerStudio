using System.Globalization;

namespace WinTweakStudio.Services;

public static class Loc
{
    public static string Setting { get; private set; } = "auto";
    public static string EffectiveLang { get; private set; } = DetectSystemLanguage();

    public static event Action? LanguageChanged;

    public static bool IsEnglish => EffectiveLang == "en";

    public static string DetectSystemLanguage()
    {
        try
        {
            var two = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            return string.Equals(two, "ru", StringComparison.OrdinalIgnoreCase) ? "ru" : "en";
        }
        catch
        {
            return "en";
        }
    }

    public static void ApplySetting(string? languageSetting, bool notify = true)
    {
        var norm = (languageSetting ?? "auto").Trim().ToLowerInvariant();
        if (norm is not ("auto" or "ru" or "en")) norm = "auto";
        Setting = norm;
        var resolved = norm == "auto" ? DetectSystemLanguage() : norm;
        bool changed = resolved != EffectiveLang;
        EffectiveLang = resolved;
        if (notify && changed) LanguageChanged?.Invoke();
    }

    public static string T(string key)
    {
        if (EffectiveLang == "en" && En.TryGetValue(key, out var en)) return en;
        if (Ru.TryGetValue(key, out var ru)) return ru;
        if (En.TryGetValue(key, out var enFallback)) return enFallback;
        return key;
    }

    public static string T(string en, string ru) => EffectiveLang == "en" ? en : ru;

    public static string CategoryLabel(string cat) => cat switch
    {
        "All" => T("cat_all"),
        "Appearance" => T("cat_appearance"),
        "Taskbar" => T("cat_taskbar"),
        "Explorer" => T("cat_explorer"),
        "Performance" => T("cat_performance"),
        "Memory" => T("cat_memory"),
        "Privacy" => T("cat_privacy"),
        "Network" => T("cat_network"),
        "Services" => T("cat_services"),
        "Custom" => T("cat_custom"),
        _ => cat
    };

    public static string RiskLabel(string risk) => risk switch
    {
        "Advanced" or "High" => T("risk_advanced"),
        "Moderate" => T("risk_moderate"),
        _ => T("risk_safe")
    };

    public static string EulaFullText() => IsEnglish
        ? "MyTweakerStudio End User Safety Notice & Agreement:\n\n" +
          "1. System Modification Risks: Applying tweaks, disabling Windows services/tasks, importing .reg entries, or attaching native DLL hooks modifies Windows configuration and runtime behavior.\n" +
          "2. Safety Measures: Every tweak records its original state into memory.mts before writing so you can roll back individual changes or revert all tweaks in 1 click. In Windows Safe Mode or after critical crashes, an emergency rollback folder (01_rollback_all.reg + 02_rollback_all.bat) is prepared on the Desktop.\n" +
          "3. User Responsibility: You remain solely responsible for creating full OS backups and for all consequences of tweaks, third-party mods, native DLLs, and mini-apps you choose to run.\n" +
          "4. Explicit Consent & Cancellation: You may refuse consent at any time. No registry tweak, recovery bundle, or third-party mod executes without your explicit action and confirmation."
        : "Уведомление о безопасности и Пользовательское соглашение MyTweakerStudio:\n\n" +
          "1. Риски изменений: применение твиков, управление службами/задачами, импорт реестра и нативные C++/DLL-хуки изменяют конфигурацию Windows и работу процессов.\n" +
          "2. Встроенная защита: перед каждым изменением исходное состояние сохраняется в memory.mts для точечного или полного отката. При выходе Windows в Безопасный режим (Safe Mode) или после критического сбоя программа автоматически готовит на рабочем столе папку восстановления (01_rollback_all.reg + 02_rollback_all.bat).\n" +
          "3. Ответственность пользователя: вы самостоятельно несёте ответственность за свои резервные копии и последствия запуска сторонних модов, скриптов, твиков и мини-приложений.\n" +
          "4. Явное согласие: вы можете отказаться от любого изменения; ни один рискованный твик или сторонний файл не запускается без вашего подтверждения.";

    private static readonly Dictionary<string, string> Ru = new()
    {
        ["app_sub"] = "1.4.0  ·  RUST + XAML",
        ["workspace"] = "РАБОЧЕЕ ПРОСТРАНСТВО",
        ["nav_home"] = "Обзор",
        ["nav_tweaks"] = "Твики Windows",
        ["nav_workshop"] = "Мастерская",
        ["nav_automation"] = "Автоматизация",
        ["nav_memory"] = "Файл памяти и RAM",
        ["nav_achievements"] = "Достижения",
        ["nav_sysinfo"] = "О системе",
        ["nav_custom"] = "Кастомизация",
        ["sidebar_mem_ok"] = "Файл памяти активен",
        ["sidebar_mem_zero"] = "Исходных снимков: 0",
        ["guest_local"] = "Гость (локально)",
        ["admin_role"] = "Админ",
        ["user_role"] = "Юзер",
        ["restart_explorer"] = "Перезапустить Explorer",
        ["help_btn"] = "Справка",
        ["ram_free_fmt"] = "RAM: {0}% ({1:F1} ГБ своб.)",
        ["tweaks_title"] = "Каталог твиков Windows",
        ["only_active"] = "Только вкл.",
        ["only_fav"] = "Избранные",
        ["search_hint"] = "Поиск по названию или ключу...",
        ["empty_filter"] = "Ничего не найдено по текущему фильтру.",
        ["cat_all"] = "Все",
        ["cat_appearance"] = "Облик",
        ["cat_taskbar"] = "Панель задач",
        ["cat_explorer"] = "Проводник",
        ["cat_performance"] = "Производительность",
        ["cat_memory"] = "Память и SSD",
        ["cat_privacy"] = "Приватность",
        ["cat_network"] = "Сеть и Система",
        ["cat_services"] = "Службы и Задачи",
        ["cat_custom"] = "Пользовательские",
        ["risk_safe"] = "БЕЗОПАСНО",
        ["risk_moderate"] = "СРЕДНИЙ РИСК",
        ["risk_advanced"] = "ПРОДВИНУТЫЙ",
        ["reboot_badge"] = "РЕБУТ",
        ["revert_btn"] = "Откатить",
        ["state_custom"] = "Своё / по умолчанию",
        ["fav_tooltip"] = "Добавить в избранное",
        ["dash_title_1"] = "Твой Windows.",
        ["dash_title_2"] = "Полный контроль.",
        ["dash_btn_tweaks"] = "Открыть твики",
        ["dash_btn_workshop"] = "Мастерская и Моды",
        ["dash_btn_auto"] = "Автоматизация",
        ["dash_btn_style"] = "Стиль UI",
        ["dash_ram_title"] = "Оперативная память (RAM)",
        ["dash_trim_ram"] = "Очистить RAM",
        ["dash_cat_title"] = "Каталог для вашей ОС",
        ["dash_avail_tweaks"] = "доступных твиков",
        ["dash_mem_title"] = "Файл памяти (memory.mts)",
        ["dash_orig_snaps"] = "исходных снимков",
        ["dash_mem_btn"] = "Память",
        ["dash_cats_hdr"] = "Категории твиков",
        ["dash_bench_hdr"] = "Тест задержек «До / После»",
        ["dash_bench_before"] = "Замер До",
        ["dash_bench_after"] = "Тест После",
        ["dash_guard_check_now"] = "Проверить",
        ["custom_title"] = "Кастомизация MyTweakerStudio",
        ["custom_sub"] = "Настраивайте палитру, язык интерфейса, эффекты окна, анимации и геометрию в реальном времени.",
        ["custom_reset"] = "Сбросить стиль по умолчанию",
        ["custom_themes"] = "Тема оформления",
        ["custom_accent"] = "Акцентный цвет (Live Preview)",
        ["custom_hex"] = "Свой HEX:",
        ["custom_apply"] = "Применить",
        ["custom_window_mat"] = "Материал окна и прозрачность",
        ["custom_opacity"] = "Прозрачность карточек",
        ["custom_radius"] = "Скругление углов",
        ["custom_anim_net"] = "Язык, анимации и файл памяти",
        ["custom_lang_lbl"] = "Язык интерфейса",
        ["lang_auto"] = "Авто (система)",
        ["lang_ru"] = "Русский",
        ["lang_en"] = "English",
        ["custom_anim_speed"] = "Скорость анимаций",
        ["anim_smooth"] = "Плавные",
        ["anim_fast"] = "Быстрые",
        ["anim_off"] = "Отключены",
        ["custom_layout"] = "Компоновка карточек",
        ["layout_grid"] = "Сетка (2 колонки)",
        ["layout_list"] = "Список",
        ["custom_compact"] = "Компактные карточки",
        ["custom_portable"] = "Portable memory.mts (рядом с EXE)",
        ["custom_backdrop_lbl"] = "Материал фона окна",
        ["custom_backdrop_solid"] = "Сплошной",
        ["custom_geometry_hdr"] = "Окно и геометрия интерфейса",
        ["custom_behavior_hdr"] = "Язык, анимации и хранение",
        ["custom_portable_hdr"] = "Файл памяти",
        ["custom_portable_hint"] = "Хранить memory.mts рядом с программой вместо AppData",
        ["custom_active_tag"] = "Активна",
        ["custom_accent_custom"] = "Свой цвет",
        ["custom_mod_title"] = "Активен UI-мод из Мастерской",
        ["custom_mod_disable"] = "Отключить мод темы",
        ["custom_mod_desc_fmt"] = "Мод «{0}» сейчас переопределяет параметры оформления. Вы можете отключить его здесь или в Мастерской.",
        ["custom_mods_disabled"] = "UI-моды оформления отключены, применена выбранная тема",
        ["custom_hex_invalid"] = "Введите корректный HEX-цвет, например #A58BFF",
        ["custom_hex_saved_override"] = "Акцент {0} сохранён, но UI-мод «{1}» перекрывает оформление",
        ["custom_saved_override"] = "Настройка сохранена, но UI-мод «{0}» перекрывает часть стиля",
        ["custom_reset_done"] = "Стиль приложения сброшен на стандартный",
        ["custom_reset_override"] = "Базовый стиль сброшен, но UI-мод «{0}» продолжает переопределять вид",
        ["sys_title"] = "О системе, диагностика и база знаний",
        ["sys_sub"] = "Сведения об ОС, оборудовании ПК, совместимости, правах UAC и средствах аварийного восстановления.",
        ["sys_copy"] = "Скопировать отчёт",
        ["sys_refresh"] = "Обновить",
        ["sys_kb_title"] = "Диагностика совместимости и база знаний (решения ошибок)",
        ["ws_title"] = "Мастерская, Моды и Мини-приложения",
        ["ws_sub"] = "Безопасная загрузка мини-приложений, нативных C++/DLL-модов (Windhawk-стиль) и кастомных твиков.",
        ["ws_upload_btn"] = "Загрузить файл / мод",
        ["ws_create_btn"] = "Создать",
        ["ws_safe_off"] = "Safe Mode: Выкл",
        ["ws_safe_on"] = "Safe Mode: ВКЛ",
        ["ws_tab_catalog"] = "Каталог и Моды",
        ["ws_tab_plugins"] = "Плагины (.mtp)",
        ["ws_tab_upload"] = "Загрузка и Проверка",
        ["ws_tab_miniapps"] = "Мини-приложения",
        ["ws_tab_tweak"] = "Создать твик",
        ["ws_tab_mod"] = "Конструктор модов",
        ["ws_tab_account"] = "Локальный аккаунт",
        ["auto_title"] = "Автоматизация и профили",
        ["auto_sub"] = "Режимы «Игры», «Работа», «Производительность», экспорт профиля на другой ПК и пошаговый откат.",
        ["auto_export_prof"] = "Экспорт профиля",
        ["auto_import_prof"] = "Импорт профиля",
        ["auto_new_prof"] = "Создать свой профиль",
        ["mem_title"] = "Файл памяти и оптимизация RAM",
        ["mem_revert_all"] = "Откатить всё к исходной Windows",
        ["mem_export_recovery"] = "Создать папку восстановления",
        ["mem_optimize_ram"] = "Очистить RAM сейчас",
        ["mem_revert_one"] = "Вернуть оригинал",
        ["consent_title"] = "Подтверждение безопасности MyTweakerStudio",
        ["consent_decline"] = "Отказаться",
        ["consent_accept"] = "Принимаю и продолжить"
    };

    private static readonly Dictionary<string, string> En = new()
    {
        ["app_sub"] = "1.4.0  ·  RUST + XAML",
        ["workspace"] = "WORKSPACE",
        ["nav_home"] = "Overview",
        ["nav_tweaks"] = "Windows Tweaks",
        ["nav_workshop"] = "Workshop",
        ["nav_automation"] = "Automation",
        ["nav_memory"] = "Memory & RAM",
        ["nav_achievements"] = "Achievements",
        ["nav_sysinfo"] = "System Info",
        ["nav_custom"] = "Customization",
        ["sidebar_mem_ok"] = "Memory file active",
        ["sidebar_mem_zero"] = "Original snapshots: 0",
        ["guest_local"] = "Guest (local)",
        ["admin_role"] = "Admin",
        ["user_role"] = "User",
        ["restart_explorer"] = "Restart Explorer",
        ["help_btn"] = "Help",
        ["ram_free_fmt"] = "RAM: {0}% ({1:F1} GB free)",
        ["tweaks_title"] = "Windows Tweaks Catalog",
        ["only_active"] = "Active only",
        ["only_fav"] = "Favorites",
        ["search_hint"] = "Search by name or registry key...",
        ["empty_filter"] = "Nothing matches the current filter.",
        ["cat_all"] = "All",
        ["cat_appearance"] = "Appearance",
        ["cat_taskbar"] = "Taskbar",
        ["cat_explorer"] = "Explorer",
        ["cat_performance"] = "Performance",
        ["cat_memory"] = "Memory & SSD",
        ["cat_privacy"] = "Privacy",
        ["cat_network"] = "Network & System",
        ["cat_services"] = "Services & Tasks",
        ["cat_custom"] = "Custom",
        ["risk_safe"] = "SAFE",
        ["risk_moderate"] = "MODERATE",
        ["risk_advanced"] = "ADVANCED",
        ["reboot_badge"] = "REBOOT",
        ["revert_btn"] = "Revert",
        ["state_custom"] = "Custom / Default",
        ["fav_tooltip"] = "Toggle favorite",
        ["dash_title_1"] = "Your Windows.",
        ["dash_title_2"] = "Full control.",
        ["dash_btn_tweaks"] = "Open tweaks",
        ["dash_btn_workshop"] = "Workshop & Mods",
        ["dash_btn_auto"] = "Automation",
        ["dash_btn_style"] = "UI Style",
        ["dash_ram_title"] = "System Memory (RAM)",
        ["dash_trim_ram"] = "Trim RAM",
        ["dash_cat_title"] = "Catalog for your OS",
        ["dash_avail_tweaks"] = "available tweaks",
        ["dash_mem_title"] = "Memory File (memory.mts)",
        ["dash_orig_snaps"] = "baseline snapshots",
        ["dash_mem_btn"] = "Memory",
        ["dash_cats_hdr"] = "Tweak Categories",
        ["dash_bench_hdr"] = "Before / After Latency Test",
        ["dash_bench_before"] = "Measure Before",
        ["dash_bench_after"] = "Test After",
        ["dash_guard_check_now"] = "Check Now",
        ["custom_title"] = "MyTweakerStudio Customization",
        ["custom_sub"] = "Customize theme palette, interface language, window backdrop, animations, and card geometry live.",
        ["custom_reset"] = "Reset default style",
        ["custom_themes"] = "Color Theme",
        ["custom_accent"] = "Accent Color (Live Preview)",
        ["custom_hex"] = "Custom HEX:",
        ["custom_apply"] = "Apply",
        ["custom_window_mat"] = "Window Backdrop & Opacity",
        ["custom_opacity"] = "Card Opacity",
        ["custom_radius"] = "Corner Radius",
        ["custom_anim_net"] = "Language, Animations & Memory File",
        ["custom_lang_lbl"] = "Interface Language",
        ["lang_auto"] = "Auto (System)",
        ["lang_ru"] = "Русский",
        ["lang_en"] = "English",
        ["custom_anim_speed"] = "Animation Speed",
        ["anim_smooth"] = "Smooth",
        ["anim_fast"] = "Fast",
        ["anim_off"] = "Disabled",
        ["custom_layout"] = "Card Layout",
        ["layout_grid"] = "Grid (2 columns)",
        ["layout_list"] = "List",
        ["custom_compact"] = "Compact cards",
        ["custom_portable"] = "Portable memory.mts (next to EXE)",
        ["custom_backdrop_lbl"] = "Window backdrop",
        ["custom_backdrop_solid"] = "Solid",
        ["custom_geometry_hdr"] = "Window & Interface Geometry",
        ["custom_behavior_hdr"] = "Language, Animations & Storage",
        ["custom_portable_hdr"] = "Memory file storage",
        ["custom_portable_hint"] = "Store memory.mts next to the executable instead of AppData",
        ["custom_active_tag"] = "Active",
        ["custom_accent_custom"] = "Custom",
        ["custom_mod_title"] = "Workshop UI Mod Active",
        ["custom_mod_disable"] = "Disable Theme Mod",
        ["custom_mod_desc_fmt"] = "Mod «{0}» is currently overriding appearance settings. You can disable it here or in Workshop.",
        ["custom_mods_disabled"] = "UI theme mods disabled; your selected theme is now active",
        ["custom_hex_invalid"] = "Enter a valid HEX color, e.g. #A58BFF",
        ["custom_hex_saved_override"] = "Accent {0} saved, though UI mod «{1}» overrides appearance",
        ["custom_saved_override"] = "Setting saved, though UI mod «{0}» overrides part of the style",
        ["custom_reset_done"] = "Application style reset to defaults",
        ["custom_reset_override"] = "Defaults restored, but UI mod «{0}» still overrides appearance",
        ["sys_title"] = "System Info, Diagnostics & Knowledge Base",
        ["sys_sub"] = "Windows edition, CPU/GPU/RAM/Disks, compatibility diagnostics, UAC privileges, and crash recovery tools.",
        ["sys_copy"] = "Copy Report",
        ["sys_refresh"] = "Refresh",
        ["sys_kb_title"] = "Compatibility Diagnostics & Knowledge Base",
        ["ws_title"] = "Workshop, Mods & Mini-Apps",
        ["ws_sub"] = "Safe upload wizard for mini-apps, Windhawk-style native C++/DLL mods, and custom registry tweaks.",
        ["ws_upload_btn"] = "Upload File / Mod",
        ["ws_create_btn"] = "Create",
        ["ws_safe_off"] = "Safe Mode: Off",
        ["ws_safe_on"] = "Safe Mode: ON",
        ["ws_tab_catalog"] = "Explore & Installed",
        ["ws_tab_plugins"] = "Plugins (.mtp)",
        ["ws_tab_upload"] = "Safe Upload Wizard",
        ["ws_tab_miniapps"] = "Mini-Apps",
        ["ws_tab_tweak"] = "Create Tweak",
        ["ws_tab_mod"] = "Mod Builder",
        ["ws_tab_account"] = "Local Account",
        ["auto_title"] = "Automation & Profiles",
        ["auto_sub"] = "One-click profiles (Gaming, Work, Performance), cross-PC profile export/import, and tracked rollback.",
        ["auto_export_prof"] = "Export Profile",
        ["auto_import_prof"] = "Import Profile",
        ["auto_new_prof"] = "Create Custom Profile",
        ["mem_title"] = "Memory File & RAM Optimizer",
        ["mem_revert_all"] = "Revert All to Original Windows",
        ["mem_export_recovery"] = "Create Recovery Bundle",
        ["mem_optimize_ram"] = "Optimize RAM Now",
        ["mem_revert_one"] = "Restore Original",
        ["consent_title"] = "MyTweakerStudio Safety Confirmation",
        ["consent_decline"] = "Decline",
        ["consent_accept"] = "I Accept & Continue"
    };
}
