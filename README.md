# Happ Server Extractor

<img width="2560" height="1280" alt="Happ Server Extractor Banner" src="https://github.com/user-attachments/assets/266aa83b-e626-4fd2-ad31-2f075eb6253a" />

---

> **[Русский](#-описание)** | **[English](#-overview)**

## 🇷🇺 Описание

**Happ Server Extractor** — полностью автономная портативная утилита для Windows 10/11 (x64) на чистом **C# 5.0 (.NET Framework 4.x WPF)**, которая извлекает адреса и параметры прокси-серверов из запущенной прокси-утилиты **[Happ](https://github.com/Happ-proxy/happ-desktop)** ([happ.su](https://www.happ.su/main), кроссплатформенный прокси-клиент на базе ядра Xray) и экспортирует их в стандартные URI-ссылки (`.txt` / буфер обмена), JSON и CSV.

<img width="1556" height="515" alt="Happ Server Extractor Interface" src="https://github.com/user-attachments/assets/a28328bd-92fe-4691-8e00-6d4e7a64d442" />

В первую очередь утилита создавалась и полностью протестирована для **[v2rayN](https://github.com/2dust/v2rayN)**, однако стандартный формат экспортируемых ссылок позволяет переносить список серверов и в другие аналогичные Xray / sing-box прокси-клиенты (например, **[NekoBox / NekoRay](https://github.com/qr243vbi/nekobox)**, **[Throne](https://github.com/throneproj/Throne)**, **[Hiddify](https://github.com/hiddify/hiddify-app)**, **[Karing](https://github.com/KaringX/karing)**, **[v2rayNG](https://github.com/2dust/v2rayNG)** и др.).

Утилита компилируется в **один самодостаточный исполняемый файл `HappServerExtractor.exe`** (~1.4 МБ) со встроенными шрифтами и иконками — запускается прямо с USB-флешки **без сторонних библиотек**.

### Совместимые клиенты
Экспортируемые ссылки (`vless://`, `hysteria2://`, `trojan://`, `vmess://`, `ss://`) соответствуют общепринятому формату share-ссылок Xray / V2Ray и легко переносятся через буфер обмена (`Ctrl+V`) или текстовый файл `output/happ_servers.txt`:

| Клиент | Статус совместимости | Как импортировать |
| :--- | :--- | :--- |
| **[v2rayN](https://github.com/2dust/v2rayN)** *(Windows / Linux / macOS)* | **Основной клиент — протестировано, гарантированная работа** | Нажать `Ctrl+V` в окне v2rayN или импортировать `happ_servers.txt` |
| **[NekoBox / NekoRay](https://github.com/qr243vbi/nekobox)** и **[Throne](https://github.com/throneproj/Throne)** *(PC)* | Совместимо через стандартные URI | `Ctrl+V` или *Сервер → Импорт из буфера обмена* |
| **[Hiddify](https://github.com/hiddify/hiddify-app)** *(Windows, macOS, Linux, Android, iOS)* | Совместимо через стандартные URI | `+` → *Добавить из буфера обмена* |
| **[Karing](https://github.com/KaringX/karing)** *(кроссплатформенный)* | Совместимо через стандартные URI | Импорт ссылок из буфера обмена или `.txt` |
| **[v2rayNG](https://github.com/2dust/v2rayNG)** *(Android)* и прочие Xray / sing-box клиенты *(GUI.for.SingBox, Shadowrocket, V2Box и др.)* | Совместимо через стандартные URI | Импорт конфигурации из буфера обмена / текстового списка |

> Полная проверка работоспособности выполняется в **v2rayN**. В остальных клиентах поддержка отдельных транспортов (например, `xHTTP`) зависит от версии встроенного ядра Xray / sing-box в самом клиенте.

### Основные возможности
- **Полная автономность (Zero Dependencies)**: один файл `HappServerExtractor.exe` — не требует установки внешних библиотек, пакетов или дополнительных DLL. Служебные папки (`config/`, `data/`, `output/`, `logs/`) создаются рядом с EXE только по мере необходимости.
- **Однопроходный сканер памяти `Happ.exe`**: x64-безопасный Win32 API (`VirtualQueryEx` / `ReadProcessMemory` с пропуском `PAGE_GUARD` и `PAGE_NOACCESS`), извлечение Xray JSON (`UTF-16LE` + `UTF-8` fallback), строково-осведомлённый разбор объектов и защита от бинарного `float32`/CJK mojibake.
- **Поддержка 6 протоколов**: `VLESS` (`tcp`, `grpc`, `xhttp`, `ws`; `reality` / `tls` / `none`), `Hysteria / Hysteria 2` (`udp` / QUIC + `obfs`), `Trojan`, `VMess` (Base64 JSON v2), `Shadowsocks` (SIP002) — с корректной обработкой IPv6, `encryption=none` и очисткой `flow` на не-TCP транспортах.
- **Точная 1-к-1 классификация подписок**: потокобезопасный разбор `%LOCALAPPDATA%\Happ\logs\subscription_log.txt`, 4-уровневая матрица оценок (`serverMap` → бренд-токены → количество узлов → свежесть/присутствие в ОЗУ) и оптимальное 1-к-1 назначение через динамическое программирование по битмаску.
- **Параллельная проверка доступности (Пинг)**: до 24 потоков — TCP handshake RTT для TCP-протоколов и 1200-байтовый RFC 9000 QUIC Version Negotiation probe (`0x1a2a3a4a`) для Hysteria / Hysteria 2.
- **Нативный WPF-интерфейс и CLI**:
  - тёмная тема (*Tactical Carbon & Phosphor Amber*) и светлая тема (*Brushed Aluminum & Warm Amber*) с автопереключением под тему Windows (`RU | EN`);
  - встроенные шрифты **Geist / Geist Mono** и multi-DPI иконка;
  - экспорт в **TXT (URI)**, **JSON**, **CSV** и напрямую в **буфер обмена** (`Ctrl+V` в v2rayN и аналоги);
  - локальная база сессии `data/servers_db.json`, импорт ранее сохранённых `.json`/`.txt` файлов из `output/` (без запуска Happ), кнопка полного сброса (очищает память, БД и буфер обмена);
  - `2×ЛКМ` — просмотр и поштучное копирование полей/JSON, `2×ПКМ` — мгновенное копирование URI.

### Требования
- **ОС**: Windows 10 / Windows 11 (64-bit / x64).
- **Среда выполнения**: встроенный в Windows **.NET Framework 4.x** (установлен в системе по умолчанию).
- **Сторонние зависимости**: **не требуются** (чистый C# 5.0, только системные сборки Windows).
- **Для сборки из исходников (опционально)**: встроенный в Windows компилятор `csc.exe` (`%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`) и PowerShell 5.1+; для цифровой подписи EXE опционально используется `signtool.exe` из Windows SDK.

### Установка и запуск

#### Вариант 1: Готовый портативный EXE (рекомендуется)
1. Скачайте **`HappServerExtractor.exe`** со страницы [Releases](https://github.com/sandr1x/happ-server-extractor/releases).
2. Скопируйте файл в любую папку или на USB-флешку и запустите двойным кликом.

#### Вариант 2: Сборка из исходников
```powershell
git clone https://github.com/sandr1x/happ-server-extractor.git
cd happ-server-extractor

# Сборка standalone EXE (без подписи, если Windows SDK не установлен)
powershell -NoProfile -ExecutionPolicy Bypass -File build\build_and_sign.ps1 -SkipSign

# Или сборка с локальной SHA-256 подписью (автопоиск signtool.exe в PATH / Windows SDK)
powershell -NoProfile -ExecutionPolicy Bypass -File build\build_and_sign.ps1

# Запуск 16 модульных автотестов (синтетические фикстуры Zero-Secrets)
powershell -NoProfile -ExecutionPolicy Bypass -File tests\run_tests.ps1
```

### Примеры использования

#### Графический интерфейс (GUI)
1. Запустите прокси-клиент **Happ** и убедитесь, что ваши подписки обновлены.
2. Откройте **`HappServerExtractor.exe`** и нажмите **«Извлечь из Happ»**.
3. При необходимости нажмите **«Пинг»** для проверки задержек и включите тумблер **«Только рабочие»**.
4. Выберите нужную подписку (или `Все`), режим экспорта (`V2RayN (TXT)`, `Полный (ALL)`, `JSON`, `Буфер`) и нажмите **«Экспортировать»** / **«Копировать»**, затем вставьте серверы в **v2rayN** (или **NekoBox / NekoRay / Hiddify**) через `Ctrl+V`.

> Если `Happ.exe` запущен от имени Администратора, запустите `HappServerExtractor.exe` также от имени Администратора для доступа к чтению памяти процесса.

#### Командная строка (CLI)
```powershell
.\HappServerExtractor.exe --status                         # Проверить процесс и установку Happ
.\HappServerExtractor.exe --quick --sub 1                  # Быстрый экспорт 1-й подписки (TXT + буфер)
.\HappServerExtractor.exe --quick --sub "My Subscription"  # Экспорт по имени или ID подписки
.\HappServerExtractor.exe --full --sub all                 # Полный экспорт всех узлов (TXT + JSON + CSV)
.\HappServerExtractor.exe --diagnose                       # Сохранить JSON-отчёт диагностики в logs/
.\HappServerExtractor.exe --clean                          # Очистить временные логи
.\HappServerExtractor.exe --help                           # Справка по флагам
```

### Дисклеймер
> Данная утилита предназначена **исключительно для личного использования** — резервного копирования, диагностики и переноса **ваших собственных** прокси-конфигураций и подписок в совместимые клиенты (v2rayN, NekoBox / NekoRay, Hiddify и др.).
> Проект не содержит встроенных серверов, ключей или подписок. Автор не несёт ответственности за любое неправомерное использование программного обеспечения, нарушение условий сервисов третьих лиц или законодательства вашей юрисдикции.

### Лицензия
Проект распространяется под лицензией **MIT** — подробности в файле [LICENSE](LICENSE).
Встроенные шрифты **Geist** и **Geist Mono** распространяются под лицензией **SIL Open Font License 1.1** (см. [assets/fonts/OFL-Geist.txt](assets/fonts/OFL-Geist.txt)).

---

## 🇬🇧 Overview

**Happ Server Extractor** is a standalone portable Windows 10/11 (x64) utility written in pure **C# 5.0 (.NET Framework 4.x WPF)** that extracts proxy server addresses and configurations from a running **[Happ](https://github.com/Happ-proxy/happ-desktop)** ([happ.su](https://www.happ.su/main)) proxy utility (an Xray-based cross-platform proxy client) and exports them as standard share links (`.txt` / clipboard), JSON, and CSV.

It was primarily built and thoroughly tested for **[v2rayN](https://github.com/2dust/v2rayN)** (guaranteed compatibility), while its standard URI output can also be imported into other Xray / sing-box proxy clients such as **[NekoBox / NekoRay](https://github.com/qr243vbi/nekobox)**, **[Throne](https://github.com/throneproj/Throne)**, **[Hiddify](https://github.com/hiddify/hiddify-app)**, **[Karing](https://github.com/KaringX/karing)**, **[v2rayNG](https://github.com/2dust/v2rayNG)**, and similar apps.

It compiles into a **single self-contained executable (`HappServerExtractor.exe`, ~1.4 MB)** with embedded fonts and icons — ready to run straight from a USB flash drive with **zero third-party dependencies**.

### Compatible Clients
Exported share links (`vless://`, `hysteria2://`, `trojan://`, `vmess://`, `ss://`) follow the standard Xray / V2Ray URI format and can be pasted directly (`Ctrl+V`) or imported from `output/happ_servers.txt`:

| Client | Compatibility Status | Import Method |
| :--- | :--- | :--- |
| **[v2rayN](https://github.com/2dust/v2rayN)** *(Windows / Linux / macOS)* | **Primary target — tested & guaranteed** | Press `Ctrl+V` in v2rayN or import `happ_servers.txt` |
| **[NekoBox / NekoRay](https://github.com/qr243vbi/nekobox)** & **[Throne](https://github.com/throneproj/Throne)** *(PC)* | Compatible via standard URIs | `Ctrl+V` or *Server → Import from clipboard* |
| **[Hiddify](https://github.com/hiddify/hiddify-app)** *(Windows, macOS, Linux, Android, iOS)* | Compatible via standard URIs | `+` → *Add from Clipboard* |
| **[Karing](https://github.com/KaringX/karing)** *(Cross-platform)* | Compatible via standard URIs | Import links from clipboard or `.txt` file |
| **[v2rayNG](https://github.com/2dust/v2rayNG)** *(Android)* & other Xray / sing-box clients *(GUI.for.SingBox, Shadowrocket, V2Box, etc.)* | Compatible via standard URIs | Import config from clipboard / text list |

> Full end-to-end verification is performed on **v2rayN**. In third-party clients, support for specific transports (such as `xHTTP`) depends on the Xray / sing-box core version bundled with that client.

### Key Features
- **Single-EXE Portable (Zero Dependencies)**: no external libraries, runtime packages, or extra DLLs required. Runtime directories (`config/`, `data/`, `output/`, `logs/`) are created next to the executable only on demand.
- **Single-Pass Process Memory Scanner**: x64-safe Win32 API (`VirtualQueryEx` / `ReadProcessMemory`), `UTF-16LE` + `UTF-8` Xray JSON extraction, string-aware JSON balancing, and binary `float32`/CJK mojibake filtering.
- **6 Supported Protocols**: `VLESS` (`tcp`, `grpc`, `xhttp`, `ws`; `reality` / `tls` / `none`), `Hysteria / Hysteria 2` (`udp` / QUIC + `obfs`), `Trojan`, `VMess` (Base64 JSON v2), and `Shadowsocks` (SIP002), including IPv6 bracket formatting and non-TCP `flow` sanitization.
- **Accurate 1-to-1 Subscription Matching**: thread-safe `subscription_log.txt` parser, 4-tier scoring (`serverMap`, brand tokens, server count proximity, memory presence/recency), and bitmask DP 1-to-1 assignment.
- **Parallel Latency Checker (Ping)**: up to 24 concurrent workers performing TCP handshake RTT probes and 1200-byte RFC 9000 QUIC Version Negotiation probes (`0x1a2a3a4a`) for Hysteria / Hysteria 2.
- **Native WPF UI & CLI**: Dark/Light themes with automatic Windows theme sync, `RU | EN` localization, embedded **Geist / Geist Mono** fonts, local session persistence (`data/servers_db.json`), file import from `output/`, full reset (memory + DB + clipboard), and native CLI automation.

### Requirements
- **OS**: Windows 10 / Windows 11 (64-bit / x64).
- **Runtime**: built-in **.NET Framework 4.x** (preinstalled on Windows 10/11).
- **External Dependencies**: **None** (pure C# 5.0 using built-in Windows assemblies only).
- **Building from source (optional)**: built-in Windows `csc.exe` (`%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`) and PowerShell 5.1+; `signtool.exe` (Windows SDK) is optional for local SHA-256 signing.

### Installation & Usage
1. Download **`HappServerExtractor.exe`** from [Releases](https://github.com/sandr1x/happ-server-extractor/releases) — or build from source:
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File build\build_and_sign.ps1 -SkipSign
   powershell -NoProfile -ExecutionPolicy Bypass -File tests\run_tests.ps1
   ```
2. Launch **Happ**, update your subscriptions, run **`HappServerExtractor.exe`**, and click **Extract from Happ**.
3. Optionally click **Ping** and toggle **Alive only**, then click **Export** or **Copy** and press `Ctrl+V` in **v2rayN** (or **NekoBox / NekoRay / Hiddify**).

CLI automation:
```powershell
.\HappServerExtractor.exe --status
.\HappServerExtractor.exe --quick --sub 1
.\HappServerExtractor.exe --full --sub all
.\HappServerExtractor.exe --diagnose
.\HappServerExtractor.exe --clean
```

### Disclaimer
> This tool is intended **strictly for personal use** — backing up, inspecting, and migrating **your own** proxy configurations and subscriptions to compatible clients (v2rayN, NekoBox / NekoRay, Hiddify, etc.). It contains no bundled servers, keys, or subscriptions. The author assumes no liability for any misuse or violation of third-party terms of service or applicable laws.

### License
Licensed under the **MIT License** — see [LICENSE](LICENSE) (`Copyright (c) 2026 sandr1x`).
Bundled **Geist** and **Geist Mono** fonts are licensed under the **SIL Open Font License 1.1** (see [assets/fonts/OFL-Geist.txt](assets/fonts/OFL-Geist.txt)).
