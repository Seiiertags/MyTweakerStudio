# MyTweakerStudio `1.4.0`

[![Release](https://img.shields.io/github/v/release/Seiiertags/MyTweakerStudio?style=flat-square&color=A58BFF)](https://github.com/Seiiertags/MyTweakerStudio/releases)
[![Telegram](https://img.shields.io/badge/Telegram-@MyTweaker-26A5E4?style=flat-square&logo=telegram)](https://t.me/MyTweaker)
[![License](https://img.shields.io/badge/License-MIT-5CDAA9?style=flat-square)](LICENSE)

**MyTweakerStudio** is a native Windows 10 & Windows 11 system customization, optimization, and signed plugin platform built with **C# (.NET 8 WPF)** and **Rust (`mytweaker_core`)**.

Official Telegram channel (updates, themes & signed `.mtp` plugins): **https://t.me/MyTweaker**

---

## What's New in `1.4.0`

- **Tweak Drift Auto-Reapply Guard:** Saves active tweak state in `memory.mts` and automatically verifies & restores tweaks reset by Windows Updates or reboots (startup + periodic background watch).
- **Driver-Level GPU / CPU Latency Boost:** 8 kernel/driver low-latency tweaks (`drv-gpu-mpo-off`, `drv-win32-priority-sep`, `drv-kernel-distribute-timers`, `drv-gpu-tdr-delay`, `drv-power-coalescing-off`, `drv-usb-selective-suspend-off`, `drv-mmcss-audio-priority`, `drv-gpu-preemption-off`) + 8 Automation presets (`driver-low-latency`, `esports-network`, `streaming-clean`, `silent-workstation`, and more).
- **TrustedInstaller Super-Admin Mode:** Built-in `NT SERVICE\TrustedInstaller` elevation engine in *System Info* for removing stub UWP apps, protected registry keys/services, or locked files — with safety guardrails blocking critical OS paths & core services.
- **1-Click `.mtp` Plugins + Pre-Launch Security Audit:** Verified `.mtp` modules available directly inside *Workshop* + automatic security checklist auditing digital signatures, registry hive scope (`HKLM`/`HKCU`), PowerShell commands, and native hooks before launch.
- **Before / After Latency Benchmark:** Microsecond QPC benchmark (timer resolution, `Sleep(1)` jitter, thread dispatch, registry & memory allocation) storing baseline snapshots in `memory.mts` to measure system improvement deltas.
- **Expanded Templates & Input Box Fix:** Resolved `TextBox` vertical/horizontal clipping across Workshop & Automation, and expanded built-in tweak/mod/plugin/preset template libraries.

---

## Features

- **120+ System Tweaks & Driver Boosts** with risk indicators and full baseline rollback in `memory.mts`.
- **Signed Plugin System (`.mtp`):** Verified with embedded **ECDSA P-256 + SHA-256** public key (`min_app_version` enforced) + pre-launch security checklist. Double-clicking `.mtp` opens the installation verification window directly.
- **Automated Notification Center Styler:** 6 glass/acrylic presets with opacity & corner radius controls and automatic startup watcher.
- **Workshop, Native C++/DLL Mods & Mini-Apps:** Windhawk-style SDK (`wts_mod_sdk.h`), live UI theme overrides, ready-made templates, and Safe Mode protection.
- **Bilingual UI:** English & Russian (`auto` / `en` / `ru`).

---

## Download (`v1.4.0`)

Get the latest installer, portable ZIP, and signed plugins from **[GitHub Releases](https://github.com/Seiiertags/MyTweakerStudio/releases)**:

- **`MyTweakerStudio-Setup-1.4.0.exe`** — Windows x64 installer (`.mtp` file association + upgrade path)
- **`MyTweakerStudio-1.4.0-portable-x64.zip`** — Standalone portable build (`MyTweakerStudio.exe` + `portable.flag`)
- **`SHA256SUMS.txt`** — Release SHA-256 checksums

> **Note on Windows SmartScreen:** Unsigned indie builds may show an "Unknown Publisher" notice (*More info -> Run anyway*). Verify SHA-256 against `SHA256SUMS.txt` or build cleanly from source below.

---

## Building from Source

Prerequisites: [Rust](https://www.rust-lang.org/), [.NET 8 SDK](https://dotnet.microsoft.com/), [Visual Studio C++ Build Tools](https://visualstudio.microsoft.com/downloads/) (for `notification_center_styler.cpp`), and [Inno Setup 7](https://jrsoftware.org/isinfo.php).

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

---

## Русское описание (`v1.4.0`)

**MyTweakerStudio 1.4.0** — нативная программа для тонкой настройки, разгона отзывчивости и кастомизации Windows 10 / 11 (**C# .NET 8 WPF + Rust**).

Официальный Telegram-канал с обновлениями и `.mtp`-плагинами: **https://t.me/MyTweaker**

### Что нового в `1.4.0`
- **Твики больше не слетают (Авто-защита пресета):** программа проверяет активные твики после перезагрузки или обновлений Windows и автоматически возвращает их на место.
- **Максимальный буст на уровне драйверов:** 8 новых драйверных/kernel-твиков для GPU и CPU и 8 готовых пресетов автоматизации (`driver-low-latency`, `esports-network`, `streaming-clean`, `silent-workstation` и др.).
- **Режим Супер-Админа (TrustedInstaller):** удаление упрямых UWP-пакетов, защищённых веток реестра, служб и файлов через токен `TrustedInstaller` (с защитой критических узлов Windows от случайного удаления).
- **Удобные `.mtp`-плагины в один клик + аудит безопасности:** витрина встроенных проверенных модулей прямо в *Мастерской* и автоматическая проверка подписи, прав реестра (`HKLM`/`HKCU`) и PowerShell-команд перед установкой.
- **Проверка результата «До / После»:** встроенный микробенчмарк задержек (точность таймера, джиттер `Sleep(1)`, диспетчер потоков, реестр, RAM) с сохранением эталона *«До»* и расчётом прироста *«После»*.
- **Больше шаблонов и исправленный ввод:** исправлена обрезка текста в полях ввода при создании твиков, конфигов и `.mtp`-плагинов, расширена библиотека базовых шаблонов.

---

## Links & License

- **Telegram:** https://t.me/MyTweaker
- **License:** [MIT License](LICENSE)
