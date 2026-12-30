# Pebble Configuration Guide

All Pebble settings and local workspace data are stored **strictly locally** under `%LocalAppData%\Pebble\`:

- **Settings:** `settings.json` (with automatic `settings.json.bak` recovery)
- **Clipboard History:** `clipboard_history.json` (optional; toggleable in **Settings → Advanced**, never uploaded or logged)
- **Notes Workspace:** `notes.json` (with automatic `notes.json.bak` recovery; legacy `scratchpad.md` is imported non-destructively on first run)
- **Diagnostic Log:** `pebble.log` (size-capped at 256 KB; errors/warnings only, never logs clipboard or note text)

Settings are organized into four tabs (**Appearance**, **Behavior**, **Modules**, and **Advanced**).

---

## Controls & Shortcuts

| Action | How |
| --- | --- |
| **Show / Hide Pebble (Global)** | `Ctrl + Alt + Space` (configurable in **Behavior**) |
| **Expand / Collapse (Global)** | `Ctrl + Alt + E` (configurable in **Behavior**) |
| **Reset Position (Global)** | `Ctrl + Alt + R` (or Tray → **Reset Position**) |
| **Click-Through Mode (Global)** | `Ctrl + Shift + P` |
| **Media Play / Pause (Optional Global)** | Enable `Ctrl + Alt + M` in **Behavior** |
| **Search Clipboard / Notes (In-app)** | `Ctrl + F` |
| **New Note (In-app)** | `Ctrl + N` |
| **Save Note Immediately (In-app)** | `Ctrl + S` |
| **Clear Search / Exit Focus (In-app)** | `Esc` |
| Move widget | Left-click and drag anywhere on the card |
| Refresh all data | Click the bottom-left `↻ Updated …` button |
| Open Settings | `⋯` → **Settings…** or Tray icon → **Settings…** |

---

## Top CPU Consumers

- **Percentage Convention:** Total-system normalized (`0–100%`), matching Windows Task Manager:
  `cpu% = (ΔKernel + ΔUser) / (ΔWallClock × LogicalCores) × 100`
- **Identity Tracking:** Uses Win32 `GetProcessTimes` creation timestamp alongside PID so reused PIDs never produce bogus spikes.
- **Configuration (Settings → Advanced):** Choose `4`, `6`, `10`, or `15` processes shown and refresh interval (`2s`, `3s`, or `5s`).
- **Low Overhead:** Polling runs only when Pebble is visible, Expanded, and the **TOP CPU** section is uncollapsed.

---

## Clipboard Manager

- **Capture:** Event-driven `WM_CLIPBOARDUPDATE` listener with retry handling for transient Win32 clipboard locks.
- **Classification:** Automatically badges entries as `URL`, `CODE`, `MULTI`, or `TEXT`.
- **Controls:** Instant search, filter chips (`All`, `Pinned`, `URL`, `Code`, `Text`), `Pin`/`Unpin`, `More`/`Less` expand for long snippets, `Copy` back to system clipboard, individual delete (`×`), and `Clear` (removes unpinned only).
- **Privacy & Persistence:** Local-only; disable **Persist clipboard history locally across restarts** in **Settings → Advanced** to switch to memory-only mode.

---

## Notes Workspace

- **Multi-note Local Storage:** Create, rename, search, pin/unpin, copy all, and delete notes (with 8-second one-click **Undo**).
- **Autosave:** Debounced atomic saves (`450ms`) plus immediate flush on note switch, `Ctrl+S`, or shutdown, with live status (`Saved`, `Saving…`, `Save error`).
- **Lightweight Markdown Preview:** Toggle **Preview** to render `#` / `##` / `###` headings, `-` bullet lists, fenced/inline code, bold text, and **interactive clickable checklists** (`- [ ]` / `- [x]`).

---

## Weather, Media & Telemetry

- **Weather:** Bandar Abbas, Iran (`27.1865° N, 56.2808° E`, `Asia/Tehran`) via Open-Meteo (no API key required).
- **Now Playing:** Native Windows SMTC (`GetSessions()`) displays all active playing and paused media sessions as independent stacked cards (no browser extension or external bridge needed), with per-session playback controls, artwork caching, and Core Audio endpoint volume & device switcher.
- **Diagnostics:** **Settings → Advanced** shows active GPU backend (`NVML`, `nvidia-smi`, `PDH`), SMTC sessions, network reachability probe, hotkey status, and cache/config controls.
