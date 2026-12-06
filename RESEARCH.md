# Desktop Widget & Companion Research (`RESEARCH.md`)

This document captures comparative product research across modern Windows desktop widgets, Rainmeter ecosystems, and SMTC media widgets, alongside our full codebase audit and prioritized improvements for **Pebble**.

---

## 1. Comparative Landscape & Patterns Studied

| Project / Ecosystem | Strengths Worth Adopting | Pitfalls / Weaknesses to Avoid |
|---|---|---|
| **OpenWidget** (`alztrk/OpenWidget`) | Native C#/.NET borderless widget, multi-monitor/DPI awareness, single-line HUD compact mode, global toggle shortcut, **SMTC media session switching**, **Game Mode / fullscreen backoff**, quick utility shortcuts, Open-Meteo caching. | Mixing too many unrelated cards (finance/crypto tickers, scratchpads, clipboard history) blurs focus. |
| **MicaStats** (`manoi-bms/MicaStats`) | Calm Fluent/iStat-inspired information hierarchy, real-time CPU/GPU/VRAM/disk/network metrics, **diagnostics transparency**. | Taskbar menu + built-in note/capture suites turn a lightweight monitor into a multi-app suite. |
| **Rainmeter + SMTC skins** (`SquarePlayer`, `RoundPlayer`, Fluent/Material skins) | **Event-driven Windows SMTC hooks**, hover-revealed extra details, subtle **sparkline trends** for CPU/GPU/VRAM instead of heavy gauges, 1s–2s sampling budgets, `@Variables` theme tokens. | Heavy third-party plugin chains (HWiNFO/Lua bridges) or `Update=100` loops waste CPU when idle. |
| **Taskbar / Bar Media Widgets** (`WINbar`, `WidBar`, `now-playing-taskbar-widget`) | Live progress interpolation via `TimelineProperties` (`Position + (UtcNow - LastUpdatedTime)`), interactive seekbars, **capability-gated shuffle/repeat controls**, zero-API-key native SMTC integration. | Showing non-functional buttons for players (like browsers) that don't support Shuffle/Repeat breaks trust. |
| **AeroNotch** (`eddjnr/aeronotch`) & **Dynamic Notch utilities** | Quick-summon spatial predictability and restrained micro-animations when tracks or states change. | Top-edge notch placement often collides with maximized window title bars/tabs on Windows. |
| **Freebuff Desktop** (`CodebuffAI/freebuff`) | Focused clarity for developer/agent workflows. | Heavy Electron/agent UI patterns are incompatible with a subtle desktop companion. |

---

## 2. Full Audit Findings (Current Pebble Codebase)

1. **System Telemetry Overhead & GPU Accuracy (`SystemMonitorService.cs`):**
   - `QueryNvidiaSmi()` spawned a `nvidia-smi.exe` child process every 6–10 seconds, causing avoidable process-creation churn. `C:\Windows\System32\nvml.dll` is present natively and allows sub-millisecond in-process NVML queries (`nvmlDeviceGetUtilizationRates`, `nvmlDeviceGetMemoryInfo`, `nvmlDeviceGetTemperature`), keeping `nvidia-smi` strictly as fallback.
   - `QueryPdhGpu()` cached per-PID `GPU Engine` instances once at startup, losing track of newly started GPU processes and eroding to `0` as initial PIDs exited.
   - Process CPU % on first sample reported `0%` without a warmup baseline, and `WorkingSet64` double-counted shared Chromium DLL pages compared with private memory.
2. **Polling Architecture (`MainWindow.xaml.cs`):**
   - Five separate `DispatcherTimer` instances (`_clockTimer`, `_fastTimer`, `_weatherTimer`, `_aiTimer`, `_mediaTimer`) ticked independently; consolidated into a single 1-second coordinator tick with dirty-checking and due-interval gating, pausing telemetry when hidden.
   - Startup `MainWindow_Loaded` waited on external calls before first vital paint; immediate initial fast sample + non-blocking external refreshes eliminates startup `--` / `0%` lag.
3. **Media Control Gaps (`MediaControlService.cs`):**
   - Thumbnail bytes were re-read from WinRT streams on every refresh instead of caching by track identity (`SourceApp + Title + Artist + Album`).
   - Lacked `TimelineProperties` (`StartTime`, `EndTime`, `Position`, `LastUpdatedTime`), seeking (`TryChangePlaybackPositionAsync`), capability-gated `Shuffle`/`Repeat` (`TryChangeShuffleActiveAsync`, `TryChangeAutoRepeatModeAsync`), and multi-session switching (`GetSessions()`).
4. **Network Reachability (`NetworkMonitorService.cs`):**
   - Connectivity relied only on ICMP `Ping` (`1.1.1.1` / `8.8.8.8`), causing false `"Offline"` reports on ICMP-blocking networks/VPNs, and used `GetIPv4Statistics()` instead of `GetIPStatistics()` (IPv4 + IPv6).
5. **Settings & Visual UX (`SettingsWindow.xaml`, `MainWindow.xaml`):**
   - Settings grew into a single long scroll form; organizing into **Appearance**, **Behavior**, **Modules**, and **Advanced** tabs with live diagnostics keeps it effortless for normal users while surfacing power controls cleanly.
   - Multi-monitor clamping should clamp against the active monitor's `WorkingArea` (respecting taskbar bounds) rather than only the combined `VirtualScreen`.

---

## 3. Prioritized Improvements (Implemented in This Pass)

1. **Unified Scheduler & Telemetry Engine:** Single lightweight coordinator tick, in-process `nvml.dll` P/Invoke (zero process spawn), refreshed PDH GPU fallback, accurate private memory process accounting, IPv4+IPv6 net stats, TCP fallback for connectivity checks, and optional auto-hide during fullscreen apps.
2. **Rich Event-Driven Now Playing:** Multi-session switcher pills (`Spotify`, `Edge`, `Chrome`, `VLC`, etc.), cached artwork, smooth track-change crossfade & hover-marquee for long titles, interpolated progress bar with click/drag seek + `-10s / +10s`, capability-gated Shuffle & Repeat toggles, and Core Audio Master Mute/Volume control (`IAudioEndpointVolume`).
3. **Subtle Telemetry Sparklines:** 20-sample trend curves for CPU, RAM, and GPU with quiet load indicators (`Idle` / `Normal` / `Busy` / `Heavy`).
4. **Tehran Weather & Honest Failure States:** `18° · Clear` and `↑ 22° ↓ 11°` formatting, 4-day compact forecast strip, and explicit stale-age / unavailable badges.
5. **Polished Compact ↔ Expanded Hierarchy + Optional Quick Actions:** Better horizontal balance in Expanded mode (`356px`), optional compact utility strip (`Terminal`, `Task Manager`, `Downloads`, `Mute`, double-click `Lock`), configurable Widget Scale (`90%–125%`), and 4-tab Settings UX with live diagnostics and cache controls.
