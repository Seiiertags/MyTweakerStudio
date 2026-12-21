use crate::memory_file::{BaselineEntry, FeatureBaselineEntry, TaskBaselineEntry};
use crate::win32::{
    decode_utf16_le_bytes, decode_utf16_le_multi_sz, reg_delete_tree, reg_delete_value,
    reg_enum_subkeys, reg_enum_value_names, reg_key_exists, reg_read, reg_read_u32,
    reg_write, run_cmd_capture, run_powercfg, DWORD, HKEY, HKEY_CURRENT_USER, HKEY_LOCAL_MACHINE,
    REG_BINARY, REG_DWORD, REG_MULTI_SZ, REG_SZ,
};
use serde::Serialize;

pub const TCPIP_INTERFACES_PATH: &str =
    "SYSTEM\\CurrentControlSet\\Services\\Tcpip\\Parameters\\Interfaces";

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize)]
pub enum Hive {
    HKCU,
    HKLM,
}

impl Hive {
    pub fn as_hkey(self) -> HKEY {
        match self {
            Hive::HKCU => HKEY_CURRENT_USER,
            Hive::HKLM => HKEY_LOCAL_MACHINE,
        }
    }
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize)]
pub enum OsTarget {
    All,
    Win10,
    Win11,
}

impl OsTarget {
    pub fn matches(self, is_win11: bool) -> bool {
        match self {
            OsTarget::All => true,
            OsTarget::Win10 => !is_win11,
            OsTarget::Win11 => is_win11,
        }
    }
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize)]
pub enum Category {
    Appearance,
    Taskbar,
    Explorer,
    Performance,
    Memory,
    Privacy,
    Network,
    Services,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize)]
pub enum RiskLevel {
    Safe,
    Moderate,
    Advanced,
}

#[derive(Clone, Copy)]
pub enum RegVal {
    Dword(u32),
    Sz(&'static str),
    Binary(&'static [u8]),
}

impl RegVal {
    pub fn encode(self) -> (DWORD, Vec<u8>) {
        match self {
            RegVal::Dword(n) => (REG_DWORD, n.to_le_bytes().to_vec()),
            RegVal::Sz(s) => (
                REG_SZ,
                s.encode_utf16()
                    .chain(std::iter::once(0))
                    .flat_map(u16::to_le_bytes)
                    .collect(),
            ),
            RegVal::Binary(b) => (REG_BINARY, b.to_vec()),
        }
    }
}

#[derive(Clone, Copy)]
pub enum RegAction {
    Set(RegVal),
    DeleteValue,
    DeleteTree(&'static str),
}

#[derive(Clone, Copy)]
pub struct RegOp {
    pub hive: Hive,
    pub path: &'static str,
    pub name: &'static str,
    pub on: RegAction,
    pub off: RegAction,
    pub probe_key_exists: bool,
}

#[derive(Clone, Copy)]
pub enum SideEffect {
    Hibernation,
    HighPerfPower,
    ServiceControl {
        services: &'static [&'static str],
        default_start: u32,
        default_delayed: bool,
        stop_on_enable: bool,
        start_on_restore: bool,
    },
    ScheduledTask {
        paths: &'static [&'static str],
    },
    WindowsFeature {
        feature_name: &'static str,
        cbs_package_prefix: &'static str,
    },
    TcpNoDelayAllNics,
}

#[derive(Clone, Copy)]
pub struct TweakDef {
    pub id: &'static str,
    pub name: &'static str,
    pub description: &'static str,
    pub category: Category,
    pub os: OsTarget,
    pub risk: RiskLevel,
    pub requires_admin: bool,
    pub restart_explorer: bool,
    pub requires_reboot: bool,
    pub off_label: &'static str,
    pub on_label: &'static str,
    pub ops: &'static [RegOp],
    pub side_effect: Option<SideEffect>,
}

#[derive(Debug, Clone, Serialize)]
pub struct TweakSnapshot {
    pub id: String,
    pub name: String,
    pub description: String,
    pub category: Category,
    pub os: OsTarget,
    pub compatible: bool,
    pub risk: RiskLevel,
    pub requires_admin: bool,
    pub restart_explorer: bool,
    pub requires_reboot: bool,
    pub off_label: String,
    pub on_label: String,
    pub state: i32, // 1 = on, 0 = off, -1 = custom/default
    pub registry_path: String,
}

#[derive(Debug, Clone, Serialize)]
pub struct AutomationPreset {
    pub id: &'static str,
    pub name: &'static str,
    pub subtitle: &'static str,
    pub accent: &'static str,
    pub icon: &'static str,
    pub tweak_ids: &'static [&'static str],
}

const fn op(
    hive: Hive,
    path: &'static str,
    name: &'static str,
    on: RegVal,
    off: RegVal,
) -> RegOp {
    RegOp {
        hive,
        path,
        name,
        on: RegAction::Set(on),
        off: RegAction::Set(off),
        probe_key_exists: false,
    }
}

const fn op_del(hive: Hive, path: &'static str, name: &'static str, on: RegVal) -> RegOp {
    RegOp {
        hive,
        path,
        name,
        on: RegAction::Set(on),
        off: RegAction::DeleteValue,
        probe_key_exists: false,
    }
}

pub static PRESETS: &[AutomationPreset] = &[
    AutomationPreset {
        id: "gaming-max",
        name: "Игровой максимум",
        subtitle: "Минимальная задержка ввода, HAGS, Game Mode, отключение GameDVR и троттлинга питания/сети.",
        accent: "#A58BFF",
        icon: "🎮",
        tweak_ids: &[
            "game-mode-on",
            "hags-on",
            "gamedvr-off",
            "menu-delay-fast",
            "mouse-accel-off",
            "power-throttling-off",
            "mmcss-gaming",
            "gpu-priority-high",
            "full-screen-opt-off",
            "startup-delay-off",
            "background-apps-off",
            "sticky-keys-off",
        ],
    },
    AutomationPreset {
        id: "privacy-shield",
        name: "Приватность и тишина",
        subtitle: "Отключение телеметрии, рекламного ID, советов Windows, облачного буфера, WER и P2P-обновлений.",
        accent: "#5CDAA9",
        icon: "🛡️",
        tweak_ids: &[
            "advertising-id-off",
            "tailored-exp-off",
            "telemetry-minimal",
            "feedback-freq-off",
            "app-diag-off",
            "activity-history-off",
            "cloud-clipboard-off",
            "soft-landing-off",
            "suggested-apps-off",
            "start-tips-off",
            "silent-apps-off",
            "wer-off",
            "bing-start-search-off",
            "delivery-opt-off",
            "win11-copilot-policy-off",
            "win11-recall-off",
        ],
    },
    AutomationPreset {
        id: "snappy-ui",
        name: "Быстрый и чистый интерфейс",
        subtitle: "Тёмная тема, мгновенные меню, расширения файлов, классическое меню Win 11 и чистая панель задач.",
        accent: "#6EA8FF",
        icon: "⚡",
        tweak_ids: &[
            "dark-mode-apps",
            "dark-mode-system",
            "window-min-anim",
            "menu-delay-fast",
            "file-extensions",
            "explorer-launch-pc",
            "explorer-recent-off",
            "no-shortcut-suffix",
            "win11-classic-menu",
            "win11-compact-mode",
            "taskbar-widgets-off",
            "taskbar-chat-off",
            "win10-news-off",
            "win10-cortana-off",
        ],
    },
    AutomationPreset {
        id: "memory-storage",
        name: "Оптимизация памяти и SSD",
        subtitle: "Удержание ядра в RAM, расширенный кэш NTFS, отключение 8.3 имён и Prefetch для быстрых SSD.",
        accent: "#F7C065",
        icon: "🧠",
        tweak_ids: &[
            "disable-paging-exec",
            "ntfs-memory-usage-high",
            "ntfs-8dot3-off",
            "prefetch-ssd-off",
            "storage-sense-on",
            "fast-service-shutdown",
            "qos-reserve-off",
        ],
    },
    AutomationPreset {
        id: "driver-low-latency",
        name: "Драйверный буст GPU/CPU (Anti-Stutter)",
        subtitle: "Отключение MPO видеодрайвера, приоритет CPU Win32PrioritySeparation 0x26, балансировка таймеров и USB без засыпания.",
        accent: "#FF5E99",
        icon: "🚀",
        tweak_ids: &[
            "drv-gpu-mpo-off",
            "drv-win32-priority-sep",
            "drv-kernel-distribute-timers",
            "drv-gpu-tdr-delay",
            "drv-power-coalescing-off",
            "drv-usb-selective-suspend-off",
            "drv-mmcss-audio-priority",
            "drv-gpu-preemption-off",
            "hags-on",
            "mmcss-gaming",
            "gpu-priority-high",
        ],
    },
    AutomationPreset {
        id: "esports-network",
        name: "Киберспорт: сеть и минимальный пинг",
        subtitle: "TCP NoDelay (Nagle off), приоритет IPv4, снятие резерва QoS, DNS без кэша сбоев, PMTU и низкие задержки USB/CPU.",
        accent: "#38BDF8",
        icon: "🌐",
        tweak_ids: &[
            "nagle-tcp-nodelay",
            "network-ipv4-prefer",
            "qos-reserve-off",
            "net-dns-negative-cache-off",
            "net-tcp-enable-pmtu",
            "net-tcp-sack-on",
            "drv-win32-priority-sep",
            "drv-usb-selective-suspend-off",
            "power-throttling-off",
        ],
    },
    AutomationPreset {
        id: "internet-speed",
        name: "Интернет и быстрый DNS",
        subtitle: "Быстрый DNS-кэш без хранения ошибок, расширенный пул TCP-портов, mDNS off, SACK/RFC1323 и лимит HTTP-соединений.",
        accent: "#2DD4BF",
        icon: "🌐",
        tweak_ids: &[
            "delivery-opt-off",
            "net-dns-negative-cache-off",
            "net-dns-cache-ttl-boost",
            "net-dns-soa-negative-off",
            "net-dns-multicast-mdns-off",
            "net-tcp-enable-pmtu",
            "net-tcp-sack-on",
            "net-tcp-rfc1323-timestamps",
            "net-wininet-max-connections",
            "net-wifi-sense-off",
        ],
    },
    AutomationPreset {
        id: "streaming-clean",
        name: "Стриминг и запись без просадок",
        subtitle: "Реалтайм приоритет аудио MMCSS, высокий приоритет GPU, отключение фоновых советов и записи GameDVR.",
        accent: "#34D399",
        icon: "🎙️",
        tweak_ids: &[
            "drv-mmcss-audio-priority",
            "gpu-priority-high",
            "hags-on",
            "gamedvr-off",
            "drv-gpu-mpo-off",
            "drv-gpu-tdr-delay",
            "menu-delay-fast",
        ],
    },
    AutomationPreset {
        id: "silent-workstation",
        name: "Тихая рабочая станция (Без телеметрии)",
        subtitle: "Убирает фоновый шум Windows, отключает рекламу/советы, оптимизирует отклик меню и экономит RAM.",
        accent: "#A78BFA",
        icon: "🤫",
        tweak_ids: &[
            "telemetry-minimal",
            "advertising-id-off",
            "start-tips-off",
            "menu-delay-fast",
            "fast-service-shutdown",
            "file-extensions",
            "drv-kernel-distribute-timers",
        ],
    },
];

pub static TWEAKS: &[TweakDef] = &[
    // ==================== APPEARANCE (10) ====================
    TweakDef {
        id: "dark-mode-apps",
        name: "Тёмный режим приложений",
        description: "Включает тёмную тему для поддерживаемых UWP и современных приложений Windows.",
        category: Category::Appearance,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Светлая",
        on_label: "Тёмная",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize", "AppsUseLightTheme", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "dark-mode-system",
        name: "Тёмная тема системы",
        description: "Переключает панель задач, меню «Пуск» и системные панели в тёмное оформление.",
        category: Category::Appearance,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Светлая",
        on_label: "Тёмная",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize", "SystemUsesLightTheme", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "transparency",
        name: "Эффекты прозрачности",
        description: "Управляет эффектами Acrylic/Mica в меню «Пуск», панели задач и окнах.",
        category: Category::Appearance,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Выключено",
        on_label: "Включено",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize", "EnableTransparency", RegVal::Dword(1), RegVal::Dword(0))],
        side_effect: None,
    },
    TweakDef {
        id: "accent-titlebars",
        name: "Цвет акцента на заголовках окон",
        description: "Окрашивает строки заголовков и границы активных окон в выбранный акцентный цвет.",
        category: Category::Appearance,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Стандартно",
        on_label: "Акцентный",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\DWM", "ColorPrevalence", RegVal::Dword(1), RegVal::Dword(0))],
        side_effect: None,
    },
    TweakDef {
        id: "window-min-anim",
        name: "Отключить анимацию окон",
        description: "Убирает анимацию сворачивания и разворачивания окон для мгновенного отклика.",
        category: Category::Appearance,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "С анимацией",
        on_label: "Мгновенно",
        ops: &[op(Hive::HKCU, "Control Panel\\Desktop\\WindowMetrics", "MinAnimate", RegVal::Sz("0"), RegVal::Sz("1"))],
        side_effect: None,
    },
    TweakDef {
        id: "drag-full-windows",
        name: "Контур при перетаскивании окон",
        description: "При перетаскивании отображает лёгкую рамку вместо полной отрисовки окна, снижая нагрузку.",
        category: Category::Appearance,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Содержимое",
        on_label: "Только рамка",
        ops: &[op(Hive::HKCU, "Control Panel\\Desktop", "DragFullWindows", RegVal::Sz("0"), RegVal::Sz("1"))],
        side_effect: None,
    },
    TweakDef {
        id: "logon-acrylic-off",
        name: "Убрать размытие экрана входа",
        description: "Отключает эффект акрилового размытия на экране блокировки и ввода пароля.",
        category: Category::Appearance,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "С размытием",
        on_label: "Чёткий фон",
        ops: &[op(Hive::HKLM, "SOFTWARE\\Policies\\Microsoft\\Windows\\System", "DisableAcrylicBackgroundOnLogon", RegVal::Dword(1), RegVal::Dword(0))],
        side_effect: None,
    },
    TweakDef {
        id: "no-shortcut-suffix",
        name: "Убрать «- Ярлык» у новых ярлыков",
        description: "Новые ярлыки создаются с чистым именем без автоматической приписки «- Ярлык».",
        category: Category::Appearance,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: true,
        requires_reboot: false,
        off_label: "С припиской",
        on_label: "Чистое имя",
        ops: &[op_del(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer", "link", RegVal::Binary(&[0, 0, 0, 0]))],
        side_effect: None,
    },
    TweakDef {
        id: "classic-photo-viewer",
        name: "Классический просмотрщик фото",
        description: "Регистрирует быстрый классический Windows Photo Viewer для форматов JPG, PNG и BMP.",
        category: Category::Appearance,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Стандартно",
        on_label: "Включён",
        ops: &[
            op_del(Hive::HKLM, "SOFTWARE\\Microsoft\\Windows Photo Viewer\\Capabilities\\FileAssociations", ".jpg", RegVal::Sz("PhotoViewer.FileAssoc.Tiff")),
            op_del(Hive::HKLM, "SOFTWARE\\Microsoft\\Windows Photo Viewer\\Capabilities\\FileAssociations", ".png", RegVal::Sz("PhotoViewer.FileAssoc.Tiff")),
            op_del(Hive::HKLM, "SOFTWARE\\Microsoft\\Windows Photo Viewer\\Capabilities\\FileAssociations", ".bmp", RegVal::Sz("PhotoViewer.FileAssoc.Tiff")),
        ],
        side_effect: None,
    },
    TweakDef {
        id: "snap-assist",
        name: "Отключить подсказки Snap Assist",
        description: "Убирает всплывающую сетку выбора второго окна после привязки окна к краю экрана.",
        category: Category::Appearance,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Включено",
        on_label: "Отключено",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "SnapAssist", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },

    // ==================== TASKBAR & START (13) ====================
    TweakDef {
        id: "taskbar-left",
        name: "Панель задач слева (Win 11)",
        description: "Переносит кнопки панели задач и кнопку «Пуск» в классическое левое положение.",
        category: Category::Taskbar,
        os: OsTarget::Win11,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "По центру",
        on_label: "Слева",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "TaskbarAl", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "taskbar-widgets-off",
        name: "Скрыть «Виджеты» (Win 11)",
        description: "Убирает кнопку и фоновую панель виджетов новостей и погоды с панели задач.",
        category: Category::Taskbar,
        os: OsTarget::Win11,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Показаны",
        on_label: "Скрыты",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "TaskbarDa", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "taskbar-chat-off",
        name: "Скрыть кнопку «Чат» (Win 11)",
        description: "Отключает значок встроенного чата Microsoft Teams на панели задач.",
        category: Category::Taskbar,
        os: OsTarget::Win11,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Показана",
        on_label: "Скрыта",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "TaskbarMn", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "taskbar-copilot-off",
        name: "Скрыть кнопку Copilot (Win 11)",
        description: "Убирает кнопку вызова Copilot с панели задач Windows 11.",
        category: Category::Taskbar,
        os: OsTarget::Win11,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Показана",
        on_label: "Скрыта",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "ShowCopilotButton", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "taskbar-clock-seconds",
        name: "Секунды в часах трея (Win 11)",
        description: "Включает отображение секунд в системных часах на панели задач.",
        category: Category::Taskbar,
        os: OsTarget::Win11,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "ЧЧ:ММ",
        on_label: "ЧЧ:ММ:СС",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "ShowSecondsInSystemClock", RegVal::Dword(1), RegVal::Dword(0))],
        side_effect: None,
    },
    TweakDef {
        id: "taskbar-end-task",
        name: "«Завершить задачу» в ПКМ панели задач",
        description: "Добавляет быстрый пункт принудительного закрытия зависшего окна прямо в меню панели задач.",
        category: Category::Taskbar,
        os: OsTarget::Win11,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Выключено",
        on_label: "Включено",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced\\TaskbarDeveloperSettings", "TaskbarEndTask", RegVal::Dword(1), RegVal::Dword(0))],
        side_effect: None,
    },
    TweakDef {
        id: "taskbar-search-hide",
        name: "Скрыть поле поиска на панели задач",
        description: "Освобождает место на панели задач, убирая кнопку или строку поиска (Win+S продолжает работать).",
        category: Category::Taskbar,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Показано",
        on_label: "Скрыто",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Search", "SearchboxTaskbarMode", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "win10-news-off",
        name: "Отключить «Новости и интересы» (Win 10)",
        description: "Полностью убирает виджет погоды и ленту новостей с панели задач Windows 10.",
        category: Category::Taskbar,
        os: OsTarget::Win10,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: true,
        requires_reboot: false,
        off_label: "Включено",
        on_label: "Отключено",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Feeds", "ShellFeedsTaskbarViewMode", RegVal::Dword(2), RegVal::Dword(0))],
        side_effect: None,
    },
    TweakDef {
        id: "win10-cortana-off",
        name: "Скрыть кнопку Cortana (Win 10)",
        description: "Убирает неактуальный значок голосового помощника Cortana с панели задач.",
        category: Category::Taskbar,
        os: OsTarget::Win10,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Показана",
        on_label: "Скрыта",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "ShowCortanaButton", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "win10-people-off",
        name: "Скрыть кнопку «Люди» (Win 10)",
        description: "Отключает панель контактов «Люди» рядом с системным треем.",
        category: Category::Taskbar,
        os: OsTarget::Win10,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Показана",
        on_label: "Скрыта",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced\\People", "PeopleBand", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "win10-taskview-off",
        name: "Скрыть «Просмотр задач» (Win 10)",
        description: "Убирает кнопку переключения рабочих столов с панели задач (Win+Tab продолжает работать).",
        category: Category::Taskbar,
        os: OsTarget::Win10,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Показана",
        on_label: "Скрыта",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "ShowTaskViewButton", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "tray-show-all",
        name: "Показывать все значки трея (Win 10)",
        description: "Отключает скрытие иконок фоновых программ в выпадающей стрелке трея.",
        category: Category::Taskbar,
        os: OsTarget::Win10,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: true,
        requires_reboot: false,
        off_label: "Автоскрытие",
        on_label: "Все видны",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer", "EnableAutoTray", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "start-recommended-off",
        name: "Скрыть недавние файлы в «Пуск»",
        description: "Отключает отображение недавно открытых документов и списков переходов в меню «Пуск».",
        category: Category::Taskbar,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Показаны",
        on_label: "Скрыты",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "Start_TrackDocs", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },

    // ==================== EXPLORER & SHELL (13) ====================
    TweakDef {
        id: "win11-classic-menu",
        name: "Классическое контекстное меню (Win 11)",
        description: "Возвращает полное меню правой кнопки мыши без лишнего клика «Показать дополнительные параметры».",
        category: Category::Explorer,
        os: OsTarget::Win11,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: true,
        requires_reboot: false,
        off_label: "Новое Win 11",
        on_label: "Классическое",
        ops: &[RegOp {
            hive: Hive::HKCU,
            path: "Software\\Classes\\CLSID\\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\\InprocServer32",
            name: "",
            on: RegAction::Set(RegVal::Sz("")),
            off: RegAction::DeleteTree("Software\\Classes\\CLSID\\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}"),
            probe_key_exists: true,
        }],
        side_effect: None,
    },
    TweakDef {
        id: "win11-compact-mode",
        name: "Компактный режим Проводника (Win 11)",
        description: "Уменьшает вертикальные интервалы между файлами и папками, чтобы на экране помещалось больше строк.",
        category: Category::Explorer,
        os: OsTarget::Win11,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Обычный",
        on_label: "Компактный",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "UseCompactMode", RegVal::Dword(1), RegVal::Dword(0))],
        side_effect: None,
    },
    TweakDef {
        id: "win11-hide-gallery",
        name: "Скрыть «Галерею» в Проводнике (Win 11)",
        description: "Убирает раздел «Галерея» с левой навигационной панели Проводника.",
        category: Category::Explorer,
        os: OsTarget::Win11,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: true,
        requires_reboot: false,
        off_label: "Показана",
        on_label: "Скрыта",
        ops: &[op(Hive::HKCU, "Software\\Classes\\CLSID\\{e88865ea-0e1c-4e20-9aa6-edcd0212c87c}", "System.IsPinnedToNameSpaceTree", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "win11-hide-home",
        name: "Скрыть «Главную» в Проводнике (Win 11)",
        description: "Убирает раздел «Главная» из левой панели навигации Проводника.",
        category: Category::Explorer,
        os: OsTarget::Win11,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: true,
        requires_reboot: false,
        off_label: "Показана",
        on_label: "Скрыта",
        ops: &[op(Hive::HKCU, "Software\\Classes\\CLSID\\{f874310e-b6b7-47dc-bc84-b9e6b38f5903}", "System.IsPinnedToNameSpaceTree", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "win10-hide-3d-objects",
        name: "Убрать «Объемные объекты» (Win 10)",
        description: "Скрывает редко используемую папку «Объемные объекты» из раздела «Этот компьютер».",
        category: Category::Explorer,
        os: OsTarget::Win10,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: true,
        requires_reboot: false,
        off_label: "Показана",
        on_label: "Скрыта",
        ops: &[RegOp {
            hive: Hive::HKLM,
            path: "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Explorer\\MyComputer\\NameSpace\\{0DB7E03F-FC29-4DC6-9020-FF41B59E513A}",
            name: "",
            on: RegAction::DeleteTree("SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Explorer\\MyComputer\\NameSpace\\{0DB7E03F-FC29-4DC6-9020-FF41B59E513A}"),
            off: RegAction::Set(RegVal::Sz("3D Objects")),
            probe_key_exists: true,
        }],
        side_effect: None,
    },
    TweakDef {
        id: "win10-onedrive-nav-off",
        name: "Скрыть OneDrive из Проводника",
        description: "Убирает значок облака OneDrive из бокового дерева навигации Проводника.",
        category: Category::Explorer,
        os: OsTarget::Win10,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: true,
        requires_reboot: false,
        off_label: "Показан",
        on_label: "Скрыт",
        ops: &[op(Hive::HKCU, "Software\\Classes\\CLSID\\{018D5C66-4533-4307-9B53-224DE2ED1FE6}", "System.IsPinnedToNameSpaceTree", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "file-extensions",
        name: "Показывать расширения файлов",
        description: "Отображает .exe, .txt, .png и другие расширения имён файлов в Проводнике.",
        category: Category::Explorer,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Скрыты",
        on_label: "Показаны",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "HideFileExt", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "hidden-files",
        name: "Показывать скрытые файлы",
        description: "Отображает скрытые файлы и папки (системные защищённые файлы остаются скрыты).",
        category: Category::Explorer,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Скрыты",
        on_label: "Показаны",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "Hidden", RegVal::Dword(1), RegVal::Dword(2))],
        side_effect: None,
    },
    TweakDef {
        id: "explorer-launch-pc",
        name: "Открывать Проводник на «Этот компьютер»",
        description: "При запуске Проводника сразу открывает список дисков вместо «Быстрого доступа»/«Главной».",
        category: Category::Explorer,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Главная",
        on_label: "Этот ПК",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "LaunchTo", RegVal::Dword(1), RegVal::Dword(2))],
        side_effect: None,
    },
    TweakDef {
        id: "explorer-checkboxes-off",
        name: "Убрать флажки выбора файлов",
        description: "Отключает всплывающие квадратные чекбоксы при наведении на файлы и папки.",
        category: Category::Explorer,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Показаны",
        on_label: "Отключены",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "AutoCheckSelect", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "explorer-recent-off",
        name: "Отключить недавние файлы в Проводнике",
        description: "Не сохраняет и не показывает историю недавно открытых файлов в быстром доступе.",
        category: Category::Explorer,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Показаны",
        on_label: "Отключено",
        ops: &[
            op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer", "ShowRecent", RegVal::Dword(0), RegVal::Dword(1)),
            op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer", "ShowFrequent", RegVal::Dword(0), RegVal::Dword(1)),
        ],
        side_effect: None,
    },
    TweakDef {
        id: "bing-start-search-off",
        name: "Отключить веб-поиск Bing в «Пуск»",
        description: "Поиск в меню «Пуск» ищет только локальные файлы и программы без отправки запросов в Bing.",
        category: Category::Explorer,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: true,
        requires_reboot: false,
        off_label: "С вебом",
        on_label: "Локально",
        ops: &[
            op(Hive::HKCU, "Software\\Policies\\Microsoft\\Windows\\Explorer", "DisableSearchBoxSuggestions", RegVal::Dword(1), RegVal::Dword(0)),
            op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Search", "BingSearchEnabled", RegVal::Dword(0), RegVal::Dword(1)),
        ],
        side_effect: None,
    },
    TweakDef {
        id: "drive-letters-first",
        name: "Буква диска перед названием",
        description: "Показывает диски в формате «(C:) Локальный диск» для более удобной навигации.",
        category: Category::Explorer,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: true,
        requires_reboot: false,
        off_label: "В конце",
        on_label: "В начале",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer", "ShowDriveLettersFirst", RegVal::Dword(4), RegVal::Dword(0))],
        side_effect: None,
    },

    // ==================== PERFORMANCE & GAMING (13) ====================
    TweakDef {
        id: "game-mode-on",
        name: "Игровой режим Windows (Game Mode)",
        description: "Приоритизирует ресурсы CPU и приостанавливает фоновую активность обновлений во время игр.",
        category: Category::Performance,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Выключен",
        on_label: "Включён",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\GameBar", "AutoGameModeEnabled", RegVal::Dword(1), RegVal::Dword(0))],
        side_effect: None,
    },
    TweakDef {
        id: "hags-on",
        name: "Аппаратное планирование GPU (HAGS)",
        description: "Переносит управление видеопамятью на планировщик GPU (требует поддерживаемый драйвер и перезагрузку).",
        category: Category::Performance,
        os: OsTarget::All,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "Выключено",
        on_label: "Включено",
        ops: &[op(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Control\\GraphicsDrivers", "HwSchMode", RegVal::Dword(2), RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "gamedvr-off",
        name: "Отключить GameDVR и запись Xbox",
        description: "Выключает фоновую запись геймплея и оверлей GameDVR, снижая микрофризы в играх.",
        category: Category::Performance,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Включён",
        on_label: "Отключён",
        ops: &[
            op(Hive::HKCU, "System\\GameConfigStore", "GameDVR_Enabled", RegVal::Dword(0), RegVal::Dword(1)),
            op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\GameDVR", "AppCaptureEnabled", RegVal::Dword(0), RegVal::Dword(1)),
            op(Hive::HKLM, "SOFTWARE\\Policies\\Microsoft\\Windows\\GameDVR", "AllowGameDVR", RegVal::Dword(0), RegVal::Dword(1)),
        ],
        side_effect: None,
    },
    TweakDef {
        id: "menu-delay-fast",
        name: "Моментальный отклик меню (20 мс)",
        description: "Уменьшает стандартную задержку открытия вложенных меню с 400 мс до 20 мс.",
        category: Category::Performance,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "400 мс",
        on_label: "20 мс",
        ops: &[op(Hive::HKCU, "Control Panel\\Desktop", "MenuShowDelay", RegVal::Sz("20"), RegVal::Sz("400"))],
        side_effect: None,
    },
    TweakDef {
        id: "mouse-accel-off",
        name: "Отключить ускорение мыши (1:1)",
        description: "Убирает нелинейную акселерацию указателя для точного позиционирования в играх и работе.",
        category: Category::Performance,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "С ускорением",
        on_label: "Точно 1:1",
        ops: &[
            op(Hive::HKCU, "Control Panel\\Mouse", "MouseSpeed", RegVal::Sz("0"), RegVal::Sz("1")),
            op(Hive::HKCU, "Control Panel\\Mouse", "MouseThreshold1", RegVal::Sz("0"), RegVal::Sz("6")),
            op(Hive::HKCU, "Control Panel\\Mouse", "MouseThreshold2", RegVal::Sz("0"), RegVal::Sz("10")),
        ],
        side_effect: None,
    },
    TweakDef {
        id: "power-throttling-off",
        name: "Отключить троттлинг питания CPU",
        description: "Запрещает Windows искусственно снижать частоту ядер для фоновых задач (для настольных ПК).",
        category: Category::Performance,
        os: OsTarget::All,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "Включён",
        on_label: "Отключён",
        ops: &[op(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Control\\Power\\PowerThrottling", "PowerThrottlingOff", RegVal::Dword(1), RegVal::Dword(0))],
        side_effect: None,
    },
    TweakDef {
        id: "mmcss-gaming",
        name: "Снять сетевой и системный троттлинг MMCSS",
        description: "Отдаёт 100% процессорного квантования активным мультимедиа/играм и убирает лимит пакетов.",
        category: Category::Performance,
        os: OsTarget::All,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "По умолчанию",
        on_label: "Максимум",
        ops: &[
            op(Hive::HKLM, "SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Multimedia\\SystemProfile", "SystemResponsiveness", RegVal::Dword(0), RegVal::Dword(20)),
            op(Hive::HKLM, "SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Multimedia\\SystemProfile", "NetworkThrottlingIndex", RegVal::Dword(0xFFFF_FFFF), RegVal::Dword(10)),
        ],
        side_effect: None,
    },
    TweakDef {
        id: "gpu-priority-high",
        name: "Высокий приоритет планировщика для игр",
        description: "Повышает приоритет GPU и потоков CPU в профиле Multimedia\\Tasks\\Games.",
        category: Category::Performance,
        os: OsTarget::All,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "Обычный",
        on_label: "Высокий",
        ops: &[
            op(Hive::HKLM, "SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Multimedia\\SystemProfile\\Tasks\\Games", "GPU Priority", RegVal::Dword(8), RegVal::Dword(2)),
            op(Hive::HKLM, "SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Multimedia\\SystemProfile\\Tasks\\Games", "Priority", RegVal::Dword(6), RegVal::Dword(2)),
            op(Hive::HKLM, "SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Multimedia\\SystemProfile\\Tasks\\Games", "Scheduling Category", RegVal::Sz("High"), RegVal::Sz("Medium")),
        ],
        side_effect: None,
    },
    TweakDef {
        id: "startup-delay-off",
        name: "Убрать задержку автозагрузки",
        description: "Обнуляет 10-секундную паузу Windows перед стартом пользовательских программ автозагрузки.",
        category: Category::Performance,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "С паузой",
        on_label: "0 мс",
        ops: &[op_del(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Serialize", "StartupDelayInMSec", RegVal::Dword(0))],
        side_effect: None,
    },
    TweakDef {
        id: "fast-service-shutdown",
        name: "Быстрое завершение служб при выключении",
        description: "Сокращает таймаут ожидания зависших служб при выключении или перезагрузке до 2 секунд.",
        category: Category::Performance,
        os: OsTarget::All,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "5000 мс",
        on_label: "2000 мс",
        ops: &[op(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Control", "WaitToKillServiceTimeout", RegVal::Sz("2000"), RegVal::Sz("5000"))],
        side_effect: None,
    },
    TweakDef {
        id: "background-apps-off",
        name: "Запретить фоновые UWP-приложения",
        description: "Не позволяет приложениям из Microsoft Store работать в фоне, освобождая RAM и CPU.",
        category: Category::Performance,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Разрешены",
        on_label: "Запрещены",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\BackgroundAccessApplications", "GlobalUserDisabled", RegVal::Dword(1), RegVal::Dword(0))],
        side_effect: None,
    },
    TweakDef {
        id: "full-screen-opt-off",
        name: "Отключить полноэкранную оптимизацию",
        description: "Отключает DWM-оптимизацию полноэкранных игр, снижая задержку вывода кадра в старых DX-играх.",
        category: Category::Performance,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Включена",
        on_label: "Отключена",
        ops: &[
            op(Hive::HKCU, "System\\GameConfigStore", "GameDVR_FSEBehaviorMode", RegVal::Dword(2), RegVal::Dword(0)),
            op(Hive::HKCU, "System\\GameConfigStore", "GameDVR_HonorUserFSEBehaviorMode", RegVal::Dword(1), RegVal::Dword(0)),
        ],
        side_effect: None,
    },
    TweakDef {
        id: "high-perf-power",
        name: "Схема питания «Высокая производительность»",
        description: "Активирует схему электропитания High Performance вместо стандартной сбалансированной.",
        category: Category::Performance,
        os: OsTarget::All,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Сбалансированная",
        on_label: "Высокая",
        ops: &[op(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Control\\Power\\User\\PowerSchemes", "ActivePowerScheme", RegVal::Sz("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"), RegVal::Sz("381b4222-f694-41f0-9685-ff5bb260df2e"))],
        side_effect: Some(SideEffect::HighPerfPower),
    },

    // ==================== MEMORY & STORAGE (8) ====================
    TweakDef {
        id: "disable-paging-exec",
        name: "Удерживать ядро и драйверы в RAM",
        description: "DisablePagingExecutive: не выгружает код ядра и драйверов в файл подкачки (рекомендуется при 8+ ГБ RAM).",
        category: Category::Memory,
        os: OsTarget::All,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "Выгрузка в swap",
        on_label: "Всегда в RAM",
        ops: &[op(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Control\\Session Manager\\Memory Management", "DisablePagingExecutive", RegVal::Dword(1), RegVal::Dword(0))],
        side_effect: None,
    },
    TweakDef {
        id: "large-system-cache",
        name: "Большой системный кэш в памяти",
        description: "Выделяет больше доступной RAM под кэширование дисковых операций и метаданных.",
        category: Category::Memory,
        os: OsTarget::All,
        risk: RiskLevel::Advanced,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "Стандарт",
        on_label: "Расширенный",
        ops: &[op(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Control\\Session Manager\\Memory Management", "LargeSystemCache", RegVal::Dword(1), RegVal::Dword(0))],
        side_effect: None,
    },
    TweakDef {
        id: "clear-pagefile-shutdown",
        name: "Очищать файл подкачки при выключении",
        description: "Обнуляет pagefile.sys при завершении работы для безопасности данных (замедляет выключение).",
        category: Category::Memory,
        os: OsTarget::All,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "Выключено",
        on_label: "Очищать",
        ops: &[op(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Control\\Session Manager\\Memory Management", "ClearPageFileAtShutdown", RegVal::Dword(1), RegVal::Dword(0))],
        side_effect: None,
    },
    TweakDef {
        id: "ntfs-memory-usage-high",
        name: "Увеличенный кэш пула NTFS в RAM",
        description: "Повышает порог выгружаемого пула памяти для ускорения работы с тысячами мелких файлов.",
        category: Category::Memory,
        os: OsTarget::All,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "Базовый (1)",
        on_label: "Расширенный (2)",
        ops: &[op(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Control\\FileSystem", "NtfsMemoryUsage", RegVal::Dword(2), RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "ntfs-8dot3-off",
        name: "Отключить короткие имена 8.3 на NTFS",
        description: "Ускоряет создание и перечисление файлов, не генерируя устаревшие DOS-имена 8.3.",
        category: Category::Memory,
        os: OsTarget::All,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "Создаются",
        on_label: "Отключены",
        ops: &[op(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Control\\FileSystem", "NtfsDisable8dot3NameCreation", RegVal::Dword(1), RegVal::Dword(0))],
        side_effect: None,
    },
    TweakDef {
        id: "prefetch-ssd-off",
        name: "Отключить Prefetch/Superfetch (для SSD)",
        description: "Снижает лишние операции предзагрузки на быстрых NVMe/SSD накопителях.",
        category: Category::Memory,
        os: OsTarget::All,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "Включён",
        on_label: "Отключён",
        ops: &[
            op(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Control\\Session Manager\\Memory Management\\PrefetchParameters", "EnablePrefetcher", RegVal::Dword(0), RegVal::Dword(3)),
            op(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Control\\Session Manager\\Memory Management\\PrefetchParameters", "EnableSuperfetch", RegVal::Dword(0), RegVal::Dword(3)),
        ],
        side_effect: None,
    },
    TweakDef {
        id: "hibernation-off",
        name: "Отключить гибернацию (удалить hiberfil.sys)",
        description: "Освобождает несколько гигабайт на системном диске. Убирает режим «Гибернация» и Fast Startup.",
        category: Category::Memory,
        os: OsTarget::All,
        risk: RiskLevel::Advanced,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Включена",
        on_label: "Отключена",
        ops: &[
            op(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Control\\Power", "HibernateEnabled", RegVal::Dword(0), RegVal::Dword(1)),
            op(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Control\\Power", "HibernateEnabledDefault", RegVal::Dword(0), RegVal::Dword(1)),
        ],
        side_effect: Some(SideEffect::Hibernation),
    },
    TweakDef {
        id: "storage-sense-on",
        name: "Включить «Контроль памяти» (Storage Sense)",
        description: "Автоматически очищает временные файлы системы и старые файлы корзины.",
        category: Category::Memory,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Выключен",
        on_label: "Включён",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\StorageSense\\Parameters\\StoragePolicy", "01", RegVal::Dword(1), RegVal::Dword(0))],
        side_effect: None,
    },

    // ==================== PRIVACY & TELEMETRY (14) ====================
    TweakDef {
        id: "advertising-id-off",
        name: "Отключить рекламный идентификатор",
        description: "Запрещает приложениям использовать уникальный рекламный ID для таргетинга рекламы.",
        category: Category::Privacy,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Включён",
        on_label: "Отключён",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\AdvertisingInfo", "Enabled", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "tailored-exp-off",
        name: "Отключить персональные советы",
        description: "Запрещает Microsoft формировать персонализированные рекомендации на основе диагностических данных.",
        category: Category::Privacy,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Включены",
        on_label: "Отключены",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "telemetry-minimal",
        name: "Минимальная телеметрия (AllowTelemetry = 0)",
        description: "Ограничивает отправку телеметрии Windows политикой минимально необходимого уровня.",
        category: Category::Privacy,
        os: OsTarget::All,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "Полная (3)",
        on_label: "Минимум (0)",
        ops: &[op(Hive::HKLM, "SOFTWARE\\Policies\\Microsoft\\Windows\\DataCollection", "AllowTelemetry", RegVal::Dword(0), RegVal::Dword(3))],
        side_effect: None,
    },
    TweakDef {
        id: "feedback-freq-off",
        name: "Отключить запросы отзывов Windows",
        description: "Убирает всплывающие окна с предложением оценить работу Windows.",
        category: Category::Privacy,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "По запросу",
        on_label: "Никогда",
        ops: &[op_del(Hive::HKCU, "Software\\Microsoft\\Siuf\\Rules", "NumberOfSIUFInPeriod", RegVal::Dword(0))],
        side_effect: None,
    },
    TweakDef {
        id: "app-diag-off",
        name: "Запретить доступ к диагностике приложений",
        description: "Запрещает приложениям собирать диагностические сведения о других установленных программах.",
        category: Category::Privacy,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Разрешено",
        on_label: "Запрещено",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\CapabilityAccessManager\\ConsentStore\\appDiagnostics", "Value", RegVal::Sz("Deny"), RegVal::Sz("Allow"))],
        side_effect: None,
    },
    TweakDef {
        id: "activity-history-off",
        name: "Отключить журнал активности",
        description: "Запрещает Windows собирать и синхронизировать историю открытых приложений и документов.",
        category: Category::Privacy,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Включён",
        on_label: "Отключён",
        ops: &[
            op(Hive::HKLM, "SOFTWARE\\Policies\\Microsoft\\Windows\\System", "EnableActivityFeed", RegVal::Dword(0), RegVal::Dword(1)),
            op(Hive::HKLM, "SOFTWARE\\Policies\\Microsoft\\Windows\\System", "PublishUserActivities", RegVal::Dword(0), RegVal::Dword(1)),
        ],
        side_effect: None,
    },
    TweakDef {
        id: "cloud-clipboard-off",
        name: "Запретить облачный буфер обмена",
        description: "Блокирует отправку содержимого буфера обмена между устройствами через облако Microsoft.",
        category: Category::Privacy,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Разрешён",
        on_label: "Локально",
        ops: &[op(Hive::HKLM, "SOFTWARE\\Policies\\Microsoft\\Windows\\System", "AllowCrossDeviceClipboard", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "soft-landing-off",
        name: "Отключить подсказки и советы Windows",
        description: "Убирает системные советы по новым функциям и напоминания.",
        category: Category::Privacy,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Включены",
        on_label: "Отключены",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager", "SoftLandingEnabled", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "suggested-apps-off",
        name: "Отключить рекомендации приложений",
        description: "Выключает рекламные предложения приложений в системе и меню «Пуск».",
        category: Category::Privacy,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Включены",
        on_label: "Отключены",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager", "SystemPaneSuggestionsEnabled", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "start-tips-off",
        name: "Убрать рекламу контента в «Пуск»",
        description: "Отключает рекламный контент SubscribedContent-338389 в меню «Пуск».",
        category: Category::Privacy,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Включена",
        on_label: "Отключена",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager", "SubscribedContent-338389Enabled", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "silent-apps-off",
        name: "Запретить тихую автоустановку приложений",
        description: "Блокирует автоматическую установку продвигаемых приложений Store в фоне.",
        category: Category::Privacy,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Разрешена",
        on_label: "Запрещена",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager", "SilentInstalledAppsEnabled", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "wer-off",
        name: "Отключить отчёты об ошибках (WER)",
        description: "Отключает отправку дампов и сведений о сбоях приложений в Microsoft.",
        category: Category::Privacy,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Включены",
        on_label: "Отключены",
        ops: &[op(Hive::HKLM, "SOFTWARE\\Policies\\Microsoft\\Windows\\Windows Error Reporting", "Disabled", RegVal::Dword(1), RegVal::Dword(0))],
        side_effect: None,
    },
    TweakDef {
        id: "win11-copilot-policy-off",
        name: "Отключить Windows Copilot политикой (Win 11)",
        description: "Полностью выключает интеграцию Windows Copilot на уровне групповой политики.",
        category: Category::Privacy,
        os: OsTarget::Win11,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: true,
        requires_reboot: false,
        off_label: "Разрешён",
        on_label: "Отключён",
        ops: &[
            op(Hive::HKLM, "SOFTWARE\\Policies\\Microsoft\\Windows\\WindowsCopilot", "TurnOffWindowsCopilot", RegVal::Dword(1), RegVal::Dword(0)),
            op(Hive::HKCU, "Software\\Policies\\Microsoft\\Windows\\WindowsCopilot", "TurnOffWindowsCopilot", RegVal::Dword(1), RegVal::Dword(0)),
        ],
        side_effect: None,
    },
    TweakDef {
        id: "win11-recall-off",
        name: "Отключить Windows Recall (Win 11)",
        description: "Запрещает сохранение и анализ снимков экрана функцией Windows Recall политикой WindowsAI.",
        category: Category::Privacy,
        os: OsTarget::Win11,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Разрешён",
        on_label: "Запрещён",
        ops: &[op(Hive::HKLM, "SOFTWARE\\Policies\\Microsoft\\Windows\\WindowsAI", "DisableAIDataAnalysis", RegVal::Dword(1), RegVal::Dword(0))],
        side_effect: None,
    },

    // ==================== NETWORK & SYSTEM (9) ====================
    TweakDef {
        id: "delivery-opt-off",
        name: "Запретить P2P-раздачу обновлений Windows",
        description: "Отключает отправку файлов обновлений с вашего ПК на другие компьютеры в интернете.",
        category: Category::Network,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "P2P включён",
        on_label: "Только HTTP (0)",
        ops: &[op(Hive::HKLM, "SOFTWARE\\Policies\\Microsoft\\Windows\\DeliveryOptimization", "DODownloadMode", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "qos-reserve-off",
        name: "Снять системный резерв 20% QoS",
        description: "Убирает политику резервирования полосы пропускания пакетным планировщиком QoS.",
        category: Category::Network,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "По умолчанию",
        on_label: "Резерв 0%",
        ops: &[op_del(Hive::HKLM, "SOFTWARE\\Policies\\Microsoft\\Windows\\Psched", "NonBestEffortLimit", RegVal::Dword(0))],
        side_effect: None,
    },
    TweakDef {
        id: "wu-no-auto-reboot",
        name: "Без автоперезагрузки после обновлений",
        description: "Запрещает Windows Update принудительно перезагружать ПК, пока вы работаете за ним.",
        category: Category::Network,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Разрешена",
        on_label: "Запрещена",
        ops: &[op(Hive::HKLM, "SOFTWARE\\Policies\\Microsoft\\Windows\\WindowsUpdate\\AU", "NoAutoRebootWithLoggedOnUsers", RegVal::Dword(1), RegVal::Dword(0))],
        side_effect: None,
    },
    TweakDef {
        id: "sticky-keys-off",
        name: "Отключить диалог «Залипание клавиш»",
        description: "Убирает всплывающее окно при пятикратном нажатии Shift в играх и редакторах.",
        category: Category::Network,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Включён",
        on_label: "Отключён",
        ops: &[op(Hive::HKCU, "Control Panel\\Accessibility\\StickyKeys", "Flags", RegVal::Sz("506"), RegVal::Sz("510"))],
        side_effect: None,
    },
    TweakDef {
        id: "verbose-status-on",
        name: "Подробные статусы загрузки и входа",
        description: "Показывает точные этапы запуска служб и завершения работы вместо общего «Подождите».",
        category: Category::Network,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Обычный",
        on_label: "Подробный",
        ops: &[op(Hive::HKLM, "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Policies\\System", "VerboseStatus", RegVal::Dword(1), RegVal::Dword(0))],
        side_effect: None,
    },
    TweakDef {
        id: "numlock-startup",
        name: "Включать Num Lock при входе",
        description: "Активирует цифровой блок клавиатуры сразу при загрузке профиля пользователя.",
        category: Category::Network,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Выкл.",
        on_label: "Вкл.",
        ops: &[op(Hive::HKCU, "Control Panel\\Keyboard", "InitialKeyboardIndicators", RegVal::Sz("2"), RegVal::Sz("0"))],
        side_effect: None,
    },
    TweakDef {
        id: "bsod-no-autoreboot",
        name: "Не перезагружать при синем экране (BSOD)",
        description: "Оставляет экран с кодом ошибки при критическом сбое, чтобы можно было прочитать причину.",
        category: Category::Network,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Авторебут",
        on_label: "Пауза на BSOD",
        ops: &[op(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Control\\CrashControl", "AutoReboot", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "network-ipv4-prefer",
        name: "Приоритет IPv4 над IPv6",
        description: "Устанавливает приоритет IPv4 для уменьшения задержек DNS у провайдеров без полноценного IPv6.",
        category: Category::Network,
        os: OsTarget::All,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "IPv6 приоритет",
        on_label: "IPv4 приоритет",
        ops: &[op(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Services\\Tcpip6\\Parameters", "DisabledComponents", RegVal::Dword(0x20), RegVal::Dword(0))],
        side_effect: None,
    },
    TweakDef {
        id: "win10-aero-shake-off",
        name: "Отключить сворачивание встряхиванием (Win 10)",
        description: "Запрещает Aero Shake сворачивать все остальные окна при случайном встряхивании заголовка.",
        category: Category::Network,
        os: OsTarget::Win10,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: true,
        requires_reboot: false,
        off_label: "Включён",
        on_label: "Отключён",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "DisallowShaking", RegVal::Dword(1), RegVal::Dword(0))],
        side_effect: None,
    },

    // ==================== R4: EXPLORER (+5) ====================
    TweakDef {
        id: "explorer-no-folder-sniff",
        name: "Отключить автоопределение типа папок",
        description: "Запрещает Проводнику менять шаблон столбцов и вида в зависимости от содержимого (Музыка/Фото/Документы), ускоряя открытие папок.",
        category: Category::Explorer,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: true,
        requires_reboot: false,
        off_label: "Авто",
        on_label: "Отключено",
        ops: &[op_del(Hive::HKCU, "Software\\Classes\\Local Settings\\Software\\Microsoft\\Windows\\Shell\\Bags\\AllFolders\\Shell", "FolderType", RegVal::Sz("NotSpecified"))],
        side_effect: None,
    },
    TweakDef {
        id: "explorer-sync-ads-off",
        name: "Отключить рекламу и уведомления OneDrive в Проводнике",
        description: "Убирает встроенные рекламные баннеры поставщика синхронизации OneDrive и Microsoft 365 в окнах Проводника.",
        category: Category::Explorer,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: true,
        requires_reboot: false,
        off_label: "Показаны",
        on_label: "Отключены",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "ShowSyncProviderNotifications", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "search-highlights-off",
        name: "Отключить Search Highlights (картинки и тренды в поиске)",
        description: "Убирает иллюстрации, новости и подборки Bing из панели поиска Windows 10/11.",
        category: Category::Explorer,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: true,
        requires_reboot: false,
        off_label: "Включены",
        on_label: "Отключены",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\SearchSettings", "IsDynamicSearchBoxEnabled", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "win32-long-paths",
        name: "Включить длинные пути (>260 символов)",
        description: "Снимает ограничение MAX_PATH (260 символов) на уровне Win32/NTFS для поддерживаемых приложений, сборок и архивов.",
        category: Category::Explorer,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "Лимит 260",
        on_label: "Без лимита",
        ops: &[op(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Control\\FileSystem", "LongPathsEnabled", RegVal::Dword(1), RegVal::Dword(0))],
        side_effect: None,
    },
    TweakDef {
        id: "autoplay-off-all",
        name: "Отключить AutoPlay/AutoRun для всех дисков и USB",
        description: "Блокирует автоматический запуск программ и диалоги автовоспроизведения при подключении флешек, карт памяти и дисков.",
        category: Category::Explorer,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "По умолчанию",
        on_label: "Отключён",
        ops: &[op_del(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer", "NoDriveTypeAutoRun", RegVal::Dword(0xFF))],
        side_effect: None,
    },

    // ==================== R4: TASKBAR (+5) ====================
    TweakDef {
        id: "win11-start-iris-off",
        name: "Отключить рекламные рекомендации Iris в «Пуск» (Win 11)",
        description: "Убирает продвигаемые приложения и рекламные подсказки из меню «Пуск» Windows 11.",
        category: Category::Taskbar,
        os: OsTarget::Win11,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Включены",
        on_label: "Отключены",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "Start_IrisRecommendations", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "win11-start-hide-recommended",
        name: "Скрыть блок «Рекомендуем» в «Пуск» (Win 11 Pro+)",
        description: "⚠ Внимание: скрывает весь раздел «Рекомендуем» политикой Explorer (действует на редакциях Pro/Enterprise/Education; в Home может игнорироваться). Исходное состояние сохраняется в memory.mts.",
        category: Category::Taskbar,
        os: OsTarget::Win11,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: true,
        requires_reboot: false,
        off_label: "Показан",
        on_label: "Скрыт",
        ops: &[op_del(Hive::HKLM, "SOFTWARE\\Policies\\Microsoft\\Windows\\Explorer", "HideRecommendedSection", RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "lockscreen-tips-off",
        name: "Отключить советы и Spotlight-оверлей на экране блокировки",
        description: "Убирает всплывающие факты, советы и рекламные оверлеи Microsoft на экране блокировки.",
        category: Category::Taskbar,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Включены",
        on_label: "Отключены",
        ops: &[
            op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager", "RotatingLockScreenOverlayEnabled", RegVal::Dword(0), RegVal::Dword(1)),
            op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager", "SubscribedContent-338387Enabled", RegVal::Dword(0), RegVal::Dword(1)),
        ],
        side_effect: None,
    },
    TweakDef {
        id: "settings-ads-off",
        name: "Отключить подсказки и рекомендации в «Параметрах»",
        description: "Выключает рекламные блоки и советы сервисов Microsoft внутри приложения «Параметры».",
        category: Category::Taskbar,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Включены",
        on_label: "Отключены",
        ops: &[
            op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager", "SubscribedContent-338393Enabled", RegVal::Dword(0), RegVal::Dword(1)),
            op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager", "SubscribedContent-353694Enabled", RegVal::Dword(0), RegVal::Dword(1)),
            op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager", "SubscribedContent-353696Enabled", RegVal::Dword(0), RegVal::Dword(1)),
        ],
        side_effect: None,
    },
    TweakDef {
        id: "win11-snap-flyout-off",
        name: "Отключить всплывающую сетку Snap на кнопке «Развернуть»",
        description: "Убирает панель выбора макетов Snap при наведении курсора на кнопку разворачивания окна (Win+Z продолжает работать).",
        category: Category::Taskbar,
        os: OsTarget::Win11,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Показана",
        on_label: "Отключена",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "EnableSnapAssistFlyout", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },

    // ==================== R4: PERFORMANCE (+6) ====================
    TweakDef {
        id: "gamebar-nexus-off",
        name: "Запретить запуск Xbox Game Bar кнопкой контроллера",
        description: "Предотвращает случайное открытие Xbox Game Bar при нажатии центральной кнопки Xbox/Nexus на геймпаде.",
        category: Category::Performance,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Разрешён",
        on_label: "Запрещён",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\GameBar", "UseNexusForGameBarEnabled", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "win11-global-timer-res",
        name: "Глобальное разрешение таймера Windows 11 (1 мс)",
        description: "⚠ Внимание: включает глобальный high-res системный таймер между процессами (может слегка повысить энергопотребление на ноутбуках). Требуется перезагрузка; снимок сохраняется в memory.mts.",
        category: Category::Performance,
        os: OsTarget::Win11,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "По процессам",
        on_label: "Глобально",
        ops: &[op_del(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Control\\Session Manager\\kernel", "GlobalTimerResolutionRequests", RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "dwm-mpo-off",
        name: "Отключить Multi-Plane Overlay (MPO) против мерцания",
        description: "⚠ Внимание: отключает аппаратные плоскости композиции DWM (OverlayTestMode=5). Помогает от чёрных экранов/мерцания в играх и браузерах, но может немного увеличить задержку композиции; требуется перезагрузка.",
        category: Category::Performance,
        os: OsTarget::All,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "Включён",
        on_label: "Отключён",
        ops: &[op_del(Hive::HKLM, "SOFTWARE\\Microsoft\\Windows\\Dwm", "OverlayTestMode", RegVal::Dword(5))],
        side_effect: None,
    },
    TweakDef {
        id: "usb-selective-suspend-off",
        name: "Отключить выборочную приостановку USB (1000+ Гц)",
        description: "⚠ Внимание: запрещает драйверу USB переводить порты в энергосбережение (повышает автономный расход батареи на ноутбуках, но устраняет лаги мыши/клавиатуры/ЦАП). Требуется перезагрузка.",
        category: Category::Performance,
        os: OsTarget::All,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "Авто",
        on_label: "Отключена",
        ops: &[op(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Services\\USB", "DisableSelectiveSuspend", RegVal::Dword(1), RegVal::Dword(0))],
        side_effect: None,
    },
    TweakDef {
        id: "fast-startup-off",
        name: "Отключить «Быстрый запуск» (Fast Startup)",
        description: "Выключает гибридное завершение работы (HiberbootEnabled=0), обеспечивая чистую инициализацию ядра и драйверов при каждом включении.",
        category: Category::Performance,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "Включён",
        on_label: "Отключён",
        ops: &[op(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Control\\Session Manager\\Power", "HiberbootEnabled", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "win32-priority-foreground",
        name: "Оптимизация кванта CPU для активного окна (0x26)",
        description: "⚠ Внимание: задаёт Win32PrioritySeparation=0x26 (короткий переменный квант с высоким бустом активного окна). Может незначительно снизить пропускную способность тяжёлого фонового рендеринга; требуется перезагрузка.",
        category: Category::Performance,
        os: OsTarget::All,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "Стандарт (2)",
        on_label: "Приоритет (0x26)",
        ops: &[op(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Control\\PriorityControl", "Win32PrioritySeparation", RegVal::Dword(0x26), RegVal::Dword(2))],
        side_effect: None,
    },

    // ==================== R4: PRIVACY (+5) ====================
    TweakDef {
        id: "consumer-features-off",
        name: "Запретить автоустановку промо-приложений (CloudContent)",
        description: "Блокирует автоматическую загрузку и установку спонсорских UWP-игр и приложений Microsoft при создании профиля и обновлениях.",
        category: Category::Privacy,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Разрешены",
        on_label: "Запрещены",
        ops: &[op_del(Hive::HKLM, "SOFTWARE\\Policies\\Microsoft\\Windows\\CloudContent", "DisableWindowsConsumerFeatures", RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "ink-typing-telemetry-off",
        name: "Отключить сбор данных рукописного ввода и печати",
        description: "Запрещает Windows собирать словарь вводимого текста и образцы рукописного ввода для облачной персонализации.",
        category: Category::Privacy,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Разрешён",
        on_label: "Отключён",
        ops: &[
            op(Hive::HKCU, "Software\\Microsoft\\InputPersonalization", "RestrictImplicitInkCollection", RegVal::Dword(1), RegVal::Dword(0)),
            op(Hive::HKCU, "Software\\Microsoft\\InputPersonalization", "RestrictImplicitTextCollection", RegVal::Dword(1), RegVal::Dword(0)),
            op(Hive::HKLM, "SOFTWARE\\Policies\\Microsoft\\InputPersonalization", "AllowInputPersonalization", RegVal::Dword(0), RegVal::Dword(1)),
        ],
        side_effect: None,
    },
    TweakDef {
        id: "experimentation-off",
        name: "Запретить A/B-эксперименты и скрытые тесты Microsoft",
        description: "Отключает участие системы в удалённом включении экспериментальных функций (EnableConfigFlighting=0; в некоторых сценариях Home может игнорироваться).",
        category: Category::Privacy,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Разрешены",
        on_label: "Запрещены",
        ops: &[op_del(Hive::HKLM, "SOFTWARE\\Policies\\Microsoft\\Windows\\PreviewBuilds", "EnableConfigFlighting", RegVal::Dword(0))],
        side_effect: None,
    },
    TweakDef {
        id: "edge-bloat-off",
        name: "Отключить Edge Startup Boost, фон и боковую панель",
        description: "Отключает фоновую предзагрузку Microsoft Edge, работу расширений в фоне, боковую панель Copilot/Hubs и приветственный экран.",
        category: Category::Privacy,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "По умолчанию",
        on_label: "Отключено",
        ops: &[
            op_del(Hive::HKLM, "SOFTWARE\\Policies\\Microsoft\\Edge", "StartupBoostEnabled", RegVal::Dword(0)),
            op_del(Hive::HKLM, "SOFTWARE\\Policies\\Microsoft\\Edge", "BackgroundModeEnabled", RegVal::Dword(0)),
            op_del(Hive::HKLM, "SOFTWARE\\Policies\\Microsoft\\Edge", "HubsSidebarEnabled", RegVal::Dword(0)),
            op_del(Hive::HKLM, "SOFTWARE\\Policies\\Microsoft\\Edge", "HideFirstRunExperience", RegVal::Dword(1)),
        ],
        side_effect: None,
    },
    TweakDef {
        id: "win11-recall-policy-full",
        name: "Полная блокировка Windows Recall политикой DisableRecall",
        description: "Устанавливает официальную групповую политику DisableRecall=1, полностью запрещающую службу снимков экрана Recall в Windows 11.",
        category: Category::Privacy,
        os: OsTarget::Win11,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "По умолчанию",
        on_label: "Заблокирован",
        ops: &[op_del(Hive::HKLM, "SOFTWARE\\Policies\\Microsoft\\Windows\\WindowsAI", "DisableRecall", RegVal::Dword(1))],
        side_effect: None,
    },

    // ==================== R4: NETWORK (+2) ====================
    TweakDef {
        id: "llmnr-off",
        name: "Отключить уязвимый протокол LLMNR",
        description: "Отключает многоадресное разрешение локальных имён LLMNR (EnableMulticast=0) для защиты от спуфинга учётных данных; в редких домашних сетях без DNS может повлиять на поиск устройств по коротким именам.",
        category: Category::Network,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Включён",
        on_label: "Отключён",
        ops: &[op_del(Hive::HKLM, "SOFTWARE\\Policies\\Microsoft\\Windows NT\\DNSClient", "EnableMulticast", RegVal::Dword(0))],
        side_effect: None,
    },
    TweakDef {
        id: "nagle-tcp-nodelay",
        name: "Отключить алгоритм Нейгла на всех активных адаптерах",
        description: "⚠ Внимание: устанавливает TcpAckFrequency=1, TcpNoDelay=1 и TcpDelAckTicks=0 для каждого активного сетевого интерфейса; снижает задержку пакетов в онлайн-играх, но увеличивает число ACK-пакетов. Требуется перезагрузка; исходные параметры каждого адаптера сохраняются в memory.mts.",
        category: Category::Network,
        os: OsTarget::All,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "По умолчанию",
        on_label: "Без задержки",
        ops: &[],
        side_effect: Some(SideEffect::TcpNoDelayAllNics),
    },

    // ==================== R4: SERVICES, TASKS & FEATURES (+12) ====================
    TweakDef {
        id: "svc-diagtrack-off",
        name: "Служба телеметрии (DiagTrack)",
        description: "⚠ Внимание: останавливает и переводит в Disabled службу Connected User Experiences and Telemetry (DiagTrack). Может повлиять на диагностику сбоев и участие в программе Windows Insider; исходный режим сохраняется в memory.mts.",
        category: Category::Services,
        os: OsTarget::All,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Активна",
        on_label: "Отключена",
        ops: &[],
        side_effect: Some(SideEffect::ServiceControl {
            services: &["DiagTrack"],
            default_start: 2,
            default_delayed: false,
            stop_on_enable: true,
            start_on_restore: true,
        }),
    },
    TweakDef {
        id: "svc-dmwappush-off",
        name: "Служба маршрутизации WAP Push (dmwappushservice)",
        description: "⚠ Внимание: отключает службу телеметрии/маршрутизации WAP Push (используется в MDM-сценариях и диагностике). Исходный режим (Start и DelayedAutoStart) сохраняется в memory.mts.",
        category: Category::Services,
        os: OsTarget::All,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Активна",
        on_label: "Отключена",
        ops: &[],
        side_effect: Some(SideEffect::ServiceControl {
            services: &["dmwappushservice"],
            default_start: 3,
            default_delayed: true,
            stop_on_enable: true,
            start_on_restore: false,
        }),
    },
    TweakDef {
        id: "svc-sysmain-off",
        name: "Служба предзагрузки SysMain (Superfetch)",
        description: "⚠ Внимание: останавливает и отключает службу SysMain; рекомендуется только для быстрых NVMe/SSD (на HDD запуск часто используемых программ может замедлиться). Исходный режим сохраняется в memory.mts.",
        category: Category::Services,
        os: OsTarget::All,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Активна",
        on_label: "Отключена",
        ops: &[],
        side_effect: Some(SideEffect::ServiceControl {
            services: &["SysMain"],
            default_start: 2,
            default_delayed: false,
            stop_on_enable: true,
            start_on_restore: true,
        }),
    },
    TweakDef {
        id: "svc-wsearch-off",
        name: "Служба индексации Windows Search (WSearch)",
        description: "⚠ ПРОДВИНУТЫЙ РИСК: полностью останавливает службу индексации Windows Search; поиск файлов в Проводнике, меню «Пуск» и Outlook станет заметно медленнее. Исходный режим (включая DelayedAutoStart) сохраняется в memory.mts.",
        category: Category::Services,
        os: OsTarget::All,
        risk: RiskLevel::Advanced,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Активна",
        on_label: "Отключена",
        ops: &[],
        side_effect: Some(SideEffect::ServiceControl {
            services: &["WSearch"],
            default_start: 2,
            default_delayed: true,
            stop_on_enable: true,
            start_on_restore: true,
        }),
    },
    TweakDef {
        id: "svc-mapsbroker-off",
        name: "Служба диспетчера карт (MapsBroker)",
        description: "⚠ Внимание: отключает фоновую службу загрузки автономных карт Windows Maps (MapsBroker); приложение «Карты» не сможет обновлять оффлайн-карты в фоне. Исходный режим сохраняется в memory.mts.",
        category: Category::Services,
        os: OsTarget::All,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Активна",
        on_label: "Отключена",
        ops: &[],
        side_effect: Some(SideEffect::ServiceControl {
            services: &["MapsBroker"],
            default_start: 2,
            default_delayed: true,
            stop_on_enable: true,
            start_on_restore: false,
        }),
    },
    TweakDef {
        id: "svc-xbox-off",
        name: "Службы Xbox Live (4 службы)",
        description: "⚠ ПРОДВИНУТЫЙ РИСК: отключает 4 службы Xbox Live (XblAuthManager, XblGameSave, XboxNetApiSvc, XboxGipSvc); перестанут работать приложение Xbox, авторизация в играх Microsoft Store/Game Pass, облачные сохранения и беспроводной адаптер Xbox. Исходное состояние всех служб сохраняется в memory.mts.",
        category: Category::Services,
        os: OsTarget::All,
        risk: RiskLevel::Advanced,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Активны",
        on_label: "Отключены",
        ops: &[],
        side_effect: Some(SideEffect::ServiceControl {
            services: &["XblAuthManager", "XblGameSave", "XboxNetApiSvc", "XboxGipSvc"],
            default_start: 3,
            default_delayed: false,
            stop_on_enable: true,
            start_on_restore: false,
        }),
    },
    TweakDef {
        id: "svc-wersvc-off",
        name: "Служба отчётов об ошибках (WerSvc)",
        description: "⚠ Внимание: отключает службу Windows Error Reporting (WerSvc); система перестанет автоматически собирать минидампы и отчёты о падении программ. Исходный режим сохраняется в memory.mts.",
        category: Category::Services,
        os: OsTarget::All,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Активна",
        on_label: "Отключена",
        ops: &[],
        side_effect: Some(SideEffect::ServiceControl {
            services: &["WerSvc"],
            default_start: 3,
            default_delayed: false,
            stop_on_enable: true,
            start_on_restore: false,
        }),
    },
    TweakDef {
        id: "task-compat-appraiser-off",
        name: "Задача Compatibility Appraiser (CompatTelRunner)",
        description: "⚠ Внимание: отключает задачи планировщика Microsoft Compatibility Appraiser / Exp, вызывающие сканирование диска CompatTelRunner.exe; может влиять на предварительную проверку совместимости крупных обновлений Windows. Исходное состояние сохраняется в memory.mts.",
        category: Category::Services,
        os: OsTarget::All,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Включена",
        on_label: "Отключена",
        ops: &[],
        side_effect: Some(SideEffect::ScheduledTask {
            paths: &[
                r"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser",
                r"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser Exp",
            ],
        }),
    },
    TweakDef {
        id: "task-program-data-updater-off",
        name: "Задача телеметрии ProgramDataUpdater",
        description: "⚠ Внимание: отключает задачу планировщика ProgramDataUpdater, собирающую сведения об установленных программах для телеметрии совместимости. Исходное состояние сохраняется в memory.mts.",
        category: Category::Services,
        os: OsTarget::All,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Включена",
        on_label: "Отключена",
        ops: &[],
        side_effect: Some(SideEffect::ScheduledTask {
            paths: &[r"\Microsoft\Windows\Application Experience\ProgramDataUpdater"],
        }),
    },
    TweakDef {
        id: "task-ceip-off",
        name: "Задачи CEIP (Consolidator и UsbCeip)",
        description: "⚠ Внимание: отключает задачи программы улучшения качества ПО (CEIP Consolidator и UsbCeip) в Планировщике заданий. Исходное состояние сохраняется в memory.mts.",
        category: Category::Services,
        os: OsTarget::All,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Включены",
        on_label: "Отключены",
        ops: &[],
        side_effect: Some(SideEffect::ScheduledTask {
            paths: &[
                r"\Microsoft\Windows\Customer Experience Improvement Program\Consolidator",
                r"\Microsoft\Windows\Customer Experience Improvement Program\UsbCeip",
            ],
        }),
    },
    TweakDef {
        id: "task-siuf-dmclient-off",
        name: "Задача опросов обратной связи (DmClient)",
        description: "⚠ Внимание: отключает задачу планировщика DmClient, отвечающую за фоновую подготовку системных опросов и запросов отзывов. Исходное состояние сохраняется в memory.mts.",
        category: Category::Services,
        os: OsTarget::All,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Включена",
        on_label: "Отключена",
        ops: &[],
        side_effect: Some(SideEffect::ScheduledTask {
            paths: &[r"\Microsoft\Windows\Feedback\Siuf\DmClient"],
        }),
    },
    TweakDef {
        id: "comp-recall-feature-off",
        name: "Компонент Windows Recall (DISM)",
        description: "⚠ ПРОДВИНУТЫЙ РИСК: отключает системный компонент Windows Recall через DISM (потребуется перезагрузка); функция Recall станет полностью недоступна до отката через memory.mts.",
        category: Category::Services,
        os: OsTarget::Win11,
        risk: RiskLevel::Advanced,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "Установлен",
        on_label: "Отключён",
        ops: &[],
        side_effect: Some(SideEffect::WindowsFeature {
            feature_name: "Recall",
            cbs_package_prefix: "UserExperience-Recall-Package~",
        }),
    },
    // ==================== DRIVER & KERNEL LOW-LATENCY BOOST (+8) ====================
    TweakDef {
        id: "drv-gpu-mpo-off",
        name: "Отключить Multi-Plane Overlay (MPO) видеодрайвера",
        description: "Фикс на уровне DWM/драйвера NVIDIA и AMD: устраняет микрофризы, чёрные мерцания и просадки frame-time. Внимание: при редких конфликтах DRM-контента параметр легко откатить.",
        category: Category::Performance,
        os: OsTarget::All,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "MPO по умолчанию",
        on_label: "MPO отключён (без фризов)",
        ops: &[op(Hive::HKLM, "SOFTWARE\\Microsoft\\Windows\\Dwm", "OverlayTestMode", RegVal::Dword(5), RegVal::Dword(0))],
        side_effect: None,
    },
    TweakDef {
        id: "drv-win32-priority-sep",
        name: "Приоритет планировщика CPU (Win32PrioritySeparation 0x26)",
        description: "Переключает кванты времени планировщика ядра на короткие переменные интервалы с приоритетом активного окна/игры (снижает input lag).",
        category: Category::Performance,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Стандарт (2)",
        on_label: "Буст отклика (0x26)",
        ops: &[op(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Control\\PriorityControl", "Win32PrioritySeparation", RegVal::Dword(38), RegVal::Dword(2))],
        side_effect: None,
    },
    TweakDef {
        id: "drv-kernel-distribute-timers",
        name: "Балансировка аппаратных таймеров ядра (DistributeTimers)",
        description: "Распределяет системные таймерные прерывания по всем логическим ядрам CPU вместо перегрузки Core 0. Внимание: изменение требует перезагрузки.",
        category: Category::Performance,
        os: OsTarget::All,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "По умолчанию",
        on_label: "Балансировка включена",
        ops: &[op(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Control\\Session Manager\\kernel", "DistributeTimers", RegVal::Dword(1), RegVal::Dword(0))],
        side_effect: None,
    },
    TweakDef {
        id: "drv-gpu-tdr-delay",
        name: "Стабилизация GPU драйвера под нагрузкой (TdrDelay = 10s)",
        description: "Увеличивает таймаут восстановления видеодрайвера DXGI с 2 до 10 секунд, предотвращая вылеты тяжёлых игр и рендера при пиковых спайках.",
        category: Category::Performance,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "2 сек (стандарт)",
        on_label: "10 сек (стабильный)",
        ops: &[
            op(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Control\\GraphicsDrivers", "TdrDelay", RegVal::Dword(10), RegVal::Dword(2)),
            op(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Control\\GraphicsDrivers", "TdrDdiDelay", RegVal::Dword(10), RegVal::Dword(5)),
        ],
        side_effect: None,
    },
    TweakDef {
        id: "drv-power-coalescing-off",
        name: "Отключить группировку таймеров питания (Timer Coalescing)",
        description: "Запрещает ядру объединять и откладывать таймеры пробуждения CPU (CoalescingTimerInterval = 0) ради минимальных DPC-задержек. Внимание: немного повышает энергопотребление на ноутбуках.",
        category: Category::Performance,
        os: OsTarget::All,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "Группировка вкл",
        on_label: "Без задержки таймеров",
        ops: &[op(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Control\\Session Manager\\Power", "CoalescingTimerInterval", RegVal::Dword(0), RegVal::Dword(30))],
        side_effect: None,
    },
    TweakDef {
        id: "drv-usb-selective-suspend-off",
        name: "Запретить засыпание USB-портов (мышь 1000+ Hz / аудио)",
        description: "Отключает Selective Suspend на уровне драйвера USB-шины — исключает микролаги игровой мыши и треск USB-гарнитур.",
        category: Category::Performance,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "Энергосбережение",
        on_label: "Макс. стабильность USB",
        ops: &[op(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Services\\USB", "DisableSelectiveSuspend", RegVal::Dword(1), RegVal::Dword(0))],
        side_effect: None,
    },
    TweakDef {
        id: "drv-mmcss-audio-priority",
        name: "Низкая задержка аудиодрайвера и MMCSS (Pro Audio)",
        description: "Настраивает системный планировщик MMCSS для аудиопотока в реальном времени без хрипов и срывов DPC.",
        category: Category::Performance,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Стандарт",
        on_label: "Приоритет Pro Audio",
        ops: &[
            op(Hive::HKLM, "SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Multimedia\\SystemProfile\\Tasks\\Pro Audio", "Priority", RegVal::Dword(1), RegVal::Dword(1)),
            op(Hive::HKLM, "SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Multimedia\\SystemProfile\\Tasks\\Pro Audio", "GPU Priority", RegVal::Dword(8), RegVal::Dword(8)),
            op(Hive::HKLM, "SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Multimedia\\SystemProfile\\Tasks\\Pro Audio", "Scheduling Category", RegVal::Sz("High"), RegVal::Sz("Medium")),
            op(Hive::HKLM, "SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Multimedia\\SystemProfile\\Tasks\\Pro Audio", "SFIO Priority", RegVal::Sz("High"), RegVal::Sz("Normal")),
        ],
        side_effect: None,
    },
    TweakDef {
        id: "drv-gpu-preemption-off",
        name: "Отключить лишнюю выгрузку GPU-контекста (EnablePreemption = 0)",
        description: "Снижает накладные расходы планировщика видеодрайвера на частое переключение 3D-пакетов. ПРОДВИНУТЫЙ РИСК: меняет поведение планировщика GPU на уровне драйвера и требует перезагрузки.",
        category: Category::Performance,
        os: OsTarget::All,
        risk: RiskLevel::Advanced,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "Выгрузка вкл (1)",
        on_label: "Сниженные статтеры (0)",
        ops: &[op(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Control\\GraphicsDrivers\\Scheduler", "EnablePreemption", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },

    // ==================== R5: INTERNET & NETWORK (+16) ====================
    TweakDef {
        id: "net-dns-negative-cache-off",
        name: "Не кэшировать ошибки DNS (MaxNegativeCacheTtl = 0)",
        description: "Запрещает Windows запоминать неудачные DNS-ответы — сайты быстрее восстанавливаются после обрыва интернета, смены Wi-Fi или VPN.",
        category: Category::Network,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Кэш ошибок вкл",
        on_label: "Без кэша ошибок (0)",
        ops: &[op_del(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Services\\Dnscache\\Parameters", "MaxNegativeCacheTtl", RegVal::Dword(0))],
        side_effect: None,
    },
    TweakDef {
        id: "net-dns-cache-ttl-boost",
        name: "Увеличить кэш DNS до 24 часов (MaxCacheTtl = 86400)",
        description: "Удерживает успешные DNS-записи дольше, снижая число повторных запросов к DNS-серверу при открытии часто посещаемых сайтов.",
        category: Category::Network,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "По умолчанию",
        on_label: "Кэш 24 часа",
        ops: &[op_del(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Services\\Dnscache\\Parameters", "MaxCacheTtl", RegVal::Dword(86400))],
        side_effect: None,
    },
    TweakDef {
        id: "net-dns-soa-negative-off",
        name: "Не кэшировать сбои SOA-записей DNS",
        description: "Устанавливает MaxSOACacheEntryTtlLimit = 0, чтобы сбои авторитетных DNS-записей не тормозили повторное подключение.",
        category: Category::Network,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "По умолчанию",
        on_label: "Без кэша SOA-сбоев",
        ops: &[op_del(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Services\\Dnscache\\Parameters", "MaxSOACacheEntryTtlLimit", RegVal::Dword(0))],
        side_effect: None,
    },
    TweakDef {
        id: "net-dns-multicast-mdns-off",
        name: "Отключить фоновый опрос mDNS (EnableMDNS = 0)",
        description: "Убирает лишние широковещательные запросы multicast DNS в локальной сети (если не используете поиск устройств по .local именам).",
        category: Category::Network,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Включён",
        on_label: "Отключён (0)",
        ops: &[op_del(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Services\\Dnscache\\Parameters", "EnableMDNS", RegVal::Dword(0))],
        side_effect: None,
    },
    TweakDef {
        id: "net-tcp-max-user-port",
        name: "Расширить пул исходящих TCP-портов (MaxUserPort = 65534)",
        description: "Внимание: увеличивает максимальный номер клиентского TCP-порта до 65534 — полезно при большом числе одновременных соединений (браузеры, P2P, игры). Требуется перезагрузка.",
        category: Category::Network,
        os: OsTarget::All,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "По умолчанию",
        on_label: "До 65534 портов",
        ops: &[op_del(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Services\\Tcpip\\Parameters", "MaxUserPort", RegVal::Dword(65534))],
        side_effect: None,
    },
    TweakDef {
        id: "net-tcp-timed-wait-delay",
        name: "Ускорить освобождение закрытых TCP-портов (30 сек)",
        description: "Внимание: сокращает ожидание TIME_WAIT (TcpTimedWaitDelay = 30), быстрее возвращая закрытые порты в работу при активном веб-сёрфинге и скачиваниях. Требуется перезагрузка.",
        category: Category::Network,
        os: OsTarget::All,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "По умолчанию",
        on_label: "30 секунд",
        ops: &[op_del(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Services\\Tcpip\\Parameters", "TcpTimedWaitDelay", RegVal::Dword(30))],
        side_effect: None,
    },
    TweakDef {
        id: "net-tcp-default-ttl-64",
        name: "Установить стандартный TTL пакетов = 64",
        description: "Внимание: меняет системный DefaultTTL со 128 на 64 (как в Linux/macOS и мобильных ОС) — иногда помогает со стабильностью маршрутизации и при раздаче интернета. Требуется перезагрузка.",
        category: Category::Network,
        os: OsTarget::All,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "По умолчанию (128)",
        on_label: "TTL = 64",
        ops: &[op_del(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Services\\Tcpip\\Parameters", "DefaultTTL", RegVal::Dword(64))],
        side_effect: None,
    },
    TweakDef {
        id: "net-tcp-enable-pmtu",
        name: "Включить автоподбор размера пакета (PMTU Discovery)",
        description: "Включает EnablePMTUDiscovery = 1 для автоматического определения оптимального MTU маршрута и уменьшения фрагментации пакетов.",
        category: Category::Network,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "По умолчанию",
        on_label: "PMTU вкл (1)",
        ops: &[op_del(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Services\\Tcpip\\Parameters", "EnablePMTUDiscovery", RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "net-tcp-sack-on",
        name: "Выборочное подтверждение пакетов TCP (SackOpts = 1)",
        description: "Гарантирует включение Selective ACK — при потере одного пакета пересылается только он, а не вся серия данных.",
        category: Category::Network,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "По умолчанию",
        on_label: "SACK вкл (1)",
        ops: &[op_del(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Services\\Tcpip\\Parameters", "SackOpts", RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "net-tcp-rfc1323-timestamps",
        name: "Масштабирование окна TCP (Tcp1323Opts = 1)",
        description: "Включает расширенное окно TCP (Window Scaling по RFC 1323) для более высокой пропускной способности на быстрых каналах с пингом.",
        category: Category::Network,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "По умолчанию",
        on_label: "Window Scaling (1)",
        ops: &[op_del(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Services\\Tcpip\\Parameters", "Tcp1323Opts", RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "net-tcp-max-syn-retrans",
        name: "Ускорить повтор при сбое TCP-подключения (= 2)",
        description: "Внимание: уменьшает TcpMaxConnectRetransmissions до 2, чтобы недоступные серверы не подвешивали соединение на десятки секунд. На очень слабом 3G/Wi-Fi возможны ранние таймауты.",
        category: Category::Network,
        os: OsTarget::All,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "По умолчанию",
        on_label: "2 повтора",
        ops: &[op_del(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Services\\Tcpip\\Parameters", "TcpMaxConnectRetransmissions", RegVal::Dword(2))],
        side_effect: None,
    },
    TweakDef {
        id: "net-tcp-max-data-retrans",
        name: "Быстрый сброс зависших TCP-сессий (= 3)",
        description: "Внимание: ограничивает TcpMaxDataRetransmissions значением 3 для более быстрого обнаружения обрыва связи. При нестабильном радиоканале может чаще разрывать долгие сессии.",
        category: Category::Network,
        os: OsTarget::All,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "По умолчанию",
        on_label: "3 повтора",
        ops: &[op_del(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Services\\Tcpip\\Parameters", "TcpMaxDataRetransmissions", RegVal::Dword(3))],
        side_effect: None,
    },
    TweakDef {
        id: "net-netbios-node-type-p",
        name: "Без широковещательного NetBIOS (P-node)",
        description: "Переводит NetBT в режим P-node (NodeType = 2), сокращая лишний фоновый трафик и задержки разрешения имён в локальной сети.",
        category: Category::Network,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "По умолчанию",
        on_label: "P-node (2)",
        ops: &[op_del(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Services\\NetBT\\Parameters", "NodeType", RegVal::Dword(2))],
        side_effect: None,
    },
    TweakDef {
        id: "net-lanman-keepconn-fast",
        name: "Удержать кэш сетевых папок (KeepConn = 600)",
        description: "Поддерживает соединение с сетевыми ресурсами и NAS до 600 секунд без повторного долгого переподключения.",
        category: Category::Network,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "По умолчанию",
        on_label: "600 секунд",
        ops: &[op_del(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Services\\LanmanWorkstation\\Parameters", "KeepConn", RegVal::Dword(600))],
        side_effect: None,
    },
    TweakDef {
        id: "net-wifi-sense-off",
        name: "Отключить Wi-Fi Sense и автоподключение OEM",
        description: "Выключает AutoConnectAllowedOEM, предотвращая автоматическое подключение к открытым хот-спотам и фоновый обмен данными сетей.",
        category: Category::Network,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Разрешено",
        on_label: "Отключено (0)",
        ops: &[op(Hive::HKLM, "SOFTWARE\\Microsoft\\WcmSvc\\wifinetworkmanager\\config", "AutoConnectAllowedOEM", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "net-wininet-max-connections",
        name: "Больше параллельных HTTP-запросов (WinInet = 10)",
        description: "Повышает MaxConnectionsPerServer и MaxConnectionsPer1_0Server до 10 для системных компонентов Windows, апдейтеров и лаунчеров на базе WinInet.",
        category: Category::Network,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "По умолчанию",
        on_label: "До 10 потоков",
        ops: &[
            op_del(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Internet Settings", "MaxConnectionsPerServer", RegVal::Dword(10)),
            op_del(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Internet Settings", "MaxConnectionsPer1_0Server", RegVal::Dword(10)),
        ],
        side_effect: None,
    },

    // ==================== R5: EXTRA SYSTEM, UI, EXPLORER, PRIVACY (+12) ====================
    TweakDef {
        id: "exp-nav-expand-to-current",
        name: "Автораскрытие дерева папок в Проводнике",
        description: "Боковая панель Проводника автоматически разворачивается до текущей открытой папки — быстрее ориентироваться в глубоких каталогах.",
        category: Category::Explorer,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Выкл.",
        on_label: "Автораскрытие",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "NavPaneExpandToCurrentFolder", RegVal::Dword(1), RegVal::Dword(0))],
        side_effect: None,
    },
    TweakDef {
        id: "exp-separate-process",
        name: "Окна Проводника в отдельном процессе",
        description: "Изолирует окна папок от оболочки панели задач — зависание одного окна Проводника не уронит рабочий стол и меню «Пуск».",
        category: Category::Explorer,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: true,
        requires_reboot: false,
        off_label: "Общий процесс",
        on_label: "Отдельный процесс",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "SeparateProcess", RegVal::Dword(1), RegVal::Dword(0))],
        side_effect: None,
    },
    TweakDef {
        id: "exp-no-thumbs-db",
        name: "Не создавать Thumbs.db в сетевых папках",
        description: "Запрещает Проводнику оставлять скрытые файлы кэша эскизов в общих и сетевых каталогах (ускоряет удаление и синхронизацию).",
        category: Category::Explorer,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Создавать",
        on_label: "Не создавать",
        ops: &[op_del(Hive::HKCU, "Software\\Policies\\Microsoft\\Windows\\Explorer", "DisableThumbsDBOnNetworkFolders", RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "exp-disable-low-disk-warning",
        name: "Отключить уведомления о нехватке места на диске",
        description: "Убирает регулярные фоновые проверки и всплывающие предупреждения, когда на разделе осталось мало свободного места.",
        category: Category::Explorer,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: true,
        requires_reboot: false,
        off_label: "Показывать",
        on_label: "Скрывать",
        ops: &[op_del(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer", "NoLowDiskSpaceChecks", RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "tb-disable-balloon-tips",
        name: "Отключить старые подсказки-облачка в трее",
        description: "Убирает отвлекающие всплывающие подсказки области уведомлений (EnableBalloonTips = 0).",
        category: Category::Taskbar,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: true,
        requires_reboot: false,
        off_label: "Включены",
        on_label: "Отключены",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "EnableBalloonTips", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "tb-no-taskbar-animations",
        name: "Отключить анимации панели задач",
        description: "Делает открытие превью, перетаскивание и переключение иконок на панели задач мгновенными без лишней плавности.",
        category: Category::Taskbar,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: true,
        requires_reboot: false,
        off_label: "С анимацией",
        on_label: "Мгновенно",
        ops: &[op(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "TaskbarAnimations", RegVal::Dword(0), RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "app-cursor-blink-fast",
        name: "Ускорить мигание текстового курсора (350 мс)",
        description: "Уменьшает задержку мигания курсора ввода с 530 мс до 350 мс для более отзывчивого набора текста.",
        category: Category::Appearance,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "530 мс",
        on_label: "350 мс",
        ops: &[op(Hive::HKCU, "Control Panel\\Desktop", "CursorBlinkRate", RegVal::Sz("350"), RegVal::Sz("530"))],
        side_effect: None,
    },
    TweakDef {
        id: "app-alt-tab-classic",
        name: "Быстрый классический Alt+Tab (без превью)",
        description: "Переключает Alt+Tab на лёгкую сетку иконок Windows XP/классики — срабатывает мгновенно даже при высокой нагрузке на GPU.",
        category: Category::Appearance,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: true,
        requires_reboot: false,
        off_label: "Современный",
        on_label: "Классический",
        ops: &[op_del(Hive::HKCU, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer", "AltTabSettings", RegVal::Dword(1))],
        side_effect: None,
    },
    TweakDef {
        id: "perf-wait-to-kill-app-fast",
        name: "Быстрое закрытие программ при выключении (2 сек)",
        description: "Сокращает WaitToKillAppTimeout до 2000 мс и включает AutoEndTasks, чтобы ПК не зависал на «Закрытие приложений» при выходе.",
        category: Category::Performance,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Ожидание 20 сек",
        on_label: "Закрывать за 2 сек",
        ops: &[
            op(Hive::HKCU, "Control Panel\\Desktop", "WaitToKillAppTimeout", RegVal::Sz("2000"), RegVal::Sz("20000")),
            op(Hive::HKCU, "Control Panel\\Desktop", "AutoEndTasks", RegVal::Sz("1"), RegVal::Sz("0")),
        ],
        side_effect: None,
    },
    TweakDef {
        id: "perf-hung-app-timeout-fast",
        name: "Быстрее определять зависшие окна (1.5 сек)",
        description: "Снижает HungAppTimeout до 1500 мс — система быстрее помечает зависшее приложение как «Не отвечает» и даёт его закрыть.",
        category: Category::Performance,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: false,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Стандарт (5 сек)",
        on_label: "Быстро (1.5 сек)",
        ops: &[op(Hive::HKCU, "Control Panel\\Desktop", "HungAppTimeout", RegVal::Sz("1500"), RegVal::Sz("5000"))],
        side_effect: None,
    },
    TweakDef {
        id: "mem-disable-last-access-ntfs",
        name: "Отключить обновление Last Access в NTFS",
        description: "Внимание: отключает лишнюю запись даты последнего чтения каждого файла на SSD/HDD (NtfsDisableLastAccessUpdate), снижая мелкие операции записи. Редким программам резервного копирования эта метка может понадобиться.",
        category: Category::Memory,
        os: OsTarget::All,
        risk: RiskLevel::Moderate,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: true,
        off_label: "По умолчанию",
        on_label: "Отключено",
        ops: &[op(Hive::HKLM, "SYSTEM\\CurrentControlSet\\Control\\FileSystem", "NtfsDisableLastAccessUpdate", RegVal::Dword(0x8000_0001), RegVal::Dword(0x8000_0002))],
        side_effect: None,
    },
    TweakDef {
        id: "priv-location-off",
        name: "Отключить системную геолокацию Windows",
        description: "Запрещает приложениям и службам Windows запрашивать местоположение устройства через глобальную политику DisableLocation.",
        category: Category::Privacy,
        os: OsTarget::All,
        risk: RiskLevel::Safe,
        requires_admin: true,
        restart_explorer: false,
        requires_reboot: false,
        off_label: "Разрешена",
        on_label: "Заблокирована",
        ops: &[op_del(Hive::HKLM, "SOFTWARE\\Policies\\Microsoft\\Windows\\LocationAndSensors", "DisableLocation", RegVal::Dword(1))],
        side_effect: None,
    },
];

pub fn find_tweak(id: &str) -> Option<&'static TweakDef> {
    TWEAKS.iter().find(|t| t.id == id)
}

// ==================== R4 SIDE-EFFECT HELPERS ====================

const CBS_PACKAGE_INDEX: &str =
    "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Component Based Servicing\\PackageIndex";
const CBS_PACKAGES: &str =
    "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Component Based Servicing\\Packages";

pub fn parse_task_xml_enabled(bytes: &[u8]) -> bool {
    let xml = if bytes.starts_with(&[0xFF, 0xFE]) {
        let units: Vec<u16> = bytes[2..]
            .chunks_exact(2)
            .map(|c| u16::from_le_bytes([c[0], c[1]]))
            .collect();
        String::from_utf16_lossy(&units)
    } else if bytes.starts_with(&[0xFE, 0xFF]) {
        let units: Vec<u16> = bytes[2..]
            .chunks_exact(2)
            .map(|c| u16::from_be_bytes([c[0], c[1]]))
            .collect();
        String::from_utf16_lossy(&units)
    } else if bytes.len() >= 4 && bytes[1] == 0 && bytes[3] == 0 {
        let units: Vec<u16> = bytes
            .chunks_exact(2)
            .map(|c| u16::from_le_bytes([c[0], c[1]]))
            .collect();
        String::from_utf16_lossy(&units)
    } else {
        let clean = bytes.strip_prefix(&[0xEF, 0xBB, 0xBF]).unwrap_or(bytes);
        String::from_utf8_lossy(clean).into_owned()
    };

    let lower = xml.to_ascii_lowercase();
    let scope = match (lower.find("<settings"), lower.find("</settings>")) {
        (Some(s), Some(e)) if s < e => &lower[s..e],
        _ => lower.as_str(),
    };
    let compact: String = scope.chars().filter(|c| !c.is_whitespace()).collect();
    !compact.contains("<enabled>false</enabled>")
}

fn task_file_path(task_path: &str) -> std::path::PathBuf {
    let win_dir = std::env::var("SystemRoot").unwrap_or_else(|_| "C:\\Windows".to_string());
    let rel = task_path.trim_start_matches(['\\', '/']);
    std::path::PathBuf::from(win_dir)
        .join("System32")
        .join("Tasks")
        .join(rel)
}

pub fn read_task_enabled_fast(task_path: &str) -> Result<Option<bool>, String> {
    let fp = task_file_path(task_path);
    match std::fs::read(&fp) {
        Ok(bytes) => Ok(Some(parse_task_xml_enabled(&bytes))),
        Err(e) if e.kind() == std::io::ErrorKind::NotFound => Ok(None),
        Err(e) if e.kind() == std::io::ErrorKind::PermissionDenied => {
            let (code, stdout, _) = run_cmd_capture("schtasks.exe", &["/Query", "/TN", task_path, "/XML"])?;
            if code == 0 {
                Ok(Some(parse_task_xml_enabled(stdout.as_bytes())))
            } else {
                Ok(None)
            }
        }
        Err(_) => Ok(None),
    }
}

pub fn read_task_enabled_for_snapshot(task_path: &str) -> Result<TaskBaselineEntry, String> {
    if let Some(enabled) = read_task_enabled_fast(task_path)? {
        return Ok(TaskBaselineEntry {
            task_path: task_path.to_string(),
            existed: true,
            was_enabled: enabled,
        });
    }
    let (code, stdout, _) = run_cmd_capture("schtasks.exe", &["/Query", "/TN", task_path, "/XML"])?;
    if code == 0 {
        Ok(TaskBaselineEntry {
            task_path: task_path.to_string(),
            existed: true,
            was_enabled: parse_task_xml_enabled(stdout.as_bytes()),
        })
    } else {
        Ok(TaskBaselineEntry {
            task_path: task_path.to_string(),
            existed: false,
            was_enabled: false,
        })
    }
}

pub fn apply_task_change(task_path: &str, enable: bool) -> Result<(), String> {
    let flag = if enable { "/Enable" } else { "/Disable" };
    let (code, stdout, stderr) =
        run_cmd_capture("schtasks.exe", &["/Change", "/TN", task_path, flag])?;
    if code == 0 {
        return Ok(());
    }
    let detail = if !stderr.is_empty() {
        stderr
    } else if !stdout.is_empty() {
        stdout
    } else {
        format!("код {code}")
    };
    Err(format!(
        "schtasks /Change /TN \"{task_path}\" {flag} завершился с ошибкой ({code}): {detail}"
    ))
}

pub fn parse_dism_feature_state(output: &str) -> Option<String> {
    for line in output.lines() {
        let trimmed = line.trim();
        if let Some(rest) = trimmed.strip_prefix("State :") {
            let val = rest.trim();
            let norm = match val {
                "Enabled" => "Enabled",
                "Disabled" => "Disabled",
                "Disable Pending" => "DisablePending",
                "Enable Pending" => "EnablePending",
                "Disabled with Payload Removed" => "DisabledWithPayloadRemoved",
                other => other,
            };
            return Some(norm.to_string());
        }
    }
    None
}

pub fn query_dism_feature_state(feature_name: &str) -> Result<FeatureBaselineEntry, String> {
    let arg_feat = format!("/Featurename:{feature_name}");
    let (code, stdout, stderr) = run_cmd_capture(
        "Dism.exe",
        &["/Online", "/English", "/Get-Featureinfo", &arg_feat],
    )?;
    if code != 0 {
        let detail = if !stderr.is_empty() { stderr } else { stdout };
        return Err(format!(
            "DISM /Get-Featureinfo {feature_name} завершился с ошибкой ({code}): {detail}"
        ));
    }
    let state = parse_dism_feature_state(&stdout).unwrap_or_else(|| "Unknown".to_string());
    Ok(FeatureBaselineEntry {
        feature_name: feature_name.to_string(),
        existed: state != "Unknown" && state != "Absent",
        prior_state: state,
    })
}

pub fn apply_dism_feature(feature_name: &str, enable: bool) -> Result<(), String> {
    let action = if enable {
        "/Enable-Feature"
    } else {
        "/Disable-Feature"
    };
    let arg_feat = format!("/Featurename:{feature_name}");
    let (code, stdout, stderr) = run_cmd_capture(
        "Dism.exe",
        &["/Online", "/English", action, &arg_feat, "/NoRestart"],
    )?;
    if code == 0 || code == 3010 {
        Ok(())
    } else {
        let detail = if !stderr.is_empty() {
            stderr
        } else if !stdout.is_empty() {
            stdout
        } else {
            format!("код {code}")
        };
        Err(format!(
            "DISM {action} {feature_name} завершился с ошибкой ({code}): {detail}"
        ))
    }
}

fn scan_cbs_feature_fast(feature_name: &str, cbs_package_prefix: &str) -> (bool, i32) {
    let Ok(index_keys) = reg_enum_subkeys(HKEY_LOCAL_MACHINE, CBS_PACKAGE_INDEX) else {
        return (false, -1);
    };
    let matching: Vec<String> = index_keys
        .into_iter()
        .filter(|k| {
            k.starts_with(cbs_package_prefix) && !k.to_ascii_lowercase().contains("languagepack")
        })
        .collect();
    if matching.is_empty() {
        return (false, -1);
    }

    let mut found_installed = false;
    let mut found_disabled = false;

    for idx_key in matching {
        let full_idx = format!("{CBS_PACKAGE_INDEX}\\{idx_key}");
        let Ok(pkg_names) = reg_enum_value_names(HKEY_LOCAL_MACHINE, &full_idx) else {
            continue;
        };
        for pkg_name in pkg_names {
            if pkg_name.is_empty() {
                continue;
            }
            let pkg_path = format!("{CBS_PACKAGES}\\{pkg_name}");
            let Some(cur_state) = reg_read_u32(HKEY_LOCAL_MACHINE, &pkg_path, "CurrentState")
            else {
                continue;
            };
            if cur_state == 80 {
                continue;
            }
            let update_path = format!("{pkg_path}\\Updates");
            let upd_state = reg_read_u32(HKEY_LOCAL_MACHINE, &update_path, feature_name);

            if matches!(cur_state, 0 | 48 | 64) {
                found_disabled = true;
            } else if matches!(cur_state, 96 | 112 | 128) {
                if let Some(u) = upd_state {
                    if matches!(u, 0 | 48 | 64) {
                        found_disabled = true;
                    } else {
                        found_installed = true;
                    }
                } else {
                    found_installed = true;
                }
            }
        }
    }

    let state = match (found_disabled, found_installed) {
        (true, false) => 1,
        (false, true) => 0,
        _ => -1,
    };
    (true, state)
}

fn is_valid_nic_ip(val: &str) -> bool {
    let s = val.trim();
    !s.is_empty() && s != "0.0.0.0" && s != "127.0.0.1" && s != "::1"
}

fn has_active_ip_in_reg(hive: HKEY, path: &str, value_name: &str) -> bool {
    let Ok(Some((typ, bytes))) = reg_read(hive, path, value_name) else {
        return false;
    };
    if typ == REG_MULTI_SZ {
        decode_utf16_le_multi_sz(&bytes)
            .iter()
            .any(|ip| is_valid_nic_ip(ip))
    } else if typ == REG_SZ {
        is_valid_nic_ip(&decode_utf16_le_bytes(&bytes))
    } else {
        false
    }
}

pub fn enumerate_active_nic_paths(hive: HKEY, base_path: &str) -> Result<Vec<String>, String> {
    let subkeys = reg_enum_subkeys(hive, base_path)?;
    let mut active = Vec::new();
    for sub in subkeys {
        let full = format!("{base_path}\\{sub}");
        if has_active_ip_in_reg(hive, &full, "IPAddress")
            || has_active_ip_in_reg(hive, &full, "DhcpIPAddress")
        {
            active.push(full);
        }
    }
    Ok(active)
}

pub fn read_nic_nodelay_state(hive: HKEY, base_path: &str) -> i32 {
    let Ok(nics) = enumerate_active_nic_paths(hive, base_path) else {
        return -1;
    };
    if nics.is_empty() {
        return -1;
    }
    let mut all_on = true;
    let mut all_off = true;
    for nic in nics {
        let ack = reg_read_u32(hive, &nic, "TcpAckFrequency");
        let nodelay = reg_read_u32(hive, &nic, "TcpNoDelay");
        let ticks = reg_read_u32(hive, &nic, "TcpDelAckTicks");
        if !(ack == Some(1) && nodelay == Some(1) && ticks == Some(0)) {
            all_on = false;
        }
        if !(matches!(ack, None | Some(2))
            && matches!(nodelay, None | Some(0))
            && matches!(ticks, None | Some(2)))
        {
            all_off = false;
        }
    }
    if all_on {
        1
    } else if all_off {
        0
    } else {
        -1
    }
}

pub fn apply_nic_nodelay(hive: HKEY, base_path: &str, enable: bool) -> Result<(), String> {
    let nics = enumerate_active_nic_paths(hive, base_path)?;
    if nics.is_empty() {
        return Err("Активные сетевые адаптеры (Tcpip\\Parameters\\Interfaces) не найдены".to_string());
    }
    for nic in nics {
        if enable {
            reg_write(hive, &nic, "TcpAckFrequency", REG_DWORD, &1u32.to_le_bytes())?;
            reg_write(hive, &nic, "TcpNoDelay", REG_DWORD, &1u32.to_le_bytes())?;
            reg_write(hive, &nic, "TcpDelAckTicks", REG_DWORD, &0u32.to_le_bytes())?;
        } else {
            reg_delete_value(hive, &nic, "TcpAckFrequency")?;
            reg_delete_value(hive, &nic, "TcpNoDelay")?;
            reg_delete_value(hive, &nic, "TcpDelAckTicks")?;
        }
    }
    Ok(())
}

fn read_service_state(services: &[&str]) -> i32 {
    let mut found = 0usize;
    let mut all_on = true;
    let mut all_off = true;
    for &svc in services {
        let path = format!("SYSTEM\\CurrentControlSet\\Services\\{svc}");
        if !reg_key_exists(HKEY_LOCAL_MACHINE, &path) {
            continue;
        }
        found += 1;
        match reg_read_u32(HKEY_LOCAL_MACHINE, &path, "Start") {
            Some(4) => all_off = false,
            Some(_) => all_on = false,
            None => {
                all_on = false;
                all_off = false;
            }
        }
    }
    if found == 0 {
        return -1;
    }
    if all_on {
        1
    } else if all_off {
        0
    } else {
        -1
    }
}

fn apply_service_control(
    services: &[&str],
    enable: bool,
    default_start: u32,
    default_delayed: bool,
    stop_on_enable: bool,
) -> Result<(), String> {
    let mut any_found = false;
    for &svc in services {
        let path = format!("SYSTEM\\CurrentControlSet\\Services\\{svc}");
        if !reg_key_exists(HKEY_LOCAL_MACHINE, &path) {
            continue;
        }
        any_found = true;
        if enable {
            let (code, stdout, stderr) =
                run_cmd_capture("sc.exe", &["config", svc, "start=", "disabled"])?;
            if code == 1060 {
                continue;
            }
            if code != 0 {
                let detail = if !stderr.is_empty() { stderr } else { stdout };
                return Err(format!(
                    "sc config {svc} start= disabled завершился с ошибкой ({code}): {detail}"
                ));
            }
            if stop_on_enable {
                let (scode, s_out, s_err) = run_cmd_capture("sc.exe", &["stop", svc])?;
                // 0 = stopped/stopping, 1062 = not active, 1051/1052 = dependent services prevent immediate stop (Start=4 already set)
                if !matches!(scode, 0 | 1062 | 1051 | 1052) {
                    let detail = if !s_err.is_empty() { s_err } else { s_out };
                    return Err(format!(
                        "sc stop {svc} завершился с ошибкой ({scode}): {detail}"
                    ));
                }
            }
        } else {
            let mode = match (default_start, default_delayed) {
                (2, true) => "delayed-auto",
                (2, false) => "auto",
                (4, _) => "disabled",
                _ => "demand",
            };
            let (code, stdout, stderr) =
                run_cmd_capture("sc.exe", &["config", svc, "start=", mode])?;
            if code == 1060 {
                continue;
            }
            if code != 0 {
                let detail = if !stderr.is_empty() { stderr } else { stdout };
                return Err(format!(
                    "sc config {svc} start= {mode} завершился с ошибкой ({code}): {detail}"
                ));
            }
            if default_start == 2 {
                let (scode, _, _) = run_cmd_capture("sc.exe", &["start", svc])?;
                let _ = scode;
            }
        }
    }
    if !any_found {
        return Err("Целевые службы не найдены в этой редакции Windows".to_string());
    }
    Ok(())
}

pub fn apply_service_restore_scm(
    services: &[&str],
    entries: &[BaselineEntry],
    start_on_restore: bool,
) -> Result<(), String> {
    for &svc in services {
        let svc_path = format!("SYSTEM\\CurrentControlSet\\Services\\{svc}");
        let start_entry = entries
            .iter()
            .find(|e| e.path.eq_ignore_ascii_case(&svc_path) && e.value_name == "Start");
        let delayed_entry = entries.iter().find(|e| {
            e.path.eq_ignore_ascii_case(&svc_path) && e.value_name == "DelayedAutoStart"
        });

        let Some(se) = start_entry else {
            continue;
        };
        if !se.existed {
            continue;
        }
        let orig_start = crate::memory_file::from_hex(&se.data_hex)
            .ok()
            .filter(|b| b.len() >= 4)
            .map(|b| u32::from_le_bytes([b[0], b[1], b[2], b[3]]))
            .unwrap_or(3);
        let orig_delayed = delayed_entry
            .filter(|e| e.existed)
            .and_then(|e| crate::memory_file::from_hex(&e.data_hex).ok())
            .filter(|b| b.len() >= 4)
            .map(|b| u32::from_le_bytes([b[0], b[1], b[2], b[3]]) != 0)
            .unwrap_or(false);

        let mode = match (orig_start, orig_delayed) {
            (4, _) => "disabled",
            (2, true) => "delayed-auto",
            (2, false) => "auto",
            _ => "demand",
        };
        let (code, stdout, stderr) =
            run_cmd_capture("sc.exe", &["config", svc, "start=", mode])?;
        if code == 1060 {
            continue;
        }
        if code != 0 {
            let detail = if !stderr.is_empty() { stderr } else { stdout };
            return Err(format!(
                "Не удалось восстановить службу {svc} (код {code}): {detail}"
            ));
        }
        if start_on_restore && orig_start == 2 {
            let (scode, _, _) = run_cmd_capture("sc.exe", &["start", svc])?;
            let _ = scode;
        }
    }
    Ok(())
}

pub fn is_side_effect_compatible(effect: Option<SideEffect>) -> bool {
    match effect {
        None | Some(SideEffect::Hibernation) | Some(SideEffect::HighPerfPower) | Some(SideEffect::TcpNoDelayAllNics) => true,
        Some(SideEffect::ServiceControl { services, .. }) => services.iter().any(|svc| {
            let p = format!("SYSTEM\\CurrentControlSet\\Services\\{svc}");
            reg_key_exists(HKEY_LOCAL_MACHINE, &p)
        }),
        Some(SideEffect::ScheduledTask { paths }) => paths
            .iter()
            .any(|tp| matches!(read_task_enabled_fast(tp), Ok(Some(_)))),
        Some(SideEffect::WindowsFeature {
            feature_name,
            cbs_package_prefix,
        }) => scan_cbs_feature_fast(feature_name, cbs_package_prefix).0,
    }
}

pub fn read_tweak_state(t: &TweakDef) -> i32 {
    if t.ops.is_empty() {
        if let Some(effect) = t.side_effect {
            return match effect {
                SideEffect::ServiceControl { services, .. } => read_service_state(services),
                SideEffect::ScheduledTask { paths } => {
                    let mut found = 0usize;
                    let mut all_disabled = true;
                    let mut all_enabled = true;
                    for &tp in paths {
                        if let Ok(Some(enabled)) = read_task_enabled_fast(tp) {
                            found += 1;
                            if enabled {
                                all_disabled = false;
                            } else {
                                all_enabled = false;
                            }
                        }
                    }
                    if found == 0 {
                        -1
                    } else if all_disabled {
                        1
                    } else if all_enabled {
                        0
                    } else {
                        -1
                    }
                }
                SideEffect::WindowsFeature {
                    feature_name,
                    cbs_package_prefix,
                } => scan_cbs_feature_fast(feature_name, cbs_package_prefix).1,
                SideEffect::TcpNoDelayAllNics => {
                    read_nic_nodelay_state(HKEY_LOCAL_MACHINE, TCPIP_INTERFACES_PATH)
                }
                SideEffect::Hibernation | SideEffect::HighPerfPower => -1,
            };
        }
        return -1;
    }

    let mut all_on = true;
    let mut all_off = true;

    for op in t.ops {
        if op.probe_key_exists {
            let exists = reg_key_exists(op.hive.as_hkey(), op.path);
            let on_is_delete = matches!(op.on, RegAction::DeleteTree(_));
            if exists ^ on_is_delete {
                all_off = false;
            } else {
                all_on = false;
            }
            continue;
        }

        let current = match reg_read(op.hive.as_hkey(), op.path, op.name) {
            Ok(v) => v,
            Err(_) => return -1,
        };

        let matches_action = |act: RegAction| -> bool {
            match (act, &current) {
                (RegAction::Set(val), Some((typ, bytes))) => {
                    if t.side_effect
                        .is_some_and(|e| matches!(e, SideEffect::HighPerfPower))
                    {
                        if let (RegVal::Sz(expected), true) = (val, *typ == REG_SZ) {
                            let actual = decode_utf16_le_bytes(bytes);
                            let actual_norm =
                                actual.trim().trim_matches(|c| c == '{' || c == '}');
                            let expected_norm =
                                expected.trim().trim_matches(|c| c == '{' || c == '}');
                            return actual_norm.eq_ignore_ascii_case(expected_norm);
                        }
                    }
                    let (wt, wb) = val.encode();
                    *typ == wt && *bytes == wb
                }
                (RegAction::DeleteValue, None) => true,
                (RegAction::DeleteTree(tree_path), _) => !reg_key_exists(op.hive.as_hkey(), tree_path),
                _ => false,
            }
        };

        if !matches_action(op.on) {
            all_on = false;
        }
        if !matches_action(op.off) {
            all_off = false;
        }
    }

    if all_on {
        1
    } else if all_off {
        0
    } else {
        -1
    }
}

pub fn execute_tweak_ops(t: &TweakDef, enable: bool) -> Result<(), String> {
    if let Some(effect) = t.side_effect {
        match effect {
            SideEffect::Hibernation => {
                run_powercfg(&["/h", if enable { "off" } else { "on" }])?;
            }
            SideEffect::HighPerfPower => {
                let guid = if enable {
                    "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"
                } else {
                    "381b4222-f694-41f0-9685-ff5bb260df2e"
                };
                run_powercfg(&["/setactive", guid])?;
            }
            SideEffect::ServiceControl {
                services,
                default_start,
                default_delayed,
                stop_on_enable,
                ..
            } => {
                apply_service_control(
                    services,
                    enable,
                    default_start,
                    default_delayed,
                    stop_on_enable,
                )?;
            }
            SideEffect::ScheduledTask { paths } => {
                let mut changed = 0usize;
                for &tp in paths {
                    if matches!(read_task_enabled_fast(tp), Ok(Some(_))) {
                        apply_task_change(tp, !enable)?;
                        changed += 1;
                    }
                }
                if changed == 0 {
                    return Err("Целевые задачи планировщика не найдены в системе".to_string());
                }
            }
            SideEffect::WindowsFeature { feature_name, .. } => {
                apply_dism_feature(feature_name, !enable)?;
            }
            SideEffect::TcpNoDelayAllNics => {
                apply_nic_nodelay(HKEY_LOCAL_MACHINE, TCPIP_INTERFACES_PATH, enable)?;
            }
        }
    }

    for op in t.ops {
        let action = if enable { op.on } else { op.off };
        let hive = op.hive.as_hkey();
        match action {
            RegAction::Set(val) => {
                let (typ, bytes) = val.encode();
                reg_write(hive, op.path, op.name, typ, &bytes)?;
            }
            RegAction::DeleteValue => {
                reg_delete_value(hive, op.path, op.name)?;
            }
            RegAction::DeleteTree(tree_path) => {
                reg_delete_tree(hive, tree_path)?;
            }
        }
    }

    Ok(())
}

fn format_registry_path(t: &TweakDef) -> String {
    if let Some(o) = t.ops.first() {
        let prefix = match o.hive {
            Hive::HKCU => "HKCU",
            Hive::HKLM => "HKLM",
        };
        return if o.name.is_empty() {
            format!("{prefix}\\{}", o.path)
        } else {
            format!("{prefix}\\{}\\{}", o.path, o.name)
        };
    }

    match t.side_effect {
        Some(SideEffect::ServiceControl { services, .. }) if !services.is_empty() => {
            if services.len() > 1 {
                format!(
                    "HKLM\\SYSTEM\\CurrentControlSet\\Services\\{}\\Start (+{})",
                    services[0],
                    services.len() - 1
                )
            } else {
                format!(
                    "HKLM\\SYSTEM\\CurrentControlSet\\Services\\{}\\Start",
                    services[0]
                )
            }
        }
        Some(SideEffect::ScheduledTask { paths }) if !paths.is_empty() => {
            format!("TaskScheduler:{}", paths[0])
        }
        Some(SideEffect::WindowsFeature { feature_name, .. }) => {
            format!("DISM:\\Online\\Feature\\{feature_name}")
        }
        Some(SideEffect::TcpNoDelayAllNics) => {
            "HKLM\\SYSTEM\\CurrentControlSet\\Services\\Tcpip\\Parameters\\Interfaces\\*".to_string()
        }
        _ => String::new(),
    }
}

pub fn scan_all(is_win11: bool) -> Vec<TweakSnapshot> {
    TWEAKS
        .iter()
        .map(|t| {
            let compatible = t.os.matches(is_win11) && is_side_effect_compatible(t.side_effect);
            let state = if compatible { read_tweak_state(t) } else { -1 };
            let primary = format_registry_path(t);

            TweakSnapshot {
                id: t.id.to_string(),
                name: t.name.to_string(),
                description: t.description.to_string(),
                category: t.category,
                os: t.os,
                compatible,
                risk: t.risk,
                requires_admin: t.requires_admin,
                restart_explorer: t.restart_explorer,
                requires_reboot: t.requires_reboot,
                off_label: t.off_label.to_string(),
                on_label: t.on_label.to_string(),
                state,
                registry_path: primary,
            }
        })
        .collect()
}
