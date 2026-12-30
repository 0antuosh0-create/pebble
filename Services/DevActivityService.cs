using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Management;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Pebble.Interop;
using Pebble.Models;

namespace Pebble.Services
{
    public interface IDevActivityMonitor
    {
        Task<DevActivitySnapshot> SampleAsync(bool includeCommandHints, bool forceRefresh);
        Task<DevActivitySnapshot> SampleAsync(bool includeCommandHints, bool includeListeningPorts, bool forceRefresh);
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
        private DateTime _lastPortScanUtc = DateTime.MinValue;
        private List<ListeningPortItem> _cachedPorts = new List<ListeningPortItem>();

        private static readonly HashSet<int> CommonDevPorts = new HashSet<int>
        {
            3000, 3001, 4200, 5000, 5173, 5174, 5432, 6379, 8000, 8080, 8443, 8888, 9000, 11434
        };

        public Task<DevActivitySnapshot> SampleAsync(bool includeCommandHints)
        {
            return SampleAsync(includeCommandHints, false, false);
        }

        public Task<DevActivitySnapshot> SampleAsync(bool includeCommandHints, bool forceRefresh)
        {
            return SampleAsync(includeCommandHints, false, forceRefresh);
        }

        public Task<DevActivitySnapshot> SampleAsync(bool includeCommandHints, bool includeListeningPorts, bool forceRefresh)
        {
            return Task.Run(delegate
            {
                DateTime now = DateTime.UtcNow;
                bool scanDevs = forceRefresh || !_hasCachedSnapshot || (now - _lastProcessScanUtc).TotalSeconds >= 6.0;
                bool scanPorts = includeListeningPorts && (forceRefresh || (now - _lastPortScanUtc).TotalSeconds >= 3.0);

                if (!scanDevs && !scanPorts)
                {
                    if (!includeListeningPorts && _cachedSnapshot != null && _cachedSnapshot.ListeningPorts.Count > 0)
                    {
                        _cachedSnapshot.ListeningPorts = new List<ListeningPortItem>();
                    }
                    return _cachedSnapshot;
                }

                if (scanPorts)
                {
                    _lastPortScanUtc = now;
                    _cachedPorts = SampleListeningPorts();
                }

                if (!scanDevs)
                {
                    _cachedSnapshot.ListeningPorts = includeListeningPorts ? _cachedPorts : new List<ListeningPortItem>();
                    return _cachedSnapshot;
                }

                _lastProcessScanUtc = now;

                DevActivitySnapshot snapshot = new DevActivitySnapshot();
                double elapsedMs = Math.Max(250.0, (now - _prevSampleUtc).TotalMilliseconds);
                _prevSampleUtc = now;

                if (includeCommandHints && (forceRefresh || (now - _lastCmdlineScanUtc).TotalSeconds >= 18.0))
                {
                    bool anyCliRunning = false;
                    try
                    {
                        Process[] probe = Process.GetProcesses();
                        for (int i = 0; i < probe.Length; i++)
                        {
                            try
                            {
                                string n = probe[i].ProcessName;
                                if (string.Equals(n, "node", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(n, "python", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(n, "python3", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(n, "git", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(n, "dotnet", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(n, "bun", StringComparison.OrdinalIgnoreCase))
                                {
                                    anyCliRunning = true;
                                }
                            }
                            catch
                            {
                            }
                            finally
                            {
                                probe[i].Dispose();
                            }
                        }
                    }
                    catch
                    {
                    }

                    _lastCmdlineScanUtc = now;
                    _cachedHints = anyCliRunning ? ScanSafeCommandHints() : new Dictionary<int, string>();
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

                snapshot.ListeningPorts = includeListeningPorts ? _cachedPorts : new List<ListeningPortItem>();
                _hasCachedSnapshot = true;
                _cachedSnapshot = snapshot;
                return snapshot;
            });
        }

        public static List<ListeningPortItem> SampleListeningPorts()
        {
            Dictionary<string, ListeningPortItem> dedup = new Dictionary<string, ListeningPortItem>(StringComparer.OrdinalIgnoreCase);
            Dictionary<int, string> pidNames = new Dictionary<int, string>();

            CollectListeningV4(dedup, pidNames);
            CollectListeningV6(dedup, pidNames);

            return dedup.Values
                .OrderByDescending(delegate(ListeningPortItem x) { return x.IsCommonDevPort ? 1 : 0; })
                .ThenBy(delegate(ListeningPortItem x) { return x.Port; })
                .Take(12)
                .ToList();
        }

        public static AdvisorActionResult KillPortProcess(ListeningPortItem item, bool confirmed)
        {
            if (item == null || item.Pid <= 4)
            {
                return new AdvisorActionResult { Success = false, Message = "Refused: protected Windows process." };
            }
            if (!confirmed)
            {
                return new AdvisorActionResult { Success = false, Message = "Confirmation required." };
            }
            if (item.IsProtectedSystem ||
                BottleneckAdvisorService.IsProtectedSystemProcess(item.ProcessName) ||
                BottleneckAdvisorService.IsProtectedSystemProcess(item.DisplayName))
            {
                return new AdvisorActionResult { Success = false, Message = "Refused: protected Windows process." };
            }

            try
            {
                using (Process p = Process.GetProcessById(item.Pid))
                {
                    if (BottleneckAdvisorService.IsProtectedSystemProcess(p.ProcessName))
                    {
                        return new AdvisorActionResult { Success = false, Message = "Refused: protected Windows process." };
                    }
                    p.Kill();
                    return new AdvisorActionResult
                    {
                        Success = true,
                        Message = string.Format("Stopped :{0} ({1})", item.Port, item.DisplayName)
                    };
                }
            }
            catch (Exception ex)
            {
                return new AdvisorActionResult { Success = false, Message = "Failed: " + ex.Message };
            }
        }

        private static void CollectListeningV4(Dictionary<string, ListeningPortItem> dedup, Dictionary<int, string> pidNames)
        {
            int size = 0;
            uint probe = NativeMethods.GetExtendedTcpTable(IntPtr.Zero, ref size, true, NativeMethods.AF_INET, NativeMethods.TCP_TABLE_OWNER_PID_ALL, 0);
            if ((probe != NativeMethods.ERROR_INSUFFICIENT_BUFFER && probe != 0) || size <= 4) return;

            IntPtr buffer = Marshal.AllocHGlobal(size);
            try
            {
                if (NativeMethods.GetExtendedTcpTable(buffer, ref size, true, NativeMethods.AF_INET, NativeMethods.TCP_TABLE_OWNER_PID_ALL, 0) != 0)
                {
                    return;
                }
                int count = Marshal.ReadInt32(buffer);
                int rowSize = Marshal.SizeOf(typeof(NativeMethods.MIB_TCPROW_OWNER_PID));
                IntPtr rowPtr = IntPtr.Add(buffer, 4);
                for (int i = 0; i < count; i++)
                {
                    NativeMethods.MIB_TCPROW_OWNER_PID row = (NativeMethods.MIB_TCPROW_OWNER_PID)Marshal.PtrToStructure(rowPtr, typeof(NativeMethods.MIB_TCPROW_OWNER_PID));
                    rowPtr = IntPtr.Add(rowPtr, rowSize);
                    if (row.state != 2) continue; // MIB_TCP_STATE_LISTEN

                    string ip = new IPAddress(BitConverter.GetBytes(row.localAddr)).ToString();
                    if (!string.Equals(ip, "127.0.0.1", StringComparison.Ordinal) &&
                        !string.Equals(ip, "0.0.0.0", StringComparison.Ordinal))
                    {
                        continue;
                    }
                    int port = (int)(((row.localPort & 0xFF) << 8) | ((row.localPort >> 8) & 0xFF));
                    AddListeningEntry(dedup, pidNames, port, "TCP", ip, (int)row.owningPid);
                }
            }
            catch
            {
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        private static void CollectListeningV6(Dictionary<string, ListeningPortItem> dedup, Dictionary<int, string> pidNames)
        {
            int size = 0;
            uint probe = NativeMethods.GetExtendedTcpTable(IntPtr.Zero, ref size, true, NativeMethods.AF_INET6, NativeMethods.TCP_TABLE_OWNER_PID_ALL, 0);
            if ((probe != NativeMethods.ERROR_INSUFFICIENT_BUFFER && probe != 0) || size <= 4) return;

            IntPtr buffer = Marshal.AllocHGlobal(size);
            try
            {
                if (NativeMethods.GetExtendedTcpTable(buffer, ref size, true, NativeMethods.AF_INET6, NativeMethods.TCP_TABLE_OWNER_PID_ALL, 0) != 0)
                {
                    return;
                }
                int count = Marshal.ReadInt32(buffer);
                int rowSize = Marshal.SizeOf(typeof(NativeMethods.MIB_TCP6ROW_OWNER_PID));
                IntPtr rowPtr = IntPtr.Add(buffer, 4);
                for (int i = 0; i < count; i++)
                {
                    NativeMethods.MIB_TCP6ROW_OWNER_PID row = (NativeMethods.MIB_TCP6ROW_OWNER_PID)Marshal.PtrToStructure(rowPtr, typeof(NativeMethods.MIB_TCP6ROW_OWNER_PID));
                    rowPtr = IntPtr.Add(rowPtr, rowSize);
                    if (row.state != 2 || row.localAddr == null) continue;

                    string ip = new IPAddress(row.localAddr).ToString();
                    if (!string.Equals(ip, "::1", StringComparison.Ordinal) &&
                        !string.Equals(ip, "::", StringComparison.Ordinal))
                    {
                        continue;
                    }
                    int port = (int)(((row.localPort & 0xFF) << 8) | ((row.localPort >> 8) & 0xFF));
                    AddListeningEntry(dedup, pidNames, port, "TCPv6", ip, (int)row.owningPid);
                }
            }
            catch
            {
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        private static void AddListeningEntry(
            Dictionary<string, ListeningPortItem> dedup,
            Dictionary<int, string> pidNames,
            int port,
            string proto,
            string localIp,
            int pid)
        {
            if (port <= 0) return;

            string rawName;
            if (!pidNames.TryGetValue(pid, out rawName))
            {
                rawName = ResolveSafeProcessName(pid);
                pidNames[pid] = rawName;
            }

            bool isProtected = pid <= 4 || BottleneckAdvisorService.IsProtectedSystemProcess(rawName);
            // Only keep user-owned listening ports (skip critical OS RPC listeners)
            if (isProtected)
            {
                return;
            }

            string key = port + "|" + pid;
            if (dedup.ContainsKey(key)) return;

            string friendly = MapDevPortProcessDisplay(rawName);
            dedup[key] = new ListeningPortItem
            {
                Port = port,
                Protocol = proto,
                LocalAddress = localIp,
                Pid = pid,
                ProcessName = rawName,
                DisplayName = friendly,
                IsCommonDevPort = CommonDevPorts.Contains(port),
                IsProtectedSystem = isProtected
            };
        }

        private static string ResolveSafeProcessName(int pid)
        {
            if (pid == 0) return "Idle";
            if (pid == 4) return "System";
            try
            {
                using (Process p = Process.GetProcessById(pid))
                {
                    return !string.IsNullOrEmpty(p.ProcessName) ? p.ProcessName : ("PID " + pid);
                }
            }
            catch
            {
                return "PID " + pid;
            }
        }

        private static string MapDevPortProcessDisplay(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "App";
            switch (raw.ToLowerInvariant())
            {
                case "node": return "Node";
                case "python":
                case "python3":
                case "py": return "Python";
                case "uvicorn": return "Uvicorn";
                case "dotnet": return ".NET";
                case "ollama":
                case "ollama_app": return "Ollama";
                case "com.docker.backend":
                case "docker": return "Docker";
                default:
                    return raw.Length > 1 ? (char.ToUpperInvariant(raw[0]) + raw.Substring(1)) : raw;
            }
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
                using (ManagementObjectCollection results = searcher.Get())
                {
                    foreach (ManagementObject obj in results)
                    {
                        using (obj)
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
