using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using Pebble.Models;

namespace Pebble.Services
{
    public class AdvisorActionResult
    {
        public bool Success { get; set; }
        public string Message { get; set; }
    }

    public class BottleneckAdvisorService
    {
        private static readonly HashSet<string> ProtectedSystemNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "idle",
            "system",
            "system idle process",
            "registry",
            "memory compression",
            "smss",
            "csrss",
            "wininit",
            "services",
            "lsass",
            "lsm",
            "svchost",
            "dwm",
            "desktop window mgr",
            "explorer",
            "fontdrvhost",
            "conhost",
            "sihost",
            "ctfmon",
            "dllhost",
            "taskhostw",
            "wmiprvse",
            "winlogon",
            "spoolsv",
            "searchindexer",
            "securityhealthservice",
            "msmpeng",
            "audiodg",
            "shellexperiencehost",
            "startmenuexperiencehost",
            "runtimebroker",
            "windows / system"
        };

        private static readonly HashSet<string> WslNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "vmmem",
            "vmmemwsl"
        };

        private static readonly HashSet<string> LocalAiNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ollama",
            "ollama_app",
            "ollama app",
            "llama",
            "llama-server",
            "llama-cli",
            "koboldcpp",
            "lm studio",
            "lmstudio"
        };

        private static readonly HashSet<string> BrowserNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "chrome",
            "msedge",
            "edge",
            "msedgewebview2",
            "webview2",
            "firefox",
            "brave",
            "opera",
            "vivaldi",
            "arc"
        };

        private readonly Dictionary<BottleneckKind, DateTime> _conditionSinceUtc = new Dictionary<BottleneckKind, DateTime>();

        public static bool IsProtectedSystemProcess(string nameOrDisplay)
        {
            if (string.IsNullOrWhiteSpace(nameOrDisplay))
            {
                return true;
            }
            string key = NormalizeKey(nameOrDisplay);
            return ProtectedSystemNames.Contains(key) || ProtectedSystemNames.Contains(nameOrDisplay.Trim());
        }

        public static string NormalizeKey(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return string.Empty;
            }
            string trimmed = name.Trim().ToLowerInvariant();
            if (trimmed.EndsWith(".exe"))
            {
                trimmed = trimmed.Substring(0, trimmed.Length - 4);
            }
            return trimmed;
        }

        public void ResetWindows()
        {
            _conditionSinceUtc.Clear();
        }

        public BottleneckAlert Evaluate(SystemSnapshot snap, AppSettings settings, DateTime utcNow)
        {
            if (snap == null || settings == null || !settings.EnableBottleneckAdvisor)
            {
                _conditionSinceUtc.Clear();
                return null;
            }

            if (settings.AdvisorSnoozedUntilUtcTicks > 0 && utcNow.Ticks < settings.AdvisorSnoozedUntilUtcTicks)
            {
                return null;
            }

            HashSet<string> ignored = BuildIgnoredSet(settings);
            List<ProcessConsumerItem> procs = (snap.AdvisorProcesses != null && snap.AdvisorProcesses.Count > 0)
                ? snap.AdvisorProcesses
                : (snap.TopProcesses ?? new List<ProcessConsumerItem>());

            int sustainedSec = Math.Max(1, settings.AdvisorSustainedSeconds);

            // Find dominant unignored consumers and detect if the leading culprit was intentionally whitelisted
            ProcessConsumerItem topRamAll = FindHighestRam(procs, null);
            ProcessConsumerItem topRamUser = FindHighestRam(procs, ignored);
            bool topRamWasIgnored = topRamAll != null && IsIgnoredItem(topRamAll, ignored) &&
                                    (topRamUser == null || topRamUser.MemoryBytes < 256L * 1024L * 1024L);

            ProcessConsumerItem topCpuAll = FindHighestCpu(procs, null);
            ProcessConsumerItem topCpuUser = FindHighestCpu(procs, ignored);
            bool topCpuWasIgnored = topCpuAll != null && IsIgnoredItem(topCpuAll, ignored) &&
                                    topCpuAll.CpuPercent > settings.AdvisorSingleProcessCpuPercent &&
                                    (topCpuUser == null || topCpuUser.CpuPercent < 15.0);

            bool ramHot = snap.RamPercent > settings.AdvisorRamThresholdPercent && !topRamWasIgnored;
            bool cpuHot = (snap.CpuPercent > settings.AdvisorCpuThresholdPercent && !topCpuWasIgnored) ||
                          (topCpuUser != null && topCpuUser.CpuPercent > settings.AdvisorSingleProcessCpuPercent);

            double? vramPct = null;
            if (snap.GpuAvailable && snap.VramUsedGb.HasValue && snap.VramTotalGb.HasValue && snap.VramTotalGb.Value > 0.1)
            {
                vramPct = (snap.VramUsedGb.Value / snap.VramTotalGb.Value) * 100.0;
            }

            bool gpuTempHot = snap.GpuAvailable && snap.GpuTempCelsius.HasValue && snap.GpuTempCelsius.Value > settings.AdvisorGpuTempThresholdC;
            bool gpuVramHot = vramPct.HasValue && vramPct.Value > settings.AdvisorGpuVramThresholdPercent && !IsAiIgnoredOnGpu(procs, ignored);
            bool diskLow = snap.SystemDriveFreeGb.HasValue && snap.SystemDriveFreeGb.Value < settings.AdvisorDiskFreeThresholdGb;

            bool sustainedTemp = UpdateCondition(BottleneckKind.GpuTemp, gpuTempHot, utcNow, sustainedSec);
            bool sustainedRam = UpdateCondition(BottleneckKind.HighRam, ramHot, utcNow, sustainedSec);
            bool sustainedCpu = UpdateCondition(BottleneckKind.HighCpu, cpuHot, utcNow, sustainedSec);
            bool sustainedVram = UpdateCondition(BottleneckKind.GpuVram, gpuVramHot, utcNow, sustainedSec);
            bool sustainedDisk = UpdateCondition(BottleneckKind.LowDiskSpace, diskLow, utcNow, sustainedSec);

            if (sustainedTemp)
            {
                return BuildGpuTempAlert(snap, topCpuUser ?? topRamUser, utcNow);
            }
            if (sustainedRam)
            {
                return BuildHighRamAlert(snap, topRamUser, utcNow);
            }
            if (sustainedCpu)
            {
                return BuildHighCpuAlert(snap, topCpuUser, utcNow);
            }
            if (sustainedVram)
            {
                return BuildGpuVramAlert(snap, vramPct.Value, topRamUser, utcNow);
            }
            if (sustainedDisk)
            {
                return BuildLowDiskAlert(snap.SystemDriveFreeGb.Value, utcNow);
            }

            return null;
        }

        private bool UpdateCondition(BottleneckKind kind, bool active, DateTime utcNow, int sustainedSec)
        {
            if (!active)
            {
                _conditionSinceUtc.Remove(kind);
                return false;
            }

            DateTime since;
            if (!_conditionSinceUtc.TryGetValue(kind, out since))
            {
                _conditionSinceUtc[kind] = utcNow;
                return false;
            }

            return (utcNow - since).TotalSeconds >= sustainedSec;
        }

        private static HashSet<string> BuildIgnoredSet(AppSettings settings)
        {
            HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (settings.AdvisorIgnoredApps != null)
            {
                foreach (string entry in settings.AdvisorIgnoredApps)
                {
                    string k = NormalizeKey(entry);
                    if (!string.IsNullOrEmpty(k))
                    {
                        set.Add(k);
                    }
                }
            }
            return set;
        }

        private static bool IsIgnoredItem(ProcessConsumerItem item, HashSet<string> ignored)
        {
            if (item == null || ignored == null || ignored.Count == 0)
            {
                return false;
            }
            string rawKey = NormalizeKey(item.RawProcessName);
            string dispKey = NormalizeKey(item.DisplayName);
            return (!string.IsNullOrEmpty(rawKey) && ignored.Contains(rawKey)) ||
                   (!string.IsNullOrEmpty(dispKey) && ignored.Contains(dispKey));
        }

        private static bool IsAiIgnoredOnGpu(List<ProcessConsumerItem> procs, HashSet<string> ignored)
        {
            if (ignored == null || ignored.Count == 0 || procs == null)
            {
                return false;
            }
            foreach (ProcessConsumerItem item in procs)
            {
                if (IsLocalAi(item) && IsIgnoredItem(item, ignored))
                {
                    return true;
                }
            }
            return false;
        }

        private static ProcessConsumerItem FindHighestRam(List<ProcessConsumerItem> procs, HashSet<string> ignored)
        {
            ProcessConsumerItem best = null;
            for (int i = 0; i < procs.Count; i++)
            {
                ProcessConsumerItem p = procs[i];
                if (ignored != null && IsIgnoredItem(p, ignored))
                {
                    continue;
                }
                if (best == null || p.MemoryBytes > best.MemoryBytes)
                {
                    best = p;
                }
            }
            return best;
        }

        private static ProcessConsumerItem FindHighestCpu(List<ProcessConsumerItem> procs, HashSet<string> ignored)
        {
            ProcessConsumerItem best = null;
            for (int i = 0; i < procs.Count; i++)
            {
                ProcessConsumerItem p = procs[i];
                if (ignored != null && IsIgnoredItem(p, ignored))
                {
                    continue;
                }
                if (best == null || p.CpuPercent > best.CpuPercent)
                {
                    best = p;
                }
            }
            return best;
        }

        private static BottleneckAlert BuildHighRamAlert(SystemSnapshot snap, ProcessConsumerItem culprit, DateTime utcNow)
        {
            string ramPctStr = string.Format(CultureInfo.InvariantCulture, "{0:F0}%", snap.RamPercent);
            if (culprit == null)
            {
                return new BottleneckAlert
                {
                    Kind = BottleneckKind.HighRam,
                    SeverityLevel = snap.RamPercent >= 93 ? 2 : 1,
                    Title = "High Memory Pressure",
                    CulpritDisplayName = "Windows / System",
                    CulpritProcessKey = "system",
                    CulpritMetricText = ramPctStr,
                    PillText = string.Format("RAM {0} · System cache/kernel", ramPctStr),
                    Suggestion = "System memory is above threshold with no single runaway user app. Inspect drivers or Page Pool in Task Manager.",
                    ActionType = BottleneckActionType.OpenTaskManager,
                    ActionLabel = "Task Manager",
                    RequiresConfirmation = false,
                    IsProtectedSystem = true,
                    TriggeredAtUtc = utcNow
                };
            }

            string memText = FormatBytes(culprit.MemoryBytes);
            string procLabel = culprit.InstanceCount > 1
                ? string.Format("{0} ({1} procs)", culprit.DisplayName, culprit.InstanceCount)
                : culprit.DisplayName;

            BottleneckAlert alert = new BottleneckAlert
            {
                Kind = BottleneckKind.HighRam,
                SeverityLevel = snap.RamPercent >= 93 ? 2 : 1,
                Title = "High RAM Pressure",
                CulpritDisplayName = culprit.DisplayName,
                CulpritProcessKey = ResolveProcessKey(culprit),
                CulpritMetricText = memText,
                PillText = string.Format("RAM {0} · {1} ({2})", ramPctStr, culprit.DisplayName, memText),
                TargetPids = culprit.ProcessIds ?? new int[0],
                TriggeredAtUtc = utcNow
            };

            ApplyTailoredGuidance(alert, culprit, procLabel, memText, false);
            return alert;
        }

        private static BottleneckAlert BuildHighCpuAlert(SystemSnapshot snap, ProcessConsumerItem culprit, DateTime utcNow)
        {
            string totalCpuStr = string.Format(CultureInfo.InvariantCulture, "{0:F0}%", snap.CpuPercent);
            if (culprit == null || culprit.CpuPercent < 8.0)
            {
                return new BottleneckAlert
                {
                    Kind = BottleneckKind.HighCpu,
                    SeverityLevel = snap.CpuPercent >= 95 ? 2 : 1,
                    Title = "Sustained High CPU",
                    CulpritDisplayName = "Windows / System",
                    CulpritProcessKey = "system",
                    CulpritMetricText = totalCpuStr,
                    PillText = string.Format("CPU {0} · System/background load", totalCpuStr),
                    Suggestion = "Total CPU load stayed high without one clear user process. Open Task Manager to inspect services and interrupts.",
                    ActionType = BottleneckActionType.OpenTaskManager,
                    ActionLabel = "Task Manager",
                    RequiresConfirmation = false,
                    IsProtectedSystem = true,
                    TriggeredAtUtc = utcNow
                };
            }

            string cpuText = string.Format(CultureInfo.InvariantCulture, "{0:F0}% CPU", culprit.CpuPercent);
            string procLabel = culprit.InstanceCount > 1
                ? string.Format("{0} ({1} procs)", culprit.DisplayName, culprit.InstanceCount)
                : culprit.DisplayName;

            BottleneckAlert alert = new BottleneckAlert
            {
                Kind = BottleneckKind.HighCpu,
                SeverityLevel = (snap.CpuPercent >= 95 || culprit.CpuPercent >= 75) ? 2 : 1,
                Title = "Sustained High CPU",
                CulpritDisplayName = culprit.DisplayName,
                CulpritProcessKey = ResolveProcessKey(culprit),
                CulpritMetricText = cpuText,
                PillText = string.Format("CPU {0} · {1} ({2})", totalCpuStr, culprit.DisplayName, cpuText),
                TargetPids = culprit.ProcessIds ?? new int[0],
                TriggeredAtUtc = utcNow
            };

            ApplyTailoredGuidance(alert, culprit, procLabel, cpuText, true);
            return alert;
        }

        private static BottleneckAlert BuildGpuVramAlert(SystemSnapshot snap, double vramPct, ProcessConsumerItem likelyHost, DateTime utcNow)
        {
            double used = snap.VramUsedGb ?? 0;
            double total = snap.VramTotalGb ?? 0;
            string vramText = string.Format(CultureInfo.InvariantCulture, "{0:F1}/{1:F1} GB", used, total);

            if (likelyHost != null && IsLocalAi(likelyHost))
            {
                return new BottleneckAlert
                {
                    Kind = BottleneckKind.GpuVram,
                    SeverityLevel = vramPct >= 96 ? 2 : 1,
                    Title = "GPU VRAM Near Limit",
                    CulpritDisplayName = likelyHost.DisplayName,
                    CulpritProcessKey = ResolveProcessKey(likelyHost),
                    CulpritMetricText = vramText,
                    PillText = string.Format("VRAM {0:F0}% · {1} ({2})", vramPct, likelyHost.DisplayName, vramText),
                    Suggestion = string.Format("VRAM is {0} full while {1} is running. Unload idle local LLM layers or stop the runner.", vramText, likelyHost.DisplayName),
                    ActionType = BottleneckActionType.KillProcessGroup,
                    ActionLabel = "Stop Runner",
                    RequiresConfirmation = true,
                    TargetPids = likelyHost.ProcessIds ?? new int[0],
                    TriggeredAtUtc = utcNow
                };
            }

            return new BottleneckAlert
            {
                Kind = BottleneckKind.GpuVram,
                SeverityLevel = vramPct >= 96 ? 2 : 1,
                Title = "GPU VRAM Saturation",
                CulpritDisplayName = !string.IsNullOrEmpty(snap.GpuName) ? snap.GpuName : "GPU",
                CulpritProcessKey = "gpu-vram",
                CulpritMetricText = vramText,
                PillText = string.Format("VRAM {0:F0}% · {1}", vramPct, vramText),
                Suggestion = "Dedicated GPU memory is almost full, which can cause stuttering. Close GPU-heavy tabs, renders, or game overlays.",
                ActionType = BottleneckActionType.OpenTaskManager,
                ActionLabel = "Task Manager",
                RequiresConfirmation = false,
                IsProtectedSystem = true,
                TriggeredAtUtc = utcNow
            };
        }

        private static BottleneckAlert BuildGpuTempAlert(SystemSnapshot snap, ProcessConsumerItem topProc, DateTime utcNow)
        {
            double tempC = snap.GpuTempCelsius ?? 0;
            string tempStr = string.Format(CultureInfo.InvariantCulture, "{0:F0}°C", tempC);

            return new BottleneckAlert
            {
                Kind = BottleneckKind.GpuTemp,
                SeverityLevel = tempC >= 90 ? 2 : 1,
                Title = "High GPU Temperature",
                CulpritDisplayName = !string.IsNullOrEmpty(snap.GpuName) ? snap.GpuName : (topProc != null ? topProc.DisplayName : "GPU"),
                CulpritProcessKey = topProc != null ? ResolveProcessKey(topProc) : "gpu-thermal",
                CulpritMetricText = tempStr,
                PillText = string.Format("GPU Hot {0} · Thermal throttling risk", tempStr),
                Suggestion = "GPU stayed above thermal threshold. Check laptop/case airflow, switch to Balanced power, or pause sustained 3D/AI work.",
                ActionType = BottleneckActionType.OpenTaskManager,
                ActionLabel = "Task Manager",
                RequiresConfirmation = false,
                IsProtectedSystem = true,
                TriggeredAtUtc = utcNow
            };
        }

        private static BottleneckAlert BuildLowDiskAlert(double freeGb, DateTime utcNow)
        {
            string freeStr = string.Format(CultureInfo.InvariantCulture, "{0:F1} GB free", freeGb);
            return new BottleneckAlert
            {
                Kind = BottleneckKind.LowDiskSpace,
                SeverityLevel = freeGb < 4.0 ? 2 : 1,
                Title = "Low System Drive Space",
                CulpritDisplayName = "System Drive",
                CulpritProcessKey = "system-drive",
                CulpritMetricText = freeStr,
                PillText = string.Format("Disk Low · {0} on C:", freeStr),
                Suggestion = string.Format("Only {0} remains on the Windows drive, which can stall pagefile swaps and updates. Clear temp files or installers.", freeStr),
                ActionType = BottleneckActionType.OpenStorageCleanup,
                ActionLabel = "Storage Settings",
                RequiresConfirmation = false,
                IsProtectedSystem = false,
                TriggeredAtUtc = utcNow
            };
        }

        private static void ApplyTailoredGuidance(BottleneckAlert alert, ProcessConsumerItem culprit, string procLabel, string metricText, bool isCpu)
        {
            string raw = NormalizeKey(culprit.RawProcessName);
            string disp = NormalizeKey(culprit.DisplayName);

            // Hard safety rule first: critical Windows system processes must NEVER allow termination
            if (IsProtectedSystemProcess(raw) || IsProtectedSystemProcess(disp))
            {
                alert.IsProtectedSystem = true;
                alert.ActionType = BottleneckActionType.OpenTaskManager;
                alert.ActionLabel = "Task Manager";
                alert.RequiresConfirmation = false;
                alert.Suggestion = string.Format("{0} is a critical Windows process ({1}). Inspect its child services in Task Manager instead of ending it.",
                    procLabel, metricText);
                return;
            }

            // WSL2 virtual machine
            if (WslNames.Contains(raw) || WslNames.Contains(disp))
            {
                alert.ActionType = BottleneckActionType.WslShutdown;
                alert.ActionLabel = "Shutdown WSL";
                alert.CommandText = "wsl --shutdown";
                alert.RequiresConfirmation = true;
                alert.Suggestion = string.Format("WSL2 ({0}) is holding {1}. Run `wsl --shutdown` when ready to reclaim VM memory.", procLabel, metricText);
                return;
            }

            // Local AI runtimes
            if (IsLocalAi(culprit))
            {
                alert.ActionType = BottleneckActionType.KillProcessGroup;
                alert.ActionLabel = "Stop Runner";
                alert.RequiresConfirmation = true;
                alert.Suggestion = string.Format("{0} is holding {1}. Unload idle models (`ollama stop`) or stop the runner to free memory.", procLabel, metricText);
                return;
            }

            // Grouped Browsers
            if (BrowserNames.Contains(raw) || BrowserNames.Contains(disp))
            {
                alert.ActionType = BottleneckActionType.OpenTaskManager;
                alert.ActionLabel = "Task Manager";
                alert.RequiresConfirmation = false;
                alert.Suggestion = isCpu
                    ? string.Format("{0} is holding {1}. Check active media/WebGL tabs or enable Efficiency Mode.", procLabel, metricText)
                    : string.Format("{0} uses {1} across grouped tabs/workers. Close heavy tabs or turn on Sleeping Tabs.", procLabel, metricText);
                return;
            }

            // General user / dev processes (python, node, custom apps)
            alert.ActionType = BottleneckActionType.KillProcessGroup;
            alert.ActionLabel = "End Process";
            alert.RequiresConfirmation = true;
            alert.Suggestion = string.Format("{0} is holding {1}. Save any active work before ending it, or ignore this app if intentional.", procLabel, metricText);
        }

        private static bool IsLocalAi(ProcessConsumerItem item)
        {
            if (item == null) return false;
            string raw = NormalizeKey(item.RawProcessName);
            string disp = NormalizeKey(item.DisplayName);
            return LocalAiNames.Contains(raw) || LocalAiNames.Contains(disp);
        }

        private static string ResolveProcessKey(ProcessConsumerItem item)
        {
            string raw = NormalizeKey(item != null ? item.RawProcessName : string.Empty);
            if (!string.IsNullOrEmpty(raw))
            {
                return raw;
            }
            return NormalizeKey(item != null ? item.DisplayName : string.Empty);
        }

        public AdvisorActionResult ExecuteAction(BottleneckAlert alert, bool confirmed)
        {
            if (alert == null || alert.ActionType == BottleneckActionType.None)
            {
                return new AdvisorActionResult { Success = false, Message = "No action available." };
            }

            if (alert.RequiresConfirmation && !confirmed)
            {
                return new AdvisorActionResult { Success = false, Message = "Confirmation required before executing." };
            }

            if (alert.ActionType == BottleneckActionType.OpenTaskManager)
            {
                try
                {
                    Process.Start(new ProcessStartInfo("taskmgr.exe") { UseShellExecute = true });
                    return new AdvisorActionResult { Success = true, Message = "Opened Task Manager" };
                }
                catch (Exception ex)
                {
                    return new AdvisorActionResult { Success = false, Message = ex.Message };
                }
            }

            if (alert.ActionType == BottleneckActionType.OpenStorageCleanup)
            {
                try
                {
                    Process.Start(new ProcessStartInfo("ms-settings:storagesense") { UseShellExecute = true });
                    return new AdvisorActionResult { Success = true, Message = "Opened Storage settings" };
                }
                catch
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo("cleanmgr.exe") { UseShellExecute = true });
                        return new AdvisorActionResult { Success = true, Message = "Opened Disk Cleanup" };
                    }
                    catch (Exception ex)
                    {
                        return new AdvisorActionResult { Success = false, Message = ex.Message };
                    }
                }
            }

            if (alert.ActionType == BottleneckActionType.WslShutdown)
            {
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo("wsl.exe", "--shutdown")
                    {
                        CreateNoWindow = true,
                        UseShellExecute = false
                    };
                    using (Process p = Process.Start(psi))
                    {
                        if (p != null)
                        {
                            p.WaitForExit(5000);
                        }
                    }
                    _conditionSinceUtc.Remove(BottleneckKind.HighRam);
                    _conditionSinceUtc.Remove(BottleneckKind.HighCpu);
                    return new AdvisorActionResult { Success = true, Message = "Executed wsl --shutdown" };
                }
                catch (Exception ex)
                {
                    return new AdvisorActionResult { Success = false, Message = "WSL shutdown failed: " + ex.Message };
                }
            }

            if (alert.ActionType == BottleneckActionType.KillProcessGroup)
            {
                if (alert.IsProtectedSystem ||
                    IsProtectedSystemProcess(alert.CulpritProcessKey) ||
                    IsProtectedSystemProcess(alert.CulpritDisplayName))
                {
                    return new AdvisorActionResult { Success = false, Message = "Refused: protected Windows process." };
                }

                int killed = 0;
                int[] pids = alert.TargetPids ?? new int[0];
                for (int i = 0; i < pids.Length; i++)
                {
                    try
                    {
                        using (Process p = Process.GetProcessById(pids[i]))
                        {
                            // Re-verify process name on live PID before terminating
                            if (IsProtectedSystemProcess(p.ProcessName))
                            {
                                continue;
                            }
                            p.Kill();
                            killed++;
                        }
                    }
                    catch
                    {
                    }
                }

                if (killed > 0)
                {
                    _conditionSinceUtc.Remove(alert.Kind);
                    return new AdvisorActionResult
                    {
                        Success = true,
                        Message = string.Format("Ended {0} ({1} proc{2})", alert.CulpritDisplayName, killed, killed == 1 ? "" : "s")
                    };
                }
                return new AdvisorActionResult { Success = false, Message = "Process already exited or requires elevation." };
            }

            return new AdvisorActionResult { Success = false, Message = "Unsupported action." };
        }

        private static string FormatBytes(long bytes)
        {
            double gb = bytes / (1024.0 * 1024.0 * 1024.0);
            if (gb >= 1.0)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:F1} GB", gb);
            }
            double mb = bytes / (1024.0 * 1024.0);
            return string.Format(CultureInfo.InvariantCulture, "{0:F0} MB", mb);
        }
    }
}
