# Pebble — Performance Baseline

Captured on **2026-12-30** prior to implementing Upgrade 1 (Resource Optimization & Rendering Efficiency) and Upgrade 2 (Multi-Session SMTC).

## Hardware & Runtime Environment

- **OS:** Windows (x64), 12 logical CPU cores
- **Framework:** `.NET Framework 4.8` (C# 5, MSBuild `v4.0.30319`)
- **GPUs:** Intel(R) UHD Graphics (`32.0.101.6733`) + NVIDIA GeForce RTX 3050 6GB Laptop GPU (`32.0.16.2124`) — Optimus laptop
- **Baseline Rendering Mode:** `RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly` (set in `App.xaml.cs` static constructor)
- **Live SMTC Sessions Present:** 2 (`MSEdge` Paused, `Spotify.exe` Paused)

## Verified Baseline Measurements

### A. Cold Start (Compact Mode, `310×231`, 5s warm-up + 10s sample)

| Metric | Baseline |
|---|---:|
| Startup time (to visible `Pebble` HWND) | `495 ms` |
| 10s CPU delta | `0.6875 s` |
| CPU % (total system, 12 cores) | `0.57%` |
| CPU % (single-core equivalent) | `6.86%` |
| Working Set | `133.18 MB → 137.97 MB` |
| Private Bytes | `113.89 MB → 117.24 MB` |
| Handle count | `937 → 947` |
| Thread count | `34 → 34` |

### B. Steady-State Expanded (PID 5772, 10s sample)

| Metric | Baseline |
|---|---:|
| 10s CPU delta | `0.4688 s` |
| CPU % (total system, 12 cores) | `0.39%` |
| CPU % (single-core equivalent) | `4.68%` |
| Working Set | `164.83 MB` |
| Private Bytes | `129.14 MB` |
| Handle count | `1,093` |
| Thread count | `34` (`24 Wait/UserRequest`, `6 Wait/EventPairLow`, `2 Running`, `2 Wait/ExecutionDelay`) |

## Key Root Causes Identified

1. **Software rendering overhead:** `RenderMode.SoftwareOnly` forced CPU rasterization even though Intel graphics DLLs (`igc64.dll` 81.15 MB, `media_bin_64.dll` 32.45 MB, `igd9trinity64.dll` 25.58 MB, `igd9dxva64.dll` 23.05 MB) were already mapped into the process.
2. **Polling overhead:** Backup SMTC poll ran every 12s despite WinRT event notifications; `TimelinePropertiesChanged` triggered full SMTC metadata + thumbnail re-reads; `Process.GetProcesses()` fired independently in `SystemMonitorService` and `DevActivityService`.
3. **Unnecessary allocations:** `CpuMonitorService` allocated new dictionaries/lists/StringBuilders every cycle; `UpdateSparkline` replaced `PointCollection` every tick; `DropShadowEffect` in `WidgetMenuHelper` was unfrozen.
4. **SMTC single-session limitations:** `MediaControlService` tracked only one `_hookedSession`, deduplicated pills by display label (collapsing multiple tabs from the same browser), kept only one cached thumbnail, and routed all transport buttons through `PickBestSession()`.

## Heavy Loaded Modules (Baseline PID 5772)

| Module | Size (MB) |
|---|---:|
| `igc64.dll` | `81.15` |
| `media_bin_64.dll` | `32.45` |
| `igd9trinity64.dll` | `25.58` |
| `nvml.dll` | `23.43` |
| `PresentationFramework.ni.dll` | `23.39` |
| `igd9dxva64.dll` | `23.05` |
| `mscorlib.ni.dll` | `22.06` |
| `System.Windows.Forms.ni.dll` | `16.93` |
| `System.Web.ni.dll` | `16.23` |
| `PresentationCore.ni.dll` | `14.51` |
