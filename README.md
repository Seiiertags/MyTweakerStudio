# MyTweakerStudio `1.3.0`

[![Release](https://img.shields.io/github/v/release/Seiiertags/MyTweakerStudio?style=flat-square&color=A58BFF)](https://github.com/Seiiertags/MyTweakerStudio/releases)
[![Telegram](https://img.shields.io/badge/Telegram-@MyTweaker-26A5E4?style=flat-square&logo=telegram)](https://t.me/MyTweaker)
[![License](https://img.shields.io/badge/License-MIT-5CDAA9?style=flat-square)](LICENSE)

**MyTweakerStudio** is a native Windows 10 & Windows 11 system customization, optimization, and plugin platform built with **C# (.NET 8 WPF)** and **Rust (`mytweaker_core`)**.

Official Telegram channel (updates, releases, signed `.mtp` plugins & themes): **https://t.me/MyTweaker**

---

## Features

- **115+ System Tweaks & `Services` Category:** Curated registry, UI, gaming, privacy, network, power, and service optimizations for Windows 10 & Windows 11, clearly marked by risk level.
- **Full Snapshot & Rollback (`memory.mts`):** Captures original Windows registry/service baselines before applying changes so every tweak can be reverted individually or rolled back completely in 1 click. Supports Portable Mode.
- **Signed Plugin System (`.mtp`):** Install official themes, custom tweaks, profiles, and bugfix updates via `.mtp` packages verified with an embedded **ECDSA P-256 + SHA-256** public key (author signing keys stay strictly off-repo; tampered or forged packages are blocked). Double-clicking `.mtp` launches the verification & installation prompt directly.
- **Workshop, Mods & Mini-Apps:** Supports Windows registry/script mods, Windhawk-compatible native C++/DLL mods (`wts_mod_sdk.h`), live UI/theme mods, and sandboxed Mini-App management with Safe Mode protection.
- **Automation & RAM Optimizer:** 1-click optimization presets, custom `.mtsprofile` export/import, live RAM sparkline monitor, and working-set trimming.
- **Safety & Recovery:** Safe Mode startup detection (`SM_CLEANBOOT`) + crash recovery helper, EULA/risk consent prompts, and bilingual **English / Russian** UI (`auto` / `en` / `ru`).

---

## Download

Get the latest installer or portable build from **[GitHub Releases](https://github.com/Seiiertags/MyTweakerStudio/releases)**:

- **`MyTweakerStudio-Setup-1.3.0.exe`** — Windows x64 installer (with `.mtp` file association)
- **`MyTweakerStudio-1.3.0-portable-x64.zip`** — Standalone portable build (`MyTweakerStudio.exe` + `portable.flag`)
- **`SHA256SUMS.txt`** — Release checksums

> **Note on Windows SmartScreen:** Unsigned indie executables may trigger an "Unknown Publisher" SmartScreen notice on first launch (*More info -> Run anyway*). You can always verify hashes against `SHA256SUMS.txt` or build directly from source below.

---

## Building from Source

Prerequisites:
- [Rust](https://www.rust-lang.org/) (`cargo` / MSVC x64 toolchain)
- [.NET 8 SDK](https://dotnet.microsoft.com/)
- [Inno Setup 7](https://jrsoftware.org/isinfo.php) (optional, for building `MyTweakerStudio-Setup-1.3.0.exe`)

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

This script runs `cargo test`, builds `mytweaker_core.dll` in release mode, runs `dotnet test` (`tests\MyTweakerStudio.Tests`), publishes the self-contained single-file `MyTweakerStudio.exe`, packages the Inno Setup installer and portable ZIP into `dist\`, and generates `SHA256SUMS.txt`.

---

## Русское описание

**MyTweakerStudio** — нативное приложение для тонкой настройки, оптимизации и кастомизации Windows 10 и Windows 11 на **C# (.NET 8 WPF)** и **Rust (`mytweaker_core`)**.

Официальный Telegram-канал с обновлениями, темами и подписанными `.mtp`-плагинами: **https://t.me/MyTweaker**

### Основные возможности
- **Более 115 проверенных твиков и категория `Services`:** настройки интерфейса, производительности, сети, электропитания, приватности и системных служб Windows 10 / 11 с маркировкой рисков.
- **Полный откат через файл памяти (`memory.mts`):** программа запоминает исходные значения системы до изменений и позволяет откатить любой твик или вернуть всё как было в 1 клик. Поддерживается Portable-режим.
- **Подписанные плагины (`.mtp`):** установка тем оформления, кастомных твиков и исправлений двойным кликом по файлу `.mtp` с проверкой цифровой подписи **ECDSA P-256 + SHA-256** по встроенному публичному ключу (поддельные или изменённые файлы блокируются).
- **Мастерская и нативные моды:** кастомные твики, моды Windows и моды интерфейса, компиляция C++/DLL-модов (Windhawk-стиль через `wts_mod_sdk.h`), мини-приложения и **Safe Mode**.
- **Автоматизация и RAM:** профили в 1 клик, экспорт/импорт `.mtsprofile`, живой график и очистка оперативной памяти, двуязычный интерфейс (**Русский / English**).

---

## Links & License

- **Telegram:** https://t.me/MyTweaker
- **License:** [MIT License](LICENSE)
