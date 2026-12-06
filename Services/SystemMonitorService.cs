using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Pebble.Interop;
using Pebble.Models;

namespace Pebble.Services
{
    public interface ISystemMonitor
    {
        Task<SystemSnapshot> SampleAsync(int maxProcesses, bool showAllDisks, bool includeDetailedLists, bool forceRefresh);
    }

    public class SystemMonitorService : ISystemMonitor, IDisposable
    {
        private const int HistoryCapacity = 20;

        private ulong _prevIdle;
        private ulong _prevKernel;
        private ulong _prevUser;
        private bool _hasPrevCpuSample;

        private readonly Dictionary<int, TimeSpan> _prevProcCpu = new Dictionary<int, TimeSpan>();
        private DateTime _prevProcTimestamp = DateTime.UtcNow;

        private readonly Queue<double> _cpuHistory = new Queue<double>(HistoryCapacity);
        private readonly Queue<double> _ramHistory = new Queue<double>(HistoryCapacity);
        private readonly Queue<double> _gpuHistory = new Queue<double>(HistoryCapacity);

        private readonly string _nvidiaSmiPath;
        private bool _nvmlAvailable = true;
        private bool _nvmlInitialized;
        private IntPtr _nvmlDeviceHandle = IntPtr.Zero;
        private string _nvmlDeviceName = string.Empty;

        private DateTime _lastGpuQuery = DateTime.MinValue;
        private GpuReading _cachedGpu = new GpuReading();

        private bool _acpiTempSupported = true;
        private DateTime _lastTempQuery = DateTime.MinValue;
        private double? _cachedCpuTemp;

        private DateTime _lastDiskQuery = DateTime.MinValue;
        private List<DiskUsageItem> _cachedDisks = new List<DiskUsageItem>();

        private DateTime _lastProcQuery = DateTime.MinValue;
        private List<ProcessConsumerItem> _cachedProcs = new List<ProcessConsumerItem>();

        private DateTime _lastPdhRefresh = DateTime.MinValue;
        private readonly List<PerformanceCounter> _pdhGpuCounters = new List<PerformanceCounter>();

        private class GpuReading
        {
            public bool Available;
            public string Backend = "None";
            public string Name;
            public double? UtilPercent;
            public double? TempCelsius;
            public double? VramUsedGb;
            public double? VramTotalGb;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NvmlUtilization
        {
            public uint Gpu;
            public uint Memory;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NvmlMemory
        {
            public ulong Total;
            public ulong Free;
            public ulong Used;
        }

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "nvmlInit_v2")]
        private static extern int NvmlInitV2();

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "nvmlShutdown")]
        private static extern int NvmlShutdown();

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "nvmlDeviceGetHandleByIndex_v2")]
        private static extern int NvmlDeviceGetHandleByIndexV2(uint index, out IntPtr device);

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "nvmlDeviceGetName", CharSet = CharSet.Ansi)]
        private static extern int NvmlDeviceGetName(IntPtr device, StringBuilder name, uint length);

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "nvmlDeviceGetUtilizationRates")]
        private static extern int NvmlDeviceGetUtilizationRates(IntPtr device, out NvmlUtilization utilization);

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "nvmlDeviceGetMemoryInfo")]
        private static extern int NvmlDeviceGetMemoryInfo(IntPtr device, out NvmlMemory memory);

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "nvmlDeviceGetTemperature")]
        private static extern int NvmlDeviceGetTemperature(IntPtr device, uint sensorType, out uint temp);

        public string ActiveGpuBackend
        {
            get { return _cachedGpu != null ? _cachedGpu.Backend : "None"; }
        }

        public SystemMonitorService()
        {
            _nvidiaSmiPath = ResolveNvidiaSmi();
            SampleCpuPercent();
            PrimeProcessCpuBaseline();
        }

        public Task<SystemSnapshot> SampleAsync(int maxProcesses, bool showAllDisks, bool includeDetailedLists)
        {
            return SampleAsync(maxProcesses, showAllDisks, includeDetailedLists, false);
        }

        public Task<SystemSnapshot> SampleAsync(int maxProcesses, bool showAllDisks, bool includeDetailedLists, bool forceRefresh)
        {
            return Task.Run(delegate
            {
                SystemSnapshot snap = new SystemSnapshot();

                snap.CpuPercent = SampleCpuPercent();
                snap.CpuTempCelsius = SampleCpuTemp();
                SampleMemory(snap);
                SampleBattery(snap);
                snap.Uptime = TimeSpan.FromMilliseconds(NativeMethods.GetTickCount64());

                PushHistory(_cpuHistory, snap.CpuPercent);
                PushHistory(_ramHistory, snap.RamPercent);

                if (includeDetailedLists)
                {
                    if (forceRefresh || (DateTime.UtcNow - _lastDiskQuery).TotalSeconds >= 15 || _cachedDisks.Count == 0)
                    {
                        _lastDiskQuery = DateTime.UtcNow;
                        _cachedDisks = SampleDisks(showAllDisks);
                    }
                    snap.Disks = _cachedDisks;

                    if (forceRefresh || (DateTime.UtcNow - _lastProcQuery).TotalSeconds >= 5 || _cachedProcs.Count == 0)
                    {
                        _lastProcQuery = DateTime.UtcNow;
                        _cachedProcs = SampleTopProcesses(maxProcesses);
                    }
                    snap.TopProcesses = _cachedProcs;
                }

                GpuReading gpu = SampleGpu(forceRefresh, includeDetailedLists);
                snap.GpuAvailable = gpu.Available;
                snap.GpuBackend = gpu.Backend;
                snap.GpuName = gpu.Name;
                snap.GpuPercent = gpu.UtilPercent;
                snap.GpuTempCelsius = gpu.TempCelsius;
                snap.VramUsedGb = gpu.VramUsedGb;
                snap.VramTotalGb = gpu.VramTotalGb;

                if (gpu.Available && gpu.UtilPercent.HasValue)
                {
                    PushHistory(_gpuHistory, gpu.UtilPercent.Value);
                }

                snap.CpuHistory = _cpuHistory.ToArray();
                snap.RamHistory = _ramHistory.ToArray();
                snap.GpuHistory = _gpuHistory.ToArray();

                return snap;
            });
        }

        private static void PushHistory(Queue<double> q, double val)
        {
            double clamped = Math.Max(0.0, Math.Min(100.0, val));
            if (q.Count >= HistoryCapacity)
            {
                q.Dequeue();
            }
            q.Enqueue(clamped);
        }

        private void PrimeProcessCpuBaseline()
        {
            try
            {
                _prevProcTimestamp = DateTime.UtcNow;
                Process[] procs = Process.GetProcesses();
                foreach (Process p in procs)
                {
                    try
                    {
                        _prevProcCpu[p.Id] = p.TotalProcessorTime;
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
        }

        private double SampleCpuPercent()
        {
            NativeMethods.FILETIME idleFt, kernelFt, userFt;
            if (!NativeMethods.GetSystemTimes(out idleFt, out kernelFt, out userFt))
            {
                return 0;
            }

            ulong idle = idleFt.ToUInt64();
            ulong kernel = kernelFt.ToUInt64();
            ulong user = userFt.ToUInt64();

            if (!_hasPrevCpuSample)
            {
                _prevIdle = idle;
                _prevKernel = kernel;
                _prevUser = user;
                _hasPrevCpuSample = true;
                return 0;
            }

            ulong idleDiff = idle - _prevIdle;
            ulong kernelDiff = kernel - _prevKernel;
            ulong userDiff = user - _prevUser;

            _prevIdle = idle;
            _prevKernel = kernel;
            _prevUser = user;

            ulong total = kernelDiff + userDiff;
            if (total == 0)
            {
                return 0;
            }

            double usage = (double)(total - idleDiff) * 100.0 / (double)total;
            return Math.Max(0.0, Math.Min(100.0, usage));
        }

        private static void SampleMemory(SystemSnapshot snap)
        {
            NativeMethods.MEMORYSTATUSEX mem = new NativeMethods.MEMORYSTATUSEX();
            mem.dwLength = (uint)Marshal.SizeOf(typeof(NativeMethods.MEMORYSTATUSEX));
            if (NativeMethods.GlobalMemoryStatusEx(ref mem))
            {
                double totalGb = mem.ullTotalPhys / (1024.0 * 1024.0 * 1024.0);
                double availGb = mem.ullAvailPhys / (1024.0 * 1024.0 * 1024.0);
                snap.RamTotalGb = totalGb;
                snap.RamUsedGb = Math.Max(0.0, totalGb - availGb);
                snap.RamPercent = totalGb > 0 ? (snap.RamUsedGb / totalGb) * 100.0 : mem.dwMemoryLoad;
            }
        }

        private static void SampleBattery(SystemSnapshot snap)
        {
            NativeMethods.SYSTEM_POWER_STATUS status;
            if (!NativeMethods.GetSystemPowerStatus(out status))
            {
                snap.HasBattery = false;
                return;
            }

            if (status.BatteryFlag == 128 || status.BatteryFlag == 255 || status.BatteryLifePercent > 100)
            {
                snap.HasBattery = false;
                return;
            }

            snap.HasBattery = true;
            snap.BatteryPercent = status.BatteryLifePercent;
            snap.IsCharging = status.ACLineStatus == 1;
            snap.BatterySaver = status.SystemStatusFlag == 1;
        }

        private static List<DiskUsageItem> SampleDisks(bool showAllDisks)
        {
            List<DiskUsageItem> list = new List<DiskUsageItem>();
            try
            {
                string sysDrive = Path.GetPathRoot(Environment.SystemDirectory);
                DriveInfo[] drives = DriveInfo.GetDrives();
                foreach (DriveInfo d in drives)
                {
                    if (d.DriveType != DriveType.Fixed || !d.IsReady)
                    {
                        continue;
                    }
                    if (!showAllDisks && !string.Equals(d.Name, sysDrive, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    double totalGb = d.TotalSize / (1024.0 * 1024.0 * 1024.0);
                    double freeGb = d.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0);
                    double usedGb = Math.Max(0.0, totalGb - freeGb);
                    DiskUsageItem item = new DiskUsageItem();
                    item.Name = d.Name.TrimEnd('\\');
                    item.TotalGb = totalGb;
                    item.UsedGb = usedGb;
                    item.UsagePercent = totalGb > 0 ? (usedGb / totalGb) * 100.0 : 0.0;
                    list.Add(item);
                }
            }
            catch
            {
            }
            return list;
        }

        private double? SampleCpuTemp()
        {
            if (!_acpiTempSupported)
            {
                return null;
            }
            if ((DateTime.UtcNow - _lastTempQuery).TotalSeconds < 12)
            {
                return _cachedCpuTemp;
            }
            _lastTempQuery = DateTime.UtcNow;

            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature"))
                {
                    double sum = 0;
                    int count = 0;
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        object raw = obj["CurrentTemperature"];
                        if (raw != null)
                        {
                            double kelvinTenths = Convert.ToDouble(raw, CultureInfo.InvariantCulture);
                            double c = (kelvinTenths / 10.0) - 273.15;
                            if (c > 5.0 && c < 120.0)
                            {
                                sum += c;
                                count++;
                            }
                        }
                    }
                    if (count > 0)
                    {
                        _cachedCpuTemp = sum / count;
                        return _cachedCpuTemp;
                    }
                }
                _acpiTempSupported = false;
            }
            catch
            {
                _acpiTempSupported = false;
            }
            return null;
        }

        private List<ProcessConsumerItem> SampleTopProcesses(int maxCount)
        {
            DateTime now = DateTime.UtcNow;
            double elapsedMs = Math.Max(200.0, (now - _prevProcTimestamp).TotalMilliseconds);
            _prevProcTimestamp = now;
            int coreCount = Math.Max(1, Environment.ProcessorCount);

            Dictionary<string, ProcessConsumerItem> grouped = new Dictionary<string, ProcessConsumerItem>(StringComparer.OrdinalIgnoreCase);
            Dictionary<int, TimeSpan> nextCpuMap = new Dictionary<int, TimeSpan>();

            Process[] processes = null;
            try
            {
                processes = Process.GetProcesses();
                foreach (Process p in processes)
                {
                    try
                    {
                        string rawName = p.ProcessName;
                        if (string.IsNullOrEmpty(rawName) || IsIgnoredSystemProcess(rawName))
                        {
                            continue;
                        }

                        long privMem = p.PrivateMemorySize64;
                        long mem = privMem > 0 ? privMem : p.WorkingSet64;
                        double cpuPct = 0.0;
                        try
                        {
                            TimeSpan cpuTime = p.TotalProcessorTime;
                            nextCpuMap[p.Id] = cpuTime;
                            TimeSpan prevTime;
                            if (_prevProcCpu.TryGetValue(p.Id, out prevTime))
                            {
                                double deltaMs = (cpuTime - prevTime).TotalMilliseconds;
                                if (deltaMs >= 0)
                                {
                                    cpuPct = (deltaMs / (elapsedMs * coreCount)) * 100.0;
                                }
                            }
                        }
                        catch
                        {
                        }

                        string friendly = ToFriendlyProcessName(rawName);
                        ProcessConsumerItem item;
                        if (!grouped.TryGetValue(friendly, out item))
                        {
                            item = new ProcessConsumerItem();
                            item.DisplayName = friendly;
                            grouped[friendly] = item;
                        }
                        item.MemoryBytes += mem;
                        item.CpuPercent += cpuPct;
                        item.InstanceCount += 1;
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

            _prevProcCpu.Clear();
            foreach (KeyValuePair<int, TimeSpan> kv in nextCpuMap)
            {
                _prevProcCpu[kv.Key] = kv.Value;
            }

            return grouped.Values
                .OrderByDescending(delegate(ProcessConsumerItem x) { return x.MemoryBytes; })
                .Take(maxCount)
                .ToList();
        }

        private GpuReading SampleGpu(bool forceRefresh, bool detailedMode)
        {
            // Throttle GPU sampling (especially on Optimus laptops where frequent NVML queries wake D3cold)
            int intervalSecs = _nvmlAvailable ? (detailedMode ? 4 : 8) : (detailedMode ? 8 : 12);
            if (!forceRefresh && (DateTime.UtcNow - _lastGpuQuery).TotalSeconds < intervalSecs && _cachedGpu.Available)
            {
                return _cachedGpu;
            }
            _lastGpuQuery = DateTime.UtcNow;

            if (_nvmlAvailable)
            {
                GpuReading nvml = QueryNvml();
                if (nvml != null && nvml.Available)
                {
                    _cachedGpu = nvml;
                    return _cachedGpu;
                }
            }

            if (!string.IsNullOrEmpty(_nvidiaSmiPath))
            {
                GpuReading nv = QueryNvidiaSmi();
                if (nv != null && nv.Available)
                {
                    _cachedGpu = nv;
                    return _cachedGpu;
                }
            }

            GpuReading pdh = QueryPdhGpu();
            if (pdh != null && pdh.Available)
            {
                _cachedGpu = pdh;
                return _cachedGpu;
            }

            _cachedGpu = new GpuReading { Available = false, Backend = "None" };
            return _cachedGpu;
        }

        private GpuReading QueryNvml()
        {
            try
            {
                if (!_nvmlInitialized)
                {
                    int initRc = NvmlInitV2();
                    if (initRc != 0)
                    {
                        _nvmlAvailable = false;
                        return null;
                    }
                    _nvmlInitialized = true;

                    IntPtr dev;
                    if (NvmlDeviceGetHandleByIndexV2(0, out dev) != 0 || dev == IntPtr.Zero)
                    {
                        return null;
                    }
                    _nvmlDeviceHandle = dev;

                    StringBuilder nameSb = new StringBuilder(96);
                    if (NvmlDeviceGetName(_nvmlDeviceHandle, nameSb, 96) == 0)
                    {
                        _nvmlDeviceName = nameSb.ToString().Trim();
                    }
                }

                if (_nvmlDeviceHandle == IntPtr.Zero)
                {
                    return null;
                }

                GpuReading r = new GpuReading();
                r.Available = true;
                r.Backend = "NVML";
                r.Name = string.IsNullOrEmpty(_nvmlDeviceName) ? "NVIDIA GPU" : _nvmlDeviceName;

                NvmlUtilization util;
                if (NvmlDeviceGetUtilizationRates(_nvmlDeviceHandle, out util) == 0)
                {
                    r.UtilPercent = Math.Max(0.0, Math.Min(100.0, (double)util.Gpu));
                }
                else if (_cachedGpu != null && _cachedGpu.UtilPercent.HasValue)
                {
                    // Optimus dGPUs return transient non-zero when entering low-power D3 state
                    r.UtilPercent = _cachedGpu.UtilPercent.Value;
                }

                NvmlMemory mem;
                if (NvmlDeviceGetMemoryInfo(_nvmlDeviceHandle, out mem) == 0 && mem.Total > 0)
                {
                    r.VramUsedGb = mem.Used / (1024.0 * 1024.0 * 1024.0);
                    r.VramTotalGb = mem.Total / (1024.0 * 1024.0 * 1024.0);
                }

                uint temp;
                if (NvmlDeviceGetTemperature(_nvmlDeviceHandle, 0 /* NVML_TEMPERATURE_GPU */, out temp) == 0)
                {
                    r.TempCelsius = (double)temp;
                }

                return r;
            }
            catch
            {
                _nvmlAvailable = false;
                return null;
            }
        }

        private GpuReading QueryNvidiaSmi()
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = _nvidiaSmiPath;
                psi.Arguments = "--query-gpu=name,utilization.gpu,memory.used,memory.total,temperature.gpu --format=csv,noheader,nounits";
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.CreateNoWindow = true;

                using (Process proc = Process.Start(psi))
                {
                    if (proc == null)
                    {
                        return null;
                    }
                    string output = proc.StandardOutput.ReadToEnd();
                    proc.WaitForExit(1500);
                    if (string.IsNullOrWhiteSpace(output))
                    {
                        return null;
                    }

                    string firstLine = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                    if (string.IsNullOrWhiteSpace(firstLine))
                    {
                        return null;
                    }

                    string[] parts = firstLine.Split(',');
                    if (parts.Length >= 5)
                    {
                        GpuReading r = new GpuReading();
                        r.Available = true;
                        r.Backend = "nvidia-smi";
                        r.Name = parts[0].Trim();

                        double util;
                        if (double.TryParse(parts[1].Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out util))
                        {
                            r.UtilPercent = Math.Max(0.0, Math.Min(100.0, util));
                        }

                        double usedMb, totalMb;
                        if (double.TryParse(parts[2].Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out usedMb) &&
                            double.TryParse(parts[3].Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out totalMb))
                        {
                            r.VramUsedGb = usedMb / 1024.0;
                            r.VramTotalGb = totalMb / 1024.0;
                        }

                        double temp;
                        if (double.TryParse(parts[4].Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out temp))
                        {
                            r.TempCelsius = temp;
                        }
                        return r;
                    }
                }
            }
            catch
            {
            }
            return null;
        }

        private GpuReading QueryPdhGpu()
        {
            try
            {
                if ((DateTime.UtcNow - _lastPdhRefresh).TotalSeconds >= 20 || _pdhGpuCounters.Count == 0)
                {
                    _lastPdhRefresh = DateTime.UtcNow;
                    RefreshPdhGpuCounters();
                }

                if (_pdhGpuCounters.Count == 0)
                {
                    return null;
                }

                double sum = 0;
                for (int i = _pdhGpuCounters.Count - 1; i >= 0; i--)
                {
                    try
                    {
                        sum += _pdhGpuCounters[i].NextValue();
                    }
                    catch
                    {
                        _pdhGpuCounters[i].Dispose();
                        _pdhGpuCounters.RemoveAt(i);
                    }
                }

                return new GpuReading
                {
                    Available = true,
                    Backend = "PDH",
                    Name = "GPU",
                    UtilPercent = Math.Max(0.0, Math.Min(100.0, sum))
                };
            }
            catch
            {
                return null;
            }
        }

        private void RefreshPdhGpuCounters()
        {
            try
            {
                for (int i = 0; i < _pdhGpuCounters.Count; i++)
                {
                    try { _pdhGpuCounters[i].Dispose(); } catch { }
                }
                _pdhGpuCounters.Clear();

                if (PerformanceCounterCategory.Exists("GPU Engine"))
                {
                    PerformanceCounterCategory cat = new PerformanceCounterCategory("GPU Engine");
                    string[] instances = cat.GetInstanceNames();
                    foreach (string inst in instances)
                    {
                        if (inst.IndexOf("engtype_3D", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            try
                            {
                                PerformanceCounter pc = new PerformanceCounter("GPU Engine", "Utilization Percentage", inst, true);
                                pc.NextValue();
                                _pdhGpuCounters.Add(pc);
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
        }

        private static string ResolveNvidiaSmi()
        {
            string sys = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "nvidia-smi.exe");
            if (File.Exists(sys))
            {
                return sys;
            }
            string programFiles = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation", "NVSMI", "nvidia-smi.exe");
            if (File.Exists(programFiles))
            {
                return programFiles;
            }
            return null;
        }

        private static readonly HashSet<string> IgnoredSystemProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Idle", "System", "Registry", "Memory Compression", "svchost", "csrss",
            "wininit", "services", "lsass", "smss", "fontdrvhost", "conhost",
            "sihost", "ctfmon", "dllhost", "taskhostw", "WmiPrvSE"
        };

        private static bool IsIgnoredSystemProcess(string rawName)
        {
            return IgnoredSystemProcesses.Contains(rawName);
        }

        private static string ToFriendlyProcessName(string raw)
        {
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
                case "docker desktop":
                case "com.docker.backend": return "Docker";
                case "dwm": return "Desktop Window Mgr";
                case "agy":
                case "antigravity": return "Antigravity";
                case "telegram": return "Telegram";
                case "slack": return "Slack";
                case "discord": return "Discord";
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

        public void Dispose()
        {
            for (int i = 0; i < _pdhGpuCounters.Count; i++)
            {
                try { _pdhGpuCounters[i].Dispose(); } catch { }
            }
            _pdhGpuCounters.Clear();

            if (_nvmlInitialized)
            {
                try { NvmlShutdown(); } catch { }
                _nvmlInitialized = false;
                _nvmlDeviceHandle = IntPtr.Zero;
            }
        }
    }
}
