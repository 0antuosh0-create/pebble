# Pebble Configuration Guide

All Pebble settings and optional API keys are stored **strictly locally** under:

- **Settings:** `%LocalAppData%\Pebble\settings.json`
- **Local AI Keys:** `%LocalAppData%\Pebble\secrets.local.json`

Settings are organized into four tabs (**Appearance**, **Behavior**, **Modules**, and **Advanced**).

---

## Controls & Shortcuts

| Action | How |
| --- | --- |
| **Show / Hide Pebble (Global)** | Press **`Ctrl + Alt + Space`** anywhere in Windows (configurable in **Behavior**) |
| **Expand / Collapse (Global)** | Press **`Ctrl + Alt + E`** anywhere in Windows (configurable in **Behavior**; stays anchor-safe) |
| **Reset Position (Global)** | Press **`Ctrl + Alt + R`** anywhere in Windows (or Tray → **Reset Position**; preserves Compact/Expanded state) |
| **Click-Through Mode (Global)** | Press **`Ctrl + Shift + P`** globally, or toggle in Tray / Context Menu |
| **Media Play / Pause (Optional Global)** | Enable **`Ctrl + Alt + M`** in **Behavior → Global Shortcuts** |
| Move widget | Left-click and drag anywhere on the card |
| Refresh all data | Click the unified `↻ Updated …` pill at the bottom-left |
| Toggle Compact / Expanded | Double-click header or click the top-right chevron |
| Collapse / Expand secondary panels | Click the **CALENDAR**, **AI & API**, or **INTERNET** section header |
| Switch Media Session | Click player pills (`Spotify`, `Edge`, `Chrome`, etc.) in the **NOW PLAYING** header |
| Seek / Volume | Click or drag the seekbar; use `-10` / `+10` or the compact Master Volume slider |
| Lock PC Quick Action | **Double-click** the Lock icon in Quick Actions (prevents accidental clicks) |
| Open Settings | `⋯` → **Settings...** or Tray icon → **Settings...** |

### Show / Hide Hotkey Presets
Configurable in **Settings → Behavior → Show / Hide Widget**:
- `Ctrl + Alt + Space` (default)
- `Ctrl + Shift + Space`
- `Win + Alt + Space`
- `Ctrl + F12`

If another application already holds a shortcut, Settings displays a conflict notice and diagnostic status so you can select another preset.

### Expand / Collapse Hotkey Presets
Configurable in **Settings → Behavior → Expand / Collapse**:
- `Ctrl + Alt + E` (default)
- `Ctrl + Shift + E`
- `Win + Alt + E`
- `Ctrl + F11`

---

## Weather (Tehran, Iran)

- Explicitly configured for **Tehran, Iran** (`35.6892° N, 51.3890° E`, `Asia/Tehran` timezone) via **Open-Meteo** (no API key required, no IP-geolocation drift).
- Displays current temperature, condition, `↑ High ↓ Low`, feels-like, humidity, wind speed, and a 4-day forecast (`TODAY` + next 3 days, `°C` or `°F`).
- Handles network disconnection, stale cache (`cached Xm ago`), and API `429` rate limits without fabricating data.

---

## Now Playing (Windows SMTC & Core Audio)

- Uses Windows' native `GlobalSystemMediaTransportControlsSessionManager` (`Windows.Media.Control`) for track/timeline metadata and Core Audio (`IAudioEndpointVolume`) for system volume/mute.
- **Session Switcher:** When two or more media players are active simultaneously (e.g. Spotify + Edge/Chrome), lightweight player pills let you switch control instantly.
- **Timeline & Seek:** Displays live-interpolated elapsed/remaining time with a clickable/draggable seekbar and `-10s` / `+10s` buttons.
- **Shuffle & Repeat:** Automatically enabled when exposed by the active player (for example Spotify) and cleanly disabled when unsupported (such as browser tabs).
- **Compact Mode:** Shows a mini single-line track indicator with a Play/Pause button and hairline progress bar.

---

## Behavior, Scale & Diagnostics

- **Appearance → Widget Scale:** `90%`, `100%`, `115%`, or `125%`.
- **Behavior → Start with Windows:** Enabled by default on first run via user-level `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` (launching quietly with `--startup` and no focus steal), and honors Windows Task Manager's `StartupApproved\Run` setting. Disabling cleanly deletes the startup entry.
- **Behavior → Telemetry Cadence:** `Snappy (1s)`, `Balanced (2s)`, or `Power Saver (4s)`.
- **Behavior → Auto-Hide Fullscreen:** Quietly hides Pebble whenever a fullscreen game or video covers the monitor.
- **Advanced → Diagnostics & Maintenance:** Displays active GPU backend (`NVML`, `nvidia-smi`, or `PDH`), live SMTC sessions, network reachability probe (`ICMP` / `TCP`), and buttons to clear caches or open `%LocalAppData%\Pebble`.

---

## AI & API Providers

Pebble polls AI usage every 60 seconds (when Expanded & enabled) using modular `IAiUsageProvider` implementations and never fabricates unavailable numbers:
- **Ollama (Local):** `http://127.0.0.1:11434` (`/api/ps`, `/api/tags`)
- **OpenRouter:** `OPENROUTER_API_KEY` or local key (`/api/v1/key`)
- **OpenAI:** `OPENAI_ADMIN_KEY` or local admin key (`/v1/organization/usage/completions`)
- **Anthropic:** `ANTHROPIC_ADMIN_KEY` or local admin key (`/v1/organizations/usage_report/messages`)
- **Local CLI Logs:** Optional scan of today's `.jsonl` session logs under `~/.claude/projects` and `~/.codex/sessions`.
