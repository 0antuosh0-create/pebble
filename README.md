# Pebble — Lightweight Windows Desktop Companion

**Pebble** is a lightweight, native desktop utility for Windows 10 and Windows 11 built with C# + WPF (`.NET Framework 4.8`), Win32/Core Audio COM interop, NVML telemetry, and Windows Runtime SMTC APIs. It avoids Electron/WebView2 memory overhead and keeps everyday tools—**Top CPU Consumers**, **Clipboard Manager**, and **Notes**—fast, local, and always within reach.

---

## Features

- **Compact & Expanded Modes:** Clean at-a-glance card (`288px` Compact, `372px` Expanded, scalable `90%–125%`) with time, dual Gregorian + Jalali date, Bandar Abbas weather pill, CPU/RAM/GPU strip with 20-sample sparklines, contextual whisper, dev/network summary, and mini media player.
- **Native Top CPU Consumers:** Real-time per-process CPU monitor powered by Win32 `OpenProcess` + `GetProcessTimes` + `GetProcessMemoryInfo` with monotonic `Stopwatch` deltas and `(PID, CreationTime)` identity tracking (immune to PID reuse). Displays process name, PID, RAM working set, and **total-system normalized CPU%** (`0–100%`, matching Windows Task Manager), with threshold bars, manual refresh, and honest warming-up / empty / error states.
- **Local Clipboard Manager:** Event-driven `WM_CLIPBOARDUPDATE` capture with retry handling for brief Win32 clipboard locks, consecutive deduplication, configurable history limit (`25–200`, default `50`), instant search, content classification & badges (`URL`, `CODE`, `MULTI`, `TEXT`), inline expand/collapse for long entries, pin/unpin, delete individual, clear unpinned, relative timestamps, and optional local-only atomic JSON persistence (`%LocalAppData%\Pebble\clipboard_history.json`). Never uploads or logs clipboard content.
- **Fast Local-First Notes Workspace:** Multiple independent notes with instant creation (`Ctrl+N`), debounced atomic autosave (`%LocalAppData%\Pebble\notes.json` with `.bak` recovery and automatic non-destructive import of legacy `scratchpad.md`), live save-state feedback (`Saved` / `Saving…` / `Save error`), search/filter, pin/unpin, inline rename, delete with 8-second one-click Undo, copy-all, created/modified timestamps, and a lightweight Markdown Preview supporting headings (`#`, `##`, `###`), bullet lists, code blocks/inline code, bold text, and **interactive clickable checklists** (`- [ ]` / `- [x]`).
- **Global Shortcuts:** `Ctrl + Alt + Space` (Show/Hide), `Ctrl + Alt + E` (Expand/Collapse), `Ctrl + Alt + R` (Reset Position), `Ctrl + Shift + P` (Click-Through), optional `Ctrl + Alt + M` (Play/Pause). Inside Pebble: `Ctrl + F` (search Clipboard/Notes), `Ctrl + N` (new note), `Ctrl + S` (flush save), `Esc` (clear search / release focus).
- **Quiet Windows Startup:** Optional startup via `HKCU\...\Run` (`--startup`), launching silently without console windows or focus stealing.
- **Bandar Abbas Weather, AQI & 4-Day Forecast:** Locked to Bandar Abbas, Iran via Open-Meteo (`°C` / `°F`).
- **Multi-Session Now Playing (Native Windows SMTC + Core Audio):** Enumerates all active media sessions via `GlobalSystemMediaTransportControlsSessionManager.GetSessions()`, tracks unique session identity (preserving separate cards even when titles or source apps match), subscribes reactively to `SessionsChanged` / `PlaybackInfoChanged` / `MediaPropertiesChanged` / `TimelinePropertiesChanged` with zero duplicate handlers, caches thumbnails per session, and renders compact stacked cards with **independent per-session Play/Pause, Prev, Next, and seekbar controls** plus shared Master Volume and audio output device switcher. *(Uses native Windows SMTC directly — no browser extension or WebSocket bridge required.)*
- **System Health, Dev Ports & Focus Timer:** GPU telemetry (NVML / `nvidia-smi` / PDH), hardware thermals, bottleneck advisor, grouped terminal/dev activity, local listening ports, Focus Timer, Stay Awake, and Jalali Calendar.
- **4-Tab Settings:** **Appearance**, **Behavior**, **Modules**, and **Advanced** (CPU monitor interval/count, clipboard limit/persistence, diagnostics & cache controls).

---

## Project Structure

```text
Pebble/
├── App.xaml / App.xaml.cs              # Single-instance guard, tray icon, crash logger
├── Pebble.csproj                       # MSBuild project (.NET Framework 4.8 + WinRT SMTC)
├── build.ps1                           # One-command Release/Debug build script
├── Interop/NativeMethods.cs            # Win32 P/Invoke (hotkeys, process times, clipboard)
├── Models/
│   ├── AppSettings.cs                  # Settings & module visibility
│   ├── BottleneckModels.cs             # Bottleneck advisor alert models
│   ├── ProductivityModels.cs           # ClipboardEntry & NoteItem models
│   └── TelemetryModels.cs              # System, CPU monitor, weather, media, network models
├── Services/
│   ├── AppLogger.cs                    # Size-capped local error log (no sensitive content)
│   ├── AtomicFileHelper.cs             # Atomic temp-write + .bak backup/recovery
│   ├── CpuMonitorService.cs            # Native Win32 Top CPU Consumers sampler
│   ├── ClipboardHistoryService.cs      # Local-first Clipboard Manager service
│   ├── NotesWorkspaceService.cs        # Local-first multi-note workspace + legacy migration
│   ├── SystemMonitorService.cs         # CPU/RAM/GPU/Disk/Thermal telemetry
│   ├── DevActivityService.cs           # Terminal/dev processes & local listening ports
│   ├── NetworkMonitorService.cs        # Traffic, reachability & connection inspector
│   ├── MediaControlService.cs          # Windows SMTC media controls
│   ├── AudioControlService.cs          # Core Audio volume & device switcher
│   ├── WeatherService.cs               # Open-Meteo Bandar Abbas weather + AQI
│   ├── BottleneckAdvisorService.cs     # Sustained pressure advisor
│   ├── FocusTimerService.cs            # Focus countdown timer
│   ├── AwakeService.cs                 # SetThreadExecutionState Stay Awake
│   ├── JalaliCalendarHelper.cs         # Solar Hijri calendar utilities
│   ├── PersonalityService.cs           # Contextual status whispers
│   ├── SettingsService.cs              # Atomic settings & startup registry management
│   └── JsonHelper.cs                   # JavaScriptSerializer helper
└── UI/
    ├── MainWindow.xaml / .cs           # Compact & expanded desktop widget
    ├── SettingsWindow.xaml / .cs       # 4-tab Settings + diagnostics
    ├── ThemeManager.cs                 # Paper/Slate palettes & semantic tokens
    ├── MediaSessionCardView.cs         # Reusable per-session SMTC card view
    ├── MarkdownNoteRenderer.cs         # Lightweight Markdown & checklist preview renderer
    ├── WeatherIconHelper.cs            # Frozen vector weather icons
    └── WidgetMenuHelper.cs             # Context & tray menu builders
```

---

## Build & Launch

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Configuration Release
```

Then run `launch.bat` or `.\bin\Release\Pebble.exe`. See [CONFIGURATION.md](./CONFIGURATION.md) for settings, shortcuts, and data locations.
