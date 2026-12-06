# Pebble — Minimal Windows Desktop Companion

**Pebble** is a lightweight, friendly, Google-inspired desktop companion widget for Windows 10 and Windows 11. Built natively with C# + WPF (`.NET Framework 4.8`), Win32/Core Audio COM interop, NVML telemetry, and Windows Runtime SMTC APIs, it avoids Electron/WebView2 memory bloat while remaining calm, readable, and quietly alive on your desktop.

---

## Features

- **Compact & Expanded Modes:** Clean at-a-glance card (`288px` Compact, `356px` Expanded, scalable `90%–125%`) with time, dual Gregorian + Jalali date, Tehran weather pill, CPU/RAM/GPU strip with subtle 20-sample sparklines, contextual whisper, dev/network summary, and single-line active media strip with mini Play/Pause and hairline progress.
- **⌨️ Global Shortcuts:** **`Ctrl + Alt + Space`** toggles visibility from anywhere in Windows, **`Ctrl + Alt + E`** toggles Compact / Expanded mode with boundary-aware anchor placement (both configurable in Settings), **`Ctrl + Alt + R`** resets position to the default top-right corner on your primary monitor (preserving Compact/Expanded mode and other settings), **`Ctrl + Shift + P`** toggles Click-Through mode, and optional **`Ctrl + Alt + M`** toggles Play/Pause.
- **🚀 Quiet Windows Startup:** Enabled by default via `HKCU\...\Run` (`--startup`), launching silently without console windows, splash screens, or focus stealing (`ShowActivated="False"`, `WS_EX_NOACTIVATE`, `WM_MOUSEACTIVATE`).
- **🌤 Tehran Weather & 4-Day Forecast:** Locked explicitly to **Tehran, Iran** (`35.6892° N, 51.3890° E`, `Asia/Tehran` timezone) via Open-Meteo. Shows current condition, `↑ High ↓ Low`, feels-like, humidity, wind, custom vector icons, and a compact 4-day forecast (`TODAY` + next 3 days, `°C` / `°F`), with honest stale/rate-limit/offline states.
- **♫ Rich Now Playing (Native Windows SMTC + Core Audio):**
  - Event-driven updates + cached artwork + smooth track transitions and hover-marquee for overflowing titles
  - Multi-session pill switcher when multiple media apps (e.g., Spotify, Edge, Chrome, VLC) are running
  - Live-interpolated timeline with clickable/draggable seekbar and `-10s` / `+10s` skip
  - Capability-gated Shuffle & Repeat toggles + compact Master Mute & Volume slider
- **💻 System Health, Sparklines & Processes:** Real-time CPU %, RAM used/total, GPU % + VRAM + temperature via in-process NVIDIA `nvml.dll` (falling back to `nvidia-smi` / refreshed PDH `GPU Engine`), 20-sample trend sparklines (`Idle` / `Normal` / `Busy` / `Heavy`), fixed disk usage, battery status, uptime, and grouped top process consumers with `More` / `Less`.
- **⚡ Optional Quick Actions Bar:** Restraint-focused 5-button strip in Expanded mode (`Terminal`, `Task Manager`, `Downloads`, `Mute/Unmute`, and double-click `Lock PC`).
- **🖥 Terminal & Dev Activity:** Cleanly groups PowerShell, CMD, Windows Terminal, Node, npm/pnpm/yarn/bun, Python, Git, Docker, Rust, and .NET without raw command-line dumps.
- **📅 Progressive Disclosure & Unified Scheduler:** Secondary panels (**Jalali Calendar**, **AI & API Usage**, **Internet** with throughput sparkline) stay collapsed by default. A single 1-second coordinator gates background polling cleanly and optionally auto-hides during fullscreen apps.
- **⚙ 4-Tab Settings UX:** Organized cleanly into **Appearance**, **Behavior**, **Modules**, and **Advanced** (local AI provider keys + live diagnostics & cache controls).

---

## Project Structure

```text
Pebble/
├── App.xaml / App.xaml.cs          # Single-instance guard, system tray icon, startup
├── Pebble.csproj                   # MSBuild project (.NET Framework 4.8 + WinRT SMTC metadata)
├── app.manifest                    # Per-Monitor V2 DPI awareness
├── build.ps1                       # One-command Release/Debug build script
├── launch.bat                      # Builds if needed and launches Pebble.exe
├── Interop/
│   └── NativeMethods.cs            # Win32 P/Invoke (hotkeys, fullscreen check, click-through, CPU/mem)
├── Models/
│   ├── AppSettings.cs              # Settings, scale, cadence & local secret models
│   └── TelemetryModels.cs          # Telemetry, sparklines, forecast, media & AI snapshot models
├── Providers/                      # Modular IAiUsageProvider implementations
├── Services/
│   ├── MediaControlService.cs      # Event-driven SMTC session switcher, timeline, seek & art cache
│   ├── AudioControlService.cs      # Windows Core Audio (IAudioEndpointVolume) mute & volume
│   ├── WeatherService.cs           # Tehran Open-Meteo current + 4-day forecast
│   ├── SystemMonitorService.cs     # In-process NVML GPU, CPU/RAM/GPU history & processes
│   ├── DevActivityService.cs
│   ├── NetworkMonitorService.cs    # IPv4+IPv6 traffic + ICMP/TCP connectivity + history
│   ├── AiUsageService.cs
│   ├── JalaliCalendarHelper.cs
│   ├── PersonalityService.cs
│   ├── SettingsService.cs
│   └── JsonHelper.cs
└── UI/
    ├── MainWindow.xaml / .cs       # Compact & expanded desktop widget
    ├── SettingsWindow.xaml / .cs   # 4-tab Settings + live diagnostics
    ├── ThemeManager.cs             # Material You Paper/Slate palettes
    └── WeatherIconHelper.cs        # Frozen vector weather icons
```

---

## Build & Launch

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Configuration Release
```
Then run `launch.bat` or `.\bin\Release\Pebble.exe`. See [CONFIGURATION.md](./CONFIGURATION.md) for settings, hotkeys, and AI provider setup.
