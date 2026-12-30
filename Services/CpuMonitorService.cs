using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Pebble.Interop;
using Pebble.Models;

namespace Pebble.Services
{
    /// <summary>
    /// Native Win32 process CPU monitor.
    /// Percentage convention: total-system normalized (0-100%), matching Windows Task Manager:
    ///   cpu% = (deltaKernel100ns + deltaUser100ns) / (elapsedWallClock100ns * logicalCoreCount) * 100
    /// Process identity uses (PID, CreationTime) from GetProcessTimes to prevent PID reuse artifacts.
    /// </summary>
    public class CpuMonitorService
    {
        private struct ProcessBaseline
        {
            public ulong CreationTime;
            public ulong TotalCpu100ns;
        }

        private readonly object _sampleLock = new object();
        private Dictionary<int, ProcessBaseline> _baselines = new Dictionary<int, ProcessBaseline>(256);
        private Dictionary<int, ProcessBaseline> _nextBaselines = new Dictionary<int, ProcessBaseline>(256);
        private readonly List<CpuProcessItem> _workItems = new List<CpuProcessItem>(128);
        private readonly System.Text.StringBuilder _pathBuf = new System.Text.StringBuilder(512);
        private long _lastTimestampTicks;
        private bool _hasBaseline;
        private CpuMonitorSnapshot _lastSnapshot;
        private readonly int _logicalCores;
        private readonly uint _memCountersSize;

        public CpuMonitorService()
        {
            _logicalCores = Math.Max(1, Environment.ProcessorCount);
            _memCountersSize = (uint)Marshal.SizeOf(typeof(NativeMethods.PROCESS_MEMORY_COUNTERS));
        }

        public static double CalculateCpuPercent(
            ulong prevCreationTime,
            ulong currCreationTime,
            ulong prevCpu100ns,
            ulong currCpu100ns,
            double elapsedMs,
            int logicalCoreCount)
        {
            if (elapsedMs <= 0.0 || logicalCoreCount <= 0)
            {
                return 0.0;
            }
            // Reject PID reuse (different creation timestamp)
            if (prevCreationTime != currCreationTime)
            {
                return 0.0;
            }
            // Reject backward / wrap deltas
            if (currCpu100ns < prevCpu100ns)
            {
                return 0.0;
            }

            ulong delta100ns = currCpu100ns - prevCpu100ns;
            double deltaMs = delta100ns / 10000.0;
            double pct = (deltaMs / (elapsedMs * logicalCoreCount)) * 100.0;
            if (pct < 0.0) return 0.0;
            if (pct > 100.0) return 100.0;
            return pct;
        }

        public Task<CpuMonitorSnapshot> SampleAsync(int maxProcesses)
        {
            int limit = Math.Max(1, Math.Min(25, maxProcesses));
            return Task.Run(delegate { return SampleInternal(limit); });
        }

        private CpuMonitorSnapshot SampleInternal(int maxProcesses)
        {
            lock (_sampleLock)
            {
                CpuMonitorSnapshot snapshot = new CpuMonitorSnapshot
                {
                    LogicalCoreCount = _logicalCores,
                    UpdatedAtUtc = DateTime.UtcNow
                };

                long nowTicks = Stopwatch.GetTimestamp();
                double elapsedMs = 0.0;
                bool isFirstSample = !_hasBaseline;

                if (_hasBaseline && Stopwatch.Frequency > 0)
                {
                    elapsedMs = ((nowTicks - _lastTimestampTicks) * 1000.0) / Stopwatch.Frequency;
                }

                // Prevent absurd spike or empty "Idle" flash on rapid manual refreshes
                if (!isFirstSample && elapsedMs < 150.0)
                {
                    if (_lastSnapshot != null)
                    {
                        return _lastSnapshot;
                    }
                    snapshot.ErrorMessage = string.Empty;
                    snapshot.IsInitializing = false;
                    return snapshot;
                }

                _nextBaselines.Clear();
                _workItems.Clear();
                int totalCount = 0;

                Process[] processes;
                try
                {
                    processes = Process.GetProcesses();
                }
                catch (Exception ex)
                {
                    snapshot.ErrorMessage = "Process enumeration unavailable: " + ex.Message;
                    return snapshot;
                }

                for (int i = 0; i < processes.Length; i++)
                {
                    Process p = processes[i];
                    try
                    {
                        int pid = p.Id;
                        if (pid == 0)
                        {
                            // Skip System Idle Process (PID 0)
                            continue;
                        }

                        totalCount++;
                        string rawName = string.Empty;
                        try
                        {
                            rawName = p.ProcessName;
                        }
                        catch
                        {
                            rawName = "PID " + pid.ToString();
                        }

                        IntPtr hProc = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                        if (hProc == IntPtr.Zero)
                        {
                            // Inaccessible protected process (e.g., System / protected anti-malware)
                            continue;
                        }

                        try
                        {
                            NativeMethods.FILETIME creationFt, exitFt, kernelFt, userFt;
                            if (!NativeMethods.GetProcessTimes(hProc, out creationFt, out exitFt, out kernelFt, out userFt))
                            {
                                continue;
                            }

                            ulong creation = creationFt.ToUInt64();
                            ulong totalCpu = kernelFt.ToUInt64() + userFt.ToUInt64();

                            if (string.IsNullOrEmpty(rawName))
                            {
                                _pathBuf.Clear();
                                int len = _pathBuf.Capacity;
                                if (NativeMethods.QueryFullProcessImageName(hProc, 0, _pathBuf, ref len) && len > 0)
                                {
                                    rawName = Path.GetFileNameWithoutExtension(_pathBuf.ToString(0, len));
                                }
                            }

                            long memBytes = 0;
                            NativeMethods.PROCESS_MEMORY_COUNTERS memCounters;
                            memCounters.cb = _memCountersSize;
                            if (NativeMethods.GetProcessMemoryInfo(hProc, out memCounters, _memCountersSize))
                            {
                                ulong ws = memCounters.WorkingSetSize.ToUInt64();
                                memBytes = ws > (ulong)long.MaxValue ? long.MaxValue : (long)ws;
                            }

                            ProcessBaseline nextBase;
                            nextBase.CreationTime = creation;
                            nextBase.TotalCpu100ns = totalCpu;
                            _nextBaselines[pid] = nextBase;

                            double cpuPct = 0.0;
                            ProcessBaseline prevBase;
                            if (!isFirstSample && _baselines.TryGetValue(pid, out prevBase))
                            {
                                cpuPct = CalculateCpuPercent(
                                    prevBase.CreationTime,
                                    creation,
                                    prevBase.TotalCpu100ns,
                                    totalCpu,
                                    elapsedMs,
                                    _logicalCores);
                            }

                            _workItems.Add(new CpuProcessItem
                            {
                                Pid = pid,
                                RawProcessName = rawName,
                                DisplayName = ToFriendlyName(rawName),
                                CpuPercent = cpuPct,
                                MemoryBytes = memBytes,
                                CreationTimeTicks = creation
                            });
                        }
                        finally
                        {
                            NativeMethods.CloseHandle(hProc);
                        }
                    }
                    catch
                    {
                        // Process exited mid-scan or denied access — skip gracefully
                    }
                    finally
                    {
                        p.Dispose();
                    }
                }

                // Swap baseline dictionaries without allocating
                Dictionary<int, ProcessBaseline> tmp = _baselines;
                _baselines = _nextBaselines;
                _nextBaselines = tmp;
                _lastTimestampTicks = nowTicks;
                _hasBaseline = true;

                snapshot.TotalProcessCount = totalCount;
                snapshot.SampleElapsedMs = elapsedMs;
                snapshot.IsInitializing = isFirstSample;

                if (!isFirstSample)
                {
                    _workItems.Sort(CompareByCpuDescThenRamDesc);
                    int take = Math.Min(maxProcesses, _workItems.Count);
                    for (int i = 0; i < take; i++)
                    {
                        snapshot.Processes.Add(_workItems[i]);
                    }
                    _lastSnapshot = snapshot;
                }

                return snapshot;
            }
        }

        private static int CompareByCpuDescThenRamDesc(CpuProcessItem a, CpuProcessItem b)
        {
            int cpuCmp = b.CpuPercent.CompareTo(a.CpuPercent);
            if (cpuCmp != 0)
            {
                return cpuCmp;
            }
            int memCmp = b.MemoryBytes.CompareTo(a.MemoryBytes);
            if (memCmp != 0)
            {
                return memCmp;
            }
            return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
        }

        public static string ToFriendlyName(string raw)
        {
            if (string.IsNullOrEmpty(raw))
            {
                return "Unknown";
            }

            switch (raw.ToLowerInvariant())
            {
                case "chrome": return "Chrome";
                case "msedge": return "Edge";
                case "msedgewebview2": return "WebView2";
                case "firefox": return "Firefox";
                case "brave": return "Brave";
                case "code": return "VS Code";
                case "devenv": return "Visual Studio";
                case "windowsterminal": return "Terminal";
                case "powershell": return "PowerShell";
                case "pwsh": return "PowerShell 7";
                case "cmd": return "CMD";
                case "explorer": return "Explorer";
                case "dwm": return "DWM";
                case "docker desktop":
                case "com.docker.backend": return "Docker";
                case "memory compression": return "Memory Compression";
                case "antigravity":
                case "agy": return "Antigravity";
                case "telegram": return "Telegram";
                case "discord": return "Discord";
                case "slack": return "Slack";
                case "spotify": return "Spotify";
                case "notion": return "Notion";
                case "obsidian": return "Obsidian";
                default:
                    if (raw.Length > 1)
                    {
                        return char.ToUpperInvariant(raw[0]) + raw.Substring(1);
                    }
                    return raw;
            }
        }

        public void ResetBaseline()
        {
            lock (_sampleLock)
            {
                _baselines.Clear();
                _lastTimestampTicks = 0;
                _hasBaseline = false;
            }
        }
    }
}
