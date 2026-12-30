# RestPlay — Console-Style Rest Mode & Quick Resume for Windows PC Games

[![Release](https://img.shields.io/github/v/release/CristianHuff/RestPlay?include_prereleases&label=release&color=0284c7)](https://github.com/CristianHuff/RestPlay/releases)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%20%2F%2011%20x64-0d1117?logo=windows)](https://github.com/CristianHuff/RestPlay)
[![.NET](https://img.shields.io/badge/.NET-9.0-512bd4)](https://dotnet.microsoft.com/)
[![License: GPLv3](https://img.shields.io/badge/license-GPLv3-22c55e)](LICENSE)
[![Buy Me a Coffee](https://img.shields.io/badge/Buy%20Me%20a%20Coffee-support-ffdd00?logo=buymeacoffee&logoColor=black)](https://buymeacoffee.com/cristianhuff)

> **Public Beta (`v0.9.0-beta.10`)** • **[🇧🇷 Leia em Português (BR)](docs/README.pt-BR.md)**

**RestPlay** is a free, open-source (**GNU GPLv3**) **Quick Resume & Rest Mode utility for Windows PC gaming**, inspired by **PS5 Rest Mode**, **Nintendo Switch Sleep Mode**, **Xbox Quick Resume**, and **Nyrna**.

It lets you **freeze long offline/single-player PC games anywhere** (even games with no manual save or unpausable cutscenes), **drop CPU & GPU usage to 0%**, **trim physical RAM to SSD (`pagefile.sys`)**, switch cleanly between **multiple suspended games** (1–6 slots or **`∞ Unlimited`** mode), and resume right where you left off.

---

## Why RestPlay?

- **Multiple Rest Slots + `∞ Unlimited` Mode**: keep 1–6 fixed slots or grow dynamically as you suspend games, with live `16:9` thumbnails, one-click **Game Swap**, and a Windows **commit memory guard** (`GlobalMemoryStatusEx`) so you don't run out of virtual memory.
- **0% CPU & GPU + RAM Trimmed to SSD**: safe, non-blocking pause pipeline (`ShowWindowAsync` → hide from taskbar → `NtSuspendProcess` → `K32EmptyWorkingSet`) that never locks up the UI waiting for a frozen game window.
- **Moonlight / Sunshine & Handheld Companion**: designed from the ground up for **Steam Deck (Windows)**, **Nintendo Switch**, **ROG Ally**, **Legion Go**, phones/tablets (**Touch Mode** drag-to-scroll), `720p` / `1080p` / `4K` TVs, and ultrawide/Surround monitors.
- **Universal Controller Support (`XInput` + `WinMM / DirectInput`)**: works with Xbox, **DualShock 4 / Nintendo Switch (via Sunshine)**, and automatically ignores Sim Racing wheels & pedals. Adaptive button glyphs (`Auto`, `Switch`, `Xbox`, `PlayStation`, `Keyboard`).
- **Unified Multi-Store Game & Emulator Launcher**: auto-detects installed games from **Steam**, **Xbox / PC Game Pass**, **Epic Games**, **GOG**, **Battle.net**, **EA App**, **Ubisoft Connect**, **Amazon Games**, custom folders, and **19 popular emulators** (RetroArch, PCSX2, RPCS3, Dolphin, DuckStation, PPSSPP, Cemu, Ryujinx, Azahar/Citra, melonDS, mGBA, xemu, Xenia, shadPS4, Vita3K, Flycast, MAME, DOSBox, ScummVM).
- **3 Library View Modes**: switch anytime between **Covers** (console showcase), **Compact** (smaller icons), and **List** (detailed table with path, store badge, total playtime, session count, last played, and quick `▶` play button).
- **Automatic Web Cover Art (Offline Cached)**: fetches covers in the background via public Steam Store API & GOG catalog (plus optional **SteamGridDB API Key**), and supports custom local cover images.
- **Real Playtime Tracker & Editable History**: counts only active gameplay (automatically pauses during Rest Mode, Windows lock, or RDP), lets you edit/delete test sessions, and includes an optional **"Close Steam when paused"** toggle (`entireProcessTree: false`) to keep Steam from inflating playtime hours.
- **RDP Session Guard & 0W Hibernation**: auto-pause games when an RDP session connects, return to the physical GPU via `tscon`, and hibernate to 0W power draw with Wake-on-LAN compatibility.
- **Portable & Zero External Dependencies**: single-file C# / .NET 9 WPF app with all runtime data neatly kept in `.\data\` (automatically uses `%LOCALAPPDATA%\RestPlay` when read-only or inside a future **Microsoft Store / MSIX** package).
- **Live Multilingual UI**: instant switching between **English** and **Português (BR)** inside `⚙ Settings` without restarting.

---

## Download & Quick Start (Public Beta)

Grab the latest build from the **[Releases page](https://github.com/CristianHuff/RestPlay/releases)**:

| Package | When to use |
| :--- | :--- |
| `RestPlay-v*-win-x64-standalone.zip` | Recommended — runs anywhere with **no extra runtime required** |
| `RestPlay-v*-win-x64-light.zip` | Smaller download — requires **.NET 9 Desktop Runtime (x64)** |

1. Extract the `.zip` into any writable folder (e.g., `C:\Tools\RestPlay`).
2. Run **`RestPlay.exe`**. All settings, covers, playtime logs, and active slot states stay portable inside `.\data\`.
3. *(Optional)* Run `scripts/install-scheduled-task.ps1` as Administrator to auto-start elevated at logon without UAC prompts (recommended for protected **Xbox Game Pass** titles and `tscon`).

---

## Controller & Keyboard Shortcuts

| Action | Switch / DS4 / Xbox Controller | Keyboard (Anti-`AltGr` / RawInput safe) |
| :--- | :--- | :--- |
| **Open / Close RestPlay Dash** | Hold **`L + R + ⬇`** (or `Select + R3` / `Home`) | **`Ctrl + Shift + Q`** or **`Ctrl + F9`** |
| **Fast Pause** (in-game) | Hold **`L + R + ⬆`** | **`Ctrl + Shift + P`** or **`Ctrl + F10`** |
| **Fast Resume** (last paused slot) | Hold **`L + R + ➡`** | Click slot / press **`Enter`** |
| **Emergency Resume All** | — | **`Ctrl + Alt + Shift + R`** |
| **Switch Store Tab** | **`L / R`** (`LB / RB`) | Click / touch tabs |

> **Keyboard & Cursor Guard**: automatically unlocks trapped game cursors (`ClipCursor`) and restores your preferred accented keyboard layout when opening the dash or pausing games that inject raw `en-US` layouts.

---

## How It Compares

| Feature | RestPlay | Single-process Suspenders |
| :--- | :---: | :---: |
| **Suspend multiple games (1–6 or `∞ Unlimited` slots)** | Yes | Usually 1 |
| **Trim RAM to SSD (`EmptyWorkingSet`) + Commit Guard** | Yes | No / Optional |
| **Built-in multi-store & emulator dashboard + Web covers** | Yes | No |
| **Controller global combos (XInput + DS4/Switch) & Touch Mode** | Yes | Limited |
| **Real playtime tracker + editable history** | Yes | No |
| **Optional Steam playtime freeze (keeps game alive)** | Yes | No |
| **RDP Session Guard (`tscon`) & 0W Hibernation helper** | Yes | No |

---

## Best Practices & Limitations

- **Use Borderless Windowed mode** in games whenever possible for the smoothest minimize/restore transitions.
- **Single-player / offline games only**: do **not** suspend online multiplayer games protected by kernel-level anti-cheat (EAC, BattlEye, Vanguard, etc.).
- **Surviving a full reboot**: Windows cannot serialize live DirectX 12 / Vulkan GPU state to disk for a single isolated process. To turn your PC off at **0W** without losing paused games, use **Hibernate** (`hiberfil.sys`) instead of Shut Down / Restart.
- **Beta status**: `v0.9.0-beta.1` is the first public beta. Please report bugs or share feedback via [GitHub Issues](https://github.com/CristianHuff/RestPlay/issues).

---

## Build from Source & Tests

Requires **.NET 9 SDK** on Windows x64:

```powershell
dotnet build RestPlay.sln -c Release
.\tests\RestPlay.Tests\bin\x64\Release\net9.0-windows\RestPlay.Tests.exe
```

## Helper Scripts (`scripts/`)

- `install-scheduled-task.ps1` / `uninstall-scheduled-task.ps1`: register/remove elevated auto-start at logon.
- `enable-rdp-gpu-protection.ps1`: enable hardware GPU / WDDM for RDP sessions and set `TdrDelay = 10`.
- `sair-do-rdp-modo-moonlight.bat`: quickly return an active RDP session to the physical console (`tscon`).
- `disable-alt-shift-layout-hotkey.ps1` / `restore-alt-shift-layout-hotkey.ps1`: prevent accidental `Alt+Shift` language switching in FPS games.

## Support the Project

If **RestPlay** saved your game progress or made your Windows PC feel more like a console:
- Leaving a **⭐ Star on GitHub** helps other gamers discover the project!
- You can also support ongoing development and testing on **[Buy Me a Coffee](https://buymeacoffee.com/cristianhuff)**.

## Author & License

Created and maintained by **Cristian Huff** ([@CristianHuff](https://github.com/CristianHuff)).  
Licensed under the **GNU General Public License v3.0 (GPLv3)** — see [LICENSE](LICENSE).

<sub>Keywords: quick resume pc, windows rest mode, ps5 rest mode for pc, switch sleep mode pc, suspend games windows 11, pause unpausable games, trim ram to ssd, moonlight sunshine companion, multi-store game launcher, emulator launcher, nyrna alternative.</sub>
