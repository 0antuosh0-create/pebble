using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Management;
using System.Threading.Tasks;
using Pebble.Models;

namespace Pebble.Services
{
    public interface IDevActivityMonitor
    {
        Task<DevActivitySnapshot> SampleAsync(bool includeCommandHints, bool forceRefresh);
    }

    public class DevActivityService : IDevActivityMonitor
    {
        private readonly Dictionary<int, TimeSpan> _prevCpu = new Dictionary<int, TimeSpan>();
        private DateTime _prevSampleUtc = DateTime.UtcNow;

        private DateTime _lastProcessScanUtc = DateTime.MinValue;
        private bool _hasCachedSnapshot;
        private DevActivitySnapshot _cachedSnapshot = new DevActivitySnapshot();
        private Dictionary<int, string> _cachedHints = new Dictionary<int, string>();

        private static readonly HashSet<string> WatchedProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "WindowsTerminal",
            "pwsh",
            "powershell",
            "cmd",
            "node",
            "npm",
            "pnpm",
            "yarn",
            "bun",
            "python",
            "python3",
            "py",
            "git",
            "dotnet",
            "cargo",
            "rustc",
            "go",
            "docker",
            "com.docker.backend",
            "uvicorn",
            "conda"
        };

        private DateTime _lastCmdlineScanUtc = DateTime.MinValue;

        public Task<DevActivitySnapshot> SampleAsync(bool includeCommandHints)
        {
            return SampleAsync(includeCommandHints, false);
        }

        public Task<DevActivitySnapshot> SampleAsync(bool includeCommandHints, bool forceRefresh)
        {
            return Task.Run(delegate
            {
                DateTime now = DateTime.UtcNow;
                if (!forceRefresh && _hasCachedSnapshot && (now - _lastProcessScanUtc).TotalSeconds < 6.0)
                {
                    return _cachedSnapshot;
                }
                _lastProcessScanUtc = now;

                DevActivitySnapshot snapshot = new DevActivitySnapshot();
                double elapsedMs = Math.Max(250.0, (now - _prevSampleUtc).TotalMilliseconds);
                _prevSampleUtc = now;

                if (includeCommandHints && (forceRefresh || (now - _lastCmdlineScanUtc).TotalSeconds >= 18.0))
                {
                    _lastCmdlineScanUtc = now;
                    _cachedHints = ScanSafeCommandHints();
                }

                Dictionary<string, GroupAccumulator> groups = new Dictionary<string, GroupAccumulator>(StringComparer.OrdinalIgnoreCase);
                Dictionary<int, TimeSpan> nextCpu = new Dictionary<int, TimeSpan>();
                int totalCount = 0;

                Process[] procs = null;
                try
                {
                    procs = Process.GetProcesses();
                    foreach (Process p in procs)
                    {
                        try
                        {
                            string name = p.ProcessName;
                            if (!WatchedProcesses.Contains(name))
                            {
                                continue;
                            }

                            totalCount++;
                            bool isBusy = false;
                            try
                            {
                                TimeSpan t = p.TotalProcessorTime;
                                nextCpu[p.Id] = t;
                                TimeSpan prev;
                                if (_prevCpu.TryGetValue(p.Id, out prev))
                                {
                                    double deltaMs = (t - prev).TotalMilliseconds;
                                    if (deltaMs > elapsedMs * 0.015)
                                    {
                                        isBusy = true;
                                    }
                                }
                            }
                            catch
                            {
                            }

                            string canonical = MapCanonicalLabel(name);
                            GroupAccumulator acc;
                            if (!groups.TryGetValue(canonical, out acc))
                            {
                                acc = new GroupAccumulator();
                                acc.Name = canonical;
                                groups[canonical] = acc;
                            }

                            acc.Count++;
                            if (isBusy)
                            {
                                acc.BusyCount++;
                            }

                            string hint;
                            if (_cachedHints.TryGetValue(p.Id, out hint) && !string.IsNullOrEmpty(hint))
                            {
                                acc.Hints.Add(hint);
                            }
                        }
                        catch
                        {
                        }
                        finally
                        {
                            p.Dispose();
                        }
                    }
                }
                catch
                {
                }

                _prevCpu.Clear();
                foreach (KeyValuePair<int, TimeSpan> kv in nextCpu)
                {
                    _prevCpu[kv.Key] = kv.Value;
                }

                snapshot.ActiveCount = totalCount;
                foreach (GroupAccumulator acc in groups.Values.OrderByDescending(delegate(GroupAccumulator g) { return g.BusyCount * 100 + g.Count; }))
                {
                    DevActivityItem item = new DevActivityItem();
                    item.Name = acc.Name;
                    item.Count = acc.Count;
                    item.IsBusy = acc.BusyCount > 0;
                    item.StatusText = FormatFriendlyStatus(acc);
                    snapshot.Items.Add(item);
                }

                _hasCachedSnapshot = true;
                _cachedSnapshot = snapshot;
                return snapshot;
            });
        }

        private class GroupAccumulator
        {
            public string Name;
            public int Count;
            public int BusyCount;
            public HashSet<string> Hints = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        private static string MapCanonicalLabel(string procName)
        {
            switch (procName.ToLowerInvariant())
            {
                case "windowsterminal": return "Windows Terminal";
                case "pwsh":
                case "powershell": return "PowerShell";
                case "cmd": return "CMD";
                case "node": return "node";
                case "npm": return "npm";
                case "pnpm": return "pnpm";
                case "yarn": return "yarn";
                case "bun": return "bun";
                case "python":
                case "python3":
                case "py": return "python";
                case "git": return "git";
                case "dotnet": return "dotnet";
                case "cargo":
                case "rustc": return "rust";
                case "go": return "go";
                case "docker":
                case "com.docker.backend": return "docker";
                case "uvicorn": return "uvicorn";
                case "conda": return "conda";
                default: return procName.ToLowerInvariant();
            }
        }

        private static string FormatFriendlyStatus(GroupAccumulator acc)
        {
            string hint = acc.Hints.Count > 0 ? acc.Hints.First() : string.Empty;
            string activityWord = acc.BusyCount > 0 ? "active" : "running";

            if (string.Equals(acc.Name, "PowerShell", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(acc.Name, "CMD", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(acc.Name, "Windows Terminal", StringComparison.OrdinalIgnoreCase))
            {
                if (acc.Count == 1)
                {
                    return acc.BusyCount > 0 ? "active" : "running";
                }
                return string.Format("{0} sessions", acc.Count);
            }

            if (string.Equals(acc.Name, "git", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrEmpty(hint))
                {
                    return hint;
                }
                return acc.BusyCount > 0 ? "active" : "idle";
            }

            if (acc.Count == 1)
            {
                if (!string.IsNullOrEmpty(hint))
                {
                    return string.Format("{0} ({1})", activityWord, hint);
                }
                return activityWord;
            }

            if (!string.IsNullOrEmpty(hint))
            {
                return string.Format("{0} processes ({1})", acc.Count, hint);
            }
            return string.Format("{0} processes", acc.Count);
        }

        private static Dictionary<int, string> ScanSafeCommandHints()
        {
            Dictionary<int, string> hints = new Dictionary<int, string>();
            try
            {
                string query = "SELECT ProcessId, Name, CommandLine FROM Win32_Process WHERE " +
                               "Name='node.exe' OR Name='python.exe' OR Name='python3.exe' OR Name='git.exe' OR Name='dotnet.exe' OR Name='bun.exe'";
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(query))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        try
                        {
                            int pid = Convert.ToInt32(obj["ProcessId"]);
                            string name = Convert.ToString(obj["Name"]) ?? string.Empty;
                            string cmd = Convert.ToString(obj["CommandLine"]) ?? string.Empty;
                            string hint = ExtractIntentHint(name, cmd);
                            if (!string.IsNullOrEmpty(hint))
                            {
                                hints[pid] = hint;
                            }
                        }
                        catch
                        {
                        }
                    }
                }
            }
            catch
            {
            }
            return hints;
        }

        private static string ExtractIntentHint(string exeName, string cmd)
        {
            if (string.IsNullOrWhiteSpace(cmd))
            {
                return string.Empty;
            }
            string lower = cmd.ToLowerInvariant();

            if (exeName.StartsWith("node", StringComparison.OrdinalIgnoreCase) || exeName.StartsWith("bun", StringComparison.OrdinalIgnoreCase))
            {
                if (lower.Contains("vite")) return "vite";
                if (lower.Contains("next")) return "next.js";
                if (lower.Contains("tsc")) return "tsc";
                if (lower.Contains("webpack")) return "webpack";
                if (lower.Contains("vitest") || lower.Contains("jest")) return "tests";
                if (lower.Contains("eslint")) return "lint";
                if (lower.Contains("mcp")) return "mcp";
                if (lower.Contains("dev")) return "dev server";
                return string.Empty;
            }

            if (exeName.StartsWith("python", StringComparison.OrdinalIgnoreCase))
            {
                if (lower.Contains("uvicorn") || lower.Contains("fastapi")) return "api";
                if (lower.Contains("jupyter")) return "jupyter";
                if (lower.Contains("pytest")) return "pytest";
                if (lower.Contains("django") || lower.Contains("manage.py")) return "django";
                if (lower.Contains("flask")) return "flask";
                if (lower.Contains("mcp")) return "mcp";
                return string.Empty;
            }

            if (exeName.StartsWith("git", StringComparison.OrdinalIgnoreCase))
            {
                if (lower.Contains(" clone")) return "cloning";
                if (lower.Contains(" fetch") || lower.Contains(" pull")) return "syncing";
                if (lower.Contains(" push")) return "pushing";
                if (lower.Contains(" status") || lower.Contains(" diff")) return "checking";
                return string.Empty;
            }

            if (exeName.StartsWith("dotnet", StringComparison.OrdinalIgnoreCase))
            {
                if (lower.Contains(" watch")) return "watch";
                if (lower.Contains(" test")) return "test";
                if (lower.Contains(" build")) return "build";
                if (lower.Contains(" run")) return "run";
                return string.Empty;
            }

            return string.Empty;
        }
    }
}
