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
using Microsoft.Win32.SafeHandles;
using Pebble.Interop;
using Pebble.Models;

namespace Pebble.Services
{
    public interface ISystemMonitor
    {
        Task<SystemSnapshot> SampleAsync(int maxProcesses, bool showAllDisks, bool includeDetailedLists, bool forceRefresh);
        Task<SystemSnapshot> SampleAsync(int maxProcesses, bool showAllDisks, bool includeDetailedLists, bool includeAdvisorData, bool forceRefresh);
    }

    public class SystemMonitorService : ISystemMonitor, IDisposable
    {
        private const int HistoryCapacity = 20;

        private ulong _prevIdle;
        private ulong _prevKernel;
        private ulong _prevUser;
        private bool _hasPrevCpuSample;

        private struct ProcCpuBaseline
        {
            public ulong CreationTime;
            public TimeSpan TotalCpu;
        }

        private readonly Dictionary<int, ProcCpuBaseline> _prevProcCpu = new Dictionary<int, ProcCpuBaseline>();
        private long _prevProcTimestampTicks;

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

        private bool _pdhThermalSupported = true;
        private DateTime _lastThermalPdhInit = DateTime.MinValue;
        private DateTime _lastThermalZonesPoll = DateTime.MinValue;
        private readonly List<ThermalZoneCounter> _pdhThermalCounters = new List<ThermalZoneCounter>();
        private List<ThermalSensorItem> _cachedThermalZones = new List<ThermalSensorItem>();

        private DateTime _lastExtraThermalPoll = DateTime.MinValue;
        private List<ThermalSensorItem> _cachedExtraThermals = new List<ThermalSensorItem>();

        private class ThermalZoneCounter
        {
            public string ZoneKey;
            public string Label;
            public PerformanceCounter Counter;
        }

        private DateTime _lastDiskQuery = DateTime.MinValue;
        private List<DiskUsageItem> _cachedDisks = new List<DiskUsageItem>();

        private DateTime _lastSystemDriveQuery = DateTime.MinValue;
        private double? _cachedSystemDriveFreeGb;

        private DateTime _lastProcQuery = DateTime.MinValue;
        private List<ProcessConsumerItem> _cachedProcs = new List<ProcessConsumerItem>();
        private List<ProcessConsumerItem> _cachedAdvisorProcs = new List<ProcessConsumerItem>();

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
            return SampleAsync(maxProcesses, showAllDisks, includeDetailedLists, false, forceRefresh);
        }

        public Task<SystemSnapshot> SampleAsync(int maxProcesses, bool showAllDisks, bool includeDetailedLists, bool includeAdvisorData, bool forceRefresh)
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
                        UpdateCachedSystemDriveFreeFromDisks(_cachedDisks);
                    }
                    snap.Disks = _cachedDisks;
                }

                if (includeAdvisorData)
                {
                    if (forceRefresh || (DateTime.UtcNow - _lastSystemDriveQuery).TotalSeconds >= 60 || !_cachedSystemDriveFreeGb.HasValue)
                    {
                        _lastSystemDriveQuery = DateTime.UtcNow;
                        _cachedSystemDriveFreeGb = SampleSystemDriveFreeGb();
                    }
                    snap.SystemDriveFreeGb = _cachedSystemDriveFreeGb;
                }

                if (includeDetailedLists || includeAdvisorData)
                {
                    if (forceRefresh || (DateTime.UtcNow - _lastProcQuery).TotalSeconds >= 5 || _cachedProcs.Count == 0)
                    {
                        _lastProcQuery = DateTime.UtcNow;
                        _cachedProcs = SampleTopProcesses(maxProcesses);
                    }
                    snap.TopProcesses = _cachedProcs;
                    snap.AdvisorProcesses = _cachedAdvisorProcs;
                }

                GpuReading gpu = SampleGpu(forceRefresh, includeDetailedLists);
                snap.GpuAvailable = gpu.Available;
                snap.GpuBackend = gpu.Backend;
                snap.GpuName = gpu.Name;
                snap.GpuPercent = gpu.UtilPercent;
                snap.GpuTempCelsius = gpu.TempCelsius;
                snap.VramUsedGb = gpu.VramUsedGb;
                snap.VramTotalGb = gpu.VramTotalGb;

                if (includeDetailedLists)
                {
                    PopulateThermalSensors(snap, forceRefresh);
                }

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
                _prevProcTimestampTicks = Stopwatch.GetTimestamp();
                Process[] procs = Process.GetProcesses();
                foreach (Process p in procs)
                {
                    try
                    {
                        ulong creation = GetProcessCreationTime(p.Id);
                        if (creation > 0)
                        {
                            ProcCpuBaseline b;
                            b.CreationTime = creation;
                            b.TotalCpu = p.TotalProcessorTime;
                            _prevProcCpu[p.Id] = b;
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
        }

        private static ulong GetProcessCreationTime(int pid)
        {
            IntPtr hProc = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (hProc == IntPtr.Zero) return 0;
            try
            {
                NativeMethods.FILETIME c, e, k, u;
                if (NativeMethods.GetProcessTimes(hProc, out c, out e, out k, out u))
                {
                    return c.ToUInt64();
                }
            }
            finally
            {
                NativeMethods.CloseHandle(hProc);
            }
            return 0;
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

        private void UpdateCachedSystemDriveFreeFromDisks(List<DiskUsageItem> disks)
        {
            try
            {
                string sysName = Path.GetPathRoot(Environment.SystemDirectory).TrimEnd('\\');
                foreach (DiskUsageItem d in disks)
                {
                    if (string.Equals(d.Name, sysName, StringComparison.OrdinalIgnoreCase))
                    {
                        _cachedSystemDriveFreeGb = Math.Max(0.0, d.TotalGb - d.UsedGb);
                        _lastSystemDriveQuery = DateTime.UtcNow;
                        return;
                    }
                }
            }
            catch
            {
            }
        }

        private static double? SampleSystemDriveFreeGb()
        {
            try
            {
                string sysDrive = Path.GetPathRoot(Environment.SystemDirectory);
                DriveInfo info = new DriveInfo(sysDrive);
                if (info.IsReady)
                {
                    return info.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0);
                }
            }
            catch
            {
            }
            return null;
        }

        private double? SampleCpuTemp()
        {
            List<ThermalSensorItem> zones = SampleThermalZones(false);
            if (zones.Count > 0)
            {
                ThermalSensorItem preferred = null;
                foreach (ThermalSensorItem item in zones)
                {
                    string k = (item.ZoneKey ?? string.Empty).ToLowerInvariant();
                    if (k.Contains("cpu") || k.Contains("pkg") || k.Contains("tz01"))
                    {
                        preferred = item;
                        break;
                    }
                }
                if (preferred == null)
                {
                    preferred = zones[0];
                }
                _cachedCpuTemp = preferred.Celsius;
                return _cachedCpuTemp;
            }

            return SampleAcpiFallbackTemp();
        }

        private List<ThermalSensorItem> SampleThermalZones(bool forceRefresh)
        {
            if (!_pdhThermalSupported)
            {
                return _cachedThermalZones;
            }

            if (!forceRefresh && (DateTime.UtcNow - _lastThermalZonesPoll).TotalSeconds < 4 && _cachedThermalZones.Count > 0)
            {
                return _cachedThermalZones;
            }
            _lastThermalZonesPoll = DateTime.UtcNow;

            try
            {
                if (_pdhThermalCounters.Count == 0 && (forceRefresh || (DateTime.UtcNow - _lastThermalPdhInit).TotalSeconds >= 45))
                {
                    _lastThermalPdhInit = DateTime.UtcNow;
                    InitializeThermalZoneCounters();
                }

                List<ThermalSensorItem> results = new List<ThermalSensorItem>();
                for (int i = 0; i < _pdhThermalCounters.Count; i++)
                {
                    ThermalZoneCounter tz = _pdhThermalCounters[i];
                    try
                    {
                        float raw = tz.Counter.NextValue();
                        double c;
                        if (raw > 200.0f && raw < 420.0f)
                        {
                            c = raw - 273.15;
                        }
                        else if (raw >= 5.0f && raw <= 115.0f)
                        {
                            c = raw;
                        }
                        else
                        {
                            continue;
                        }

                        if (c >= 5.0 && c <= 115.0)
                        {
                            results.Add(new ThermalSensorItem
                            {
                                ZoneKey = tz.ZoneKey,
                                Label = tz.Label,
                                Celsius = c
                            });
                        }
                    }
                    catch
                    {
                    }
                }

                _cachedThermalZones = results;
            }
            catch
            {
                _pdhThermalSupported = false;
            }

            return _cachedThermalZones;
        }

        private void InitializeThermalZoneCounters()
        {
            DisposeThermalZoneCounters();
            try
            {
                if (!PerformanceCounterCategory.Exists("Thermal Zone Information"))
                {
                    _pdhThermalSupported = false;
                    return;
                }

                PerformanceCounterCategory cat = new PerformanceCounterCategory("Thermal Zone Information");
                string[] instances = cat.GetInstanceNames();
                if (instances == null || instances.Length == 0)
                {
                    return;
                }

                Array.Sort(instances, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < instances.Length; i++)
                {
                    string inst = instances[i];
                    try
                    {
                        PerformanceCounter pc = new PerformanceCounter("Thermal Zone Information", "Temperature", inst, true);
                        _pdhThermalCounters.Add(new ThermalZoneCounter
                        {
                            ZoneKey = "tz:" + inst,
                            Label = FormatThermalZoneLabel(inst, instances.Length),
                            Counter = pc
                        });
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
                _pdhThermalSupported = false;
            }
        }

        private static string FormatThermalZoneLabel(string instanceName, int totalCount)
        {
            string lower = (instanceName ?? string.Empty).ToLowerInvariant();
            if (lower.Contains("cpu") || lower.Contains("pkg") || lower.Contains("tcpu"))
            {
                return "CPU Package";
            }
            if (lower.Contains("pch") || lower.Contains("chipset"))
            {
                return "Chipset / PCH";
            }
            if (lower.Contains("gpu"))
            {
                return "GPU Zone";
            }
            if (lower.Contains("amb") || lower.Contains("skin") || lower.Contains("chassis"))
            {
                return "Chassis / Ambient";
            }

            string suffix = instanceName ?? string.Empty;
            int dotIdx = suffix.LastIndexOf('.');
            if (dotIdx >= 0 && dotIdx + 1 < suffix.Length)
            {
                suffix = suffix.Substring(dotIdx + 1);
            }
            suffix = suffix.Trim('\\', ' ').ToUpperInvariant();
            if (string.IsNullOrEmpty(suffix))
            {
                suffix = "ZONE";
            }

            if (totalCount == 1)
            {
                return string.Format("CPU / System ({0})", suffix);
            }
            return string.Format("Thermal Zone ({0})", suffix);
        }

        private double? SampleAcpiFallbackTemp()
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
                using (ManagementObjectCollection results = searcher.Get())
                {
                    double sum = 0;
                    int count = 0;
                    foreach (ManagementObject obj in results)
                    {
                        using (obj)
                        {
                            object raw = obj["CurrentTemperature"];
                            if (raw != null)
                            {
                                double kelvinTenths = Convert.ToDouble(raw, CultureInfo.InvariantCulture);
                                double c = (kelvinTenths / 10.0) - 273.15;
                                if (c > 5.0 && c < 115.0)
                                {
                                    sum += c;
                                    count++;
                                }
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

        private void PopulateThermalSensors(SystemSnapshot snap, bool forceRefresh)
        {
            List<ThermalSensorItem> list = new List<ThermalSensorItem>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            List<ThermalSensorItem> zones = SampleThermalZones(forceRefresh);
            foreach (ThermalSensorItem z in zones)
            {
                if (z != null && !string.IsNullOrEmpty(z.ZoneKey) && seen.Add(z.ZoneKey))
                {
                    list.Add(new ThermalSensorItem
                    {
                        ZoneKey = z.ZoneKey,
                        Label = z.Label,
                        Celsius = z.Celsius
                    });
                }
            }

            if (!snap.CpuTempCelsius.HasValue && list.Count > 0)
            {
                snap.CpuTempCelsius = list[0].Celsius;
            }
            else if (zones.Count == 0 && snap.CpuTempCelsius.HasValue && seen.Add("acpi:cpu"))
            {
                list.Add(new ThermalSensorItem
                {
                    ZoneKey = "acpi:cpu",
                    Label = "CPU / System",
                    Celsius = snap.CpuTempCelsius.Value
                });
            }

            if (snap.GpuAvailable && snap.GpuTempCelsius.HasValue && snap.GpuTempCelsius.Value >= 5.0 && snap.GpuTempCelsius.Value <= 115.0)
            {
                if (seen.Add("gpu:core"))
                {
                    list.Add(new ThermalSensorItem
                    {
                        ZoneKey = "gpu:core",
                        Label = "GPU Core",
                        Celsius = snap.GpuTempCelsius.Value
                    });
                }
            }

            if (forceRefresh || (DateTime.UtcNow - _lastExtraThermalPoll).TotalSeconds >= 20)
            {
                _lastExtraThermalPoll = DateTime.UtcNow;
                _cachedExtraThermals = SampleExtraHardwareThermals();
            }

            foreach (ThermalSensorItem extra in _cachedExtraThermals)
            {
                if (extra != null && !string.IsNullOrEmpty(extra.ZoneKey) && seen.Add(extra.ZoneKey))
                {
                    list.Add(new ThermalSensorItem
                    {
                        ZoneKey = extra.ZoneKey,
                        Label = extra.Label,
                        Celsius = extra.Celsius
                    });
                }
            }

            snap.ThermalSensors = list;
        }

        private static List<ThermalSensorItem> SampleExtraHardwareThermals()
        {
            List<ThermalSensorItem> extras = new List<ThermalSensorItem>();
            SampleNvmeTemperatures(extras);
            SampleBatteryTemperature(extras);
            return extras;
        }

        private static void SampleNvmeTemperatures(List<ThermalSensorItem> output)
        {
            List<ThermalSensorItem> found = new List<ThermalSensorItem>();
            int consecutiveMissing = 0;

            for (int i = 0; i < 4; i++)
            {
                string path = @"\\.\PhysicalDrive" + i.ToString(CultureInfo.InvariantCulture);
                using (SafeFileHandle handle = NativeMethods.CreateFile(
                    path,
                    0,
                    NativeMethods.FILE_SHARE_READ_WRITE,
                    IntPtr.Zero,
                    NativeMethods.OPEN_EXISTING,
                    0,
                    IntPtr.Zero))
                {
                    if (handle.IsInvalid)
                    {
                        consecutiveMissing++;
                        if (consecutiveMissing >= 2)
                        {
                            break;
                        }
                        continue;
                    }

                    consecutiveMissing = 0;
                    IntPtr inBuf = IntPtr.Zero;
                    IntPtr outBuf = IntPtr.Zero;
                    try
                    {
                        inBuf = Marshal.AllocHGlobal(12);
                        Marshal.WriteInt32(inBuf, 0, 50); // StorageDeviceTemperatureProperty
                        Marshal.WriteInt32(inBuf, 4, 0);  // PropertyStandardQuery
                        Marshal.WriteInt32(inBuf, 8, 0);

                        const int outSize = 512;
                        outBuf = Marshal.AllocHGlobal(outSize);
                        int bytesReturned;
                        if (NativeMethods.DeviceIoControl(
                            handle,
                            NativeMethods.IOCTL_STORAGE_QUERY_PROPERTY,
                            inBuf,
                            12,
                            outBuf,
                            outSize,
                            out bytesReturned,
                            IntPtr.Zero) && bytesReturned >= 30)
                        {
                            short infoCount = Marshal.ReadInt16(outBuf, 12);
                            if (infoCount >= 1)
                            {
                                short tempC = Marshal.ReadInt16(outBuf, 28);
                                if (tempC >= 5 && tempC <= 115)
                                {
                                    found.Add(new ThermalSensorItem
                                    {
                                        ZoneKey = "ssd:" + i.ToString(CultureInfo.InvariantCulture),
                                        Label = "SSD " + i.ToString(CultureInfo.InvariantCulture),
                                        Celsius = tempC
                                    });
                                }
                            }
                        }
                    }
                    catch
                    {
                    }
                    finally
                    {
                        if (inBuf != IntPtr.Zero) Marshal.FreeHGlobal(inBuf);
                        if (outBuf != IntPtr.Zero) Marshal.FreeHGlobal(outBuf);
                    }
                }
            }

            if (found.Count == 1)
            {
                found[0].Label = "SSD / NVMe";
            }
            output.AddRange(found);
        }

        private static void SampleBatteryTemperature(List<ThermalSensorItem> output)
        {
            Guid batGuid = new Guid("72631e54-78a4-11d0-bcf7-00aa00b7b32a");
            IntPtr hDevInfo = NativeMethods.SetupDiGetClassDevs(
                ref batGuid,
                IntPtr.Zero,
                IntPtr.Zero,
                NativeMethods.DIGCF_PRESENT | NativeMethods.DIGCF_DEVICEINTERFACE);

            if (hDevInfo == IntPtr.Zero || hDevInfo == new IntPtr(-1))
            {
                return;
            }

            try
            {
                NativeMethods.SP_DEVICE_INTERFACE_DATA ifData = new NativeMethods.SP_DEVICE_INTERFACE_DATA();
                ifData.cbSize = Marshal.SizeOf(typeof(NativeMethods.SP_DEVICE_INTERFACE_DATA));

                if (!NativeMethods.SetupDiEnumDeviceInterfaces(hDevInfo, IntPtr.Zero, ref batGuid, 0, ref ifData))
                {
                    return;
                }

                int reqSize = 0;
                NativeMethods.SetupDiGetDeviceInterfaceDetail(hDevInfo, ref ifData, IntPtr.Zero, 0, out reqSize, IntPtr.Zero);
                if (reqSize <= 4 || reqSize > 4096)
                {
                    return;
                }

                IntPtr detailBuf = Marshal.AllocHGlobal(reqSize);
                try
                {
                    int headerSize = IntPtr.Size == 8 ? 8 : 4 + Marshal.SystemDefaultCharSize;
                    Marshal.WriteInt32(detailBuf, 0, headerSize);

                    int actualReq;
                    if (!NativeMethods.SetupDiGetDeviceInterfaceDetail(hDevInfo, ref ifData, detailBuf, reqSize, out actualReq, IntPtr.Zero))
                    {
                        return;
                    }

                    string devPath = Marshal.PtrToStringAuto(new IntPtr(detailBuf.ToInt64() + 4));
                    if (string.IsNullOrEmpty(devPath))
                    {
                        return;
                    }

                    const uint genericReadWrite = 0xC0000000;
                    using (SafeFileHandle batHandle = NativeMethods.CreateFile(
                        devPath,
                        genericReadWrite,
                        NativeMethods.FILE_SHARE_READ_WRITE,
                        IntPtr.Zero,
                        NativeMethods.OPEN_EXISTING,
                        0,
                        IntPtr.Zero))
                    {
                        if (batHandle.IsInvalid)
                        {
                            return;
                        }

                        IntPtr ioBuf = Marshal.AllocHGlobal(16);
                        try
                        {
                            Marshal.WriteInt32(ioBuf, 0, 0); // wait timeout ms
                            int retBytes;
                            if (!NativeMethods.DeviceIoControl(
                                batHandle,
                                NativeMethods.IOCTL_BATTERY_QUERY_TAG,
                                ioBuf,
                                4,
                                ioBuf,
                                4,
                                out retBytes,
                                IntPtr.Zero) || retBytes < 4)
                            {
                                return;
                            }

                            int batTag = Marshal.ReadInt32(ioBuf, 0);
                            if (batTag == 0)
                            {
                                return;
                            }

                            Marshal.WriteInt32(ioBuf, 0, batTag);
                            Marshal.WriteInt32(ioBuf, 4, 3); // BatteryTemperature = 3
                            Marshal.WriteInt32(ioBuf, 8, 0); // AtRate

                            if (NativeMethods.DeviceIoControl(
                                batHandle,
                                NativeMethods.IOCTL_BATTERY_QUERY_INFORMATION,
                                ioBuf,
                                12,
                                ioBuf,
                                4,
                                out retBytes,
                                IntPtr.Zero) && retBytes >= 4)
                            {
                                uint rawTenthsK = unchecked((uint)Marshal.ReadInt32(ioBuf, 0));
                                if (rawTenthsK > 0 && rawTenthsK != uint.MaxValue)
                                {
                                    double c = (rawTenthsK / 10.0) - 273.15;
                                    if (c >= 5.0 && c <= 85.0)
                                    {
                                        output.Add(new ThermalSensorItem
                                        {
                                            ZoneKey = "bat:pack",
                                            Label = "Battery Pack",
                                            Celsius = c
                                        });
                                    }
                                }
                            }
                        }
                        finally
                        {
                            Marshal.FreeHGlobal(ioBuf);
                        }
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(detailBuf);
                }
            }
            catch
            {
            }
            finally
            {
                NativeMethods.SetupDiDestroyDeviceInfoList(hDevInfo);
            }
        }

        private void DisposeThermalZoneCounters()
        {
            for (int i = 0; i < _pdhThermalCounters.Count; i++)
            {
                try { _pdhThermalCounters[i].Counter.Dispose(); } catch { }
            }
            _pdhThermalCounters.Clear();
        }

        private List<ProcessConsumerItem> SampleTopProcesses(int maxCount)
        {
            long nowTicks = Stopwatch.GetTimestamp();
            double elapsedMs = (_prevProcTimestampTicks > 0 && Stopwatch.Frequency > 0)
                ? ((nowTicks - _prevProcTimestampTicks) * 1000.0 / Stopwatch.Frequency)
                : 1000.0;
            elapsedMs = Math.Max(200.0, elapsedMs);
            _prevProcTimestampTicks = nowTicks;
            int coreCount = Math.Max(1, Environment.ProcessorCount);

            Dictionary<string, ProcessConsumerItem> grouped = new Dictionary<string, ProcessConsumerItem>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, List<int>> groupPids = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, long> dominantMem = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            Dictionary<int, ProcCpuBaseline> nextCpuMap = new Dictionary<int, ProcCpuBaseline>();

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
                        IntPtr hProc = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, p.Id);
                        if (hProc != IntPtr.Zero)
                        {
                            try
                            {
                                NativeMethods.FILETIME c, e, k, u;
                                if (NativeMethods.GetProcessTimes(hProc, out c, out e, out k, out u))
                                {
                                    ulong creation = c.ToUInt64();
                                    ulong total100ns = k.ToUInt64() + u.ToUInt64();
                                    TimeSpan cpuTime = TimeSpan.FromTicks((long)total100ns);

                                    ProcCpuBaseline nb;
                                    nb.CreationTime = creation;
                                    nb.TotalCpu = cpuTime;
                                    nextCpuMap[p.Id] = nb;

                                    ProcCpuBaseline prevBase;
                                    if (_prevProcCpu.TryGetValue(p.Id, out prevBase) && prevBase.CreationTime == creation)
                                    {
                                        double deltaMs = (cpuTime - prevBase.TotalCpu).TotalMilliseconds;
                                        if (deltaMs >= 0)
                                        {
                                            cpuPct = Math.Min(100.0, (deltaMs / (elapsedMs * coreCount)) * 100.0);
                                        }
                                    }
                                }
                            }
                            finally
                            {
                                NativeMethods.CloseHandle(hProc);
                            }
                        }

                        string friendly = ToFriendlyProcessName(rawName);
                        ProcessConsumerItem item;
                        if (!grouped.TryGetValue(friendly, out item))
                        {
                            item = new ProcessConsumerItem();
                            item.DisplayName = friendly;
                            item.RawProcessName = rawName;
                            grouped[friendly] = item;
                            groupPids[friendly] = new List<int>();
                            dominantMem[friendly] = -1;
                        }
                        item.MemoryBytes += mem;
                        item.CpuPercent += cpuPct;
                        item.InstanceCount += 1;
                        groupPids[friendly].Add(p.Id);
                        if (mem > dominantMem[friendly])
                        {
                            dominantMem[friendly] = mem;
                            item.RawProcessName = rawName;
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

            _prevProcCpu.Clear();
            foreach (KeyValuePair<int, ProcCpuBaseline> kv in nextCpuMap)
            {
                _prevProcCpu[kv.Key] = kv.Value;
            }

            foreach (KeyValuePair<string, ProcessConsumerItem> kv in grouped)
            {
                List<int> pids;
                if (groupPids.TryGetValue(kv.Key, out pids))
                {
                    kv.Value.ProcessIds = pids.ToArray();
                }
            }

            List<ProcessConsumerItem> byMem = grouped.Values
                .OrderByDescending(delegate(ProcessConsumerItem x) { return x.MemoryBytes; })
                .ToList();

            List<ProcessConsumerItem> advisorList = new List<ProcessConsumerItem>();
            HashSet<string> seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < byMem.Count && i < 8; i++)
            {
                advisorList.Add(byMem[i]);
                seenNames.Add(byMem[i].DisplayName);
            }
            List<ProcessConsumerItem> byCpu = grouped.Values
                .OrderByDescending(delegate(ProcessConsumerItem x) { return x.CpuPercent; })
                .Take(4)
                .ToList();
            for (int i = 0; i < byCpu.Count; i++)
            {
                if (!seenNames.Contains(byCpu[i].DisplayName))
                {
                    advisorList.Add(byCpu[i]);
                    seenNames.Add(byCpu[i].DisplayName);
                }
            }
            _cachedAdvisorProcs = advisorList;

            return byMem.Take(maxCount).ToList();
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
            DisposeThermalZoneCounters();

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
