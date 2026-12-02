# MyTweakerStudio `1.3.2`

[![Release](https://img.shields.io/github/v/release/Seiiertags/MyTweakerStudio?style=flat-square&color=A58BFF)](https://github.com/Seiiertags/MyTweakerStudio/releases)
[![Telegram](https://img.shields.io/badge/Telegram-@MyTweaker-26A5E4?style=flat-square&logo=telegram)](https://t.me/MyTweaker)
[![License](https://img.shields.io/badge/License-MIT-5CDAA9?style=flat-square)](LICENSE)

**MyTweakerStudio** is a native Windows 10 & Windows 11 system customization, optimization, and signed plugin platform built with **C# (.NET 8 WPF)** and **Rust (`mytweaker_core`)**.

Official Telegram channel (updates, themes & signed `.mtp` plugins): **https://t.me/MyTweaker**

---

## Important Upgrade Notice (`1.3.2` vs `1.3.0`)

Previous `1.3.0` builds contained UI and plugin validation bugs & security gaps that are **fixed in `1.3.2`**:
- **Strict `.mtp` Version Gating & Path Traversal Defense:** Enforces `min_app_version` compatibility checks and blocks unsafe/traversal plugin IDs or relative DLL paths before installation.
- **Anti-Impersonation & Opaque Install Modal:** Prevents forged/third-party plugins from displaying verified official author badges, fixes modal transparency bleed-through, and resolves close/cancel button contrast.
- **Background Windows Logon Autostart & System Tray (`--autostart`):** Runs enabled shell/notification mods silently at Windows logon via Task Scheduler (`HIGHEST` privileges, zero UAC prompt) and automatically re-attaches when `ShellHost.exe` / `ShellExperienceHost.exe` starts or restarts.
- **Windows 11 Notification Center Styler Engine (`1.3.2+`):** Built-in x64 XAML Diagnostics + DWM Acrylic Styler module with 1-click presets (*Liquid Glass*, *Translucent Shell*, *Frosty Glass*, *Matter Dark*, *Midnight Rose*, *Amber Glow*) unlocked via the separate **`Seiiertags_NotificationStyler_1.3.2.mtp`** plugin.

---

## Features

- **115+ System Tweaks & `Services` Category** with risk indicators and full baseline rollback in `memory.mts`.
- **Signed Plugin System (`.mtp`):** Verified with embedded **ECDSA P-256 + SHA-256** public key (`min_app_version` enforced). Double-clicking `.mtp` opens the installation verification window directly.
- **Automated Notification Center Styler:** 6 glass/acrylic presets with opacity & corner radius controls and automatic startup watcher.
- **Workshop, Native C++/DLL Mods & Mini-Apps:** Windhawk-style SDK (`wts_mod_sdk.h`), live UI theme overrides, and Safe Mode protection.
- **Bilingual UI:** English & Russian (`auto` / `en` / `ru`).

---

## Download (`v1.3.2`)

Get the latest installer, portable ZIP, and signed plugin from **[GitHub Releases](https://github.com/Seiiertags/MyTweakerStudio/releases)**:

- **`MyTweakerStudio-Setup-1.3.2.exe`** — Windows x64 installer (`.mtp` file association + upgrade path)
- **`MyTweakerStudio-1.3.2-portable-x64.zip`** — Standalone portable build (`MyTweakerStudio.exe` + `portable.flag`)
- **`Seiiertags_NotificationStyler_1.3.2.mtp`** — Official signed Notification Center Styler plugin (requires `MyTweakerStudio 1.3.2+`)
- **`SHA256SUMS.txt`** — Release SHA-256 checksums

> **Note on Windows SmartScreen:** Unsigned indie builds may show an "Unknown Publisher" notice (*More info -> Run anyway*). Verify SHA-256 against `SHA256SUMS.txt` or build cleanly from source below.

---

## Building from Source

Prerequisites: [Rust](https://www.rust-lang.org/), [.NET 8 SDK](https://dotnet.microsoft.com/), [Visual Studio C++ Build Tools](https://visualstudio.microsoft.com/downloads/) (for `notification_center_styler.cpp`), and [Inno Setup 7](https://jrsoftware.org/isinfo.php).

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

---

## Русское описание (`v1.3.2`)

**MyTweakerStudio 1.3.2** — нативная программа для настройки, оптимизации и кастомизации Windows 10 / 11 (**C# .NET 8 WPF + Rust**).

Официальный Telegram-канал с обновлениями и `.mtp`-плагинами: **https://t.me/MyTweaker**

### Что исправлено и добавлено в `1.3.2`
- **Закрыты баги и уязвимости версии `1.3.0`:** строгая проверка минимальной версии `min_app_version` в `.mtp`, блокировка path-traversal в ID и путях DLL, защита от подделки подписи `Seiiertags ✓`, непрозрачное и контрастное окно установки плагинов.
- **Автозапуск с Windows и фоновый трей:** автоматический старт в фоне через Планировщик задач без UAC и отслеживание процессов `ShellHost.exe` / `ShellExperienceHost.exe`.
- **Стилизация Центра уведомлений Windows 11 (в 1 клик):** отдельный официальный плагин `Seiiertags_NotificationStyler_1.3.2.mtp` (требует **1.3.2+**) добавляет 6 готовых тем стекла/акрила (*Liquid Glass*, *Translucent Shell*, *Frosty Glass*, *Matter Dark*, *Midnight Rose*, *Amber Glow*) и твики прозрачности.

---

## Links & License

- **Telegram:** https://t.me/MyTweaker
- **License:** [MIT License](LICENSE)
