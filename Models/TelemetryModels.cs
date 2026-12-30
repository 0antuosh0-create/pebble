using System;
using System.Collections.Generic;

namespace Pebble.Models
{
    public class ProcessConsumerItem
    {
        public string DisplayName { get; set; }
        public string RawProcessName { get; set; }
        public long MemoryBytes { get; set; }
        public double CpuPercent { get; set; }
        public int InstanceCount { get; set; }
        public int[] ProcessIds { get; set; }

        public ProcessConsumerItem()
        {
            ProcessIds = new int[0];
        }
    }

    public class ThermalSensorItem
    {
        public string Label { get; set; }
        public string ZoneKey { get; set; }
        public double Celsius { get; set; }
    }

    public class DiskUsageItem
    {
        public string Name { get; set; }
        public double UsedGb { get; set; }
        public double TotalGb { get; set; }
        public double UsagePercent { get; set; }
    }

    public class SystemSnapshot
    {
        public double CpuPercent { get; set; }
        public double? CpuTempCelsius { get; set; }
        public List<ThermalSensorItem> ThermalSensors { get; set; }

        public double RamPercent { get; set; }
        public double RamUsedGb { get; set; }
        public double RamTotalGb { get; set; }

        public bool GpuAvailable { get; set; }
        public string GpuBackend { get; set; }
        public string GpuName { get; set; }
        public double? GpuPercent { get; set; }
        public double? GpuTempCelsius { get; set; }
        public double? VramUsedGb { get; set; }
        public double? VramTotalGb { get; set; }

        public double[] CpuHistory { get; set; }
        public double[] RamHistory { get; set; }
        public double[] GpuHistory { get; set; }

        public bool HasBattery { get; set; }
        public int BatteryPercent { get; set; }
        public bool IsCharging { get; set; }
        public bool BatterySaver { get; set; }

        public TimeSpan Uptime { get; set; }
        public double? SystemDriveFreeGb { get; set; }
        public List<DiskUsageItem> Disks { get; set; }
        public List<ProcessConsumerItem> TopProcesses { get; set; }
        public List<ProcessConsumerItem> AdvisorProcesses { get; set; }

        public SystemSnapshot()
        {
            GpuBackend = "None";
            CpuHistory = new double[0];
            RamHistory = new double[0];
            GpuHistory = new double[0];
            Disks = new List<DiskUsageItem>();
            TopProcesses = new List<ProcessConsumerItem>();
            AdvisorProcesses = new List<ProcessConsumerItem>();
            ThermalSensors = new List<ThermalSensorItem>();
        }
    }

    public class DevActivityItem
    {
        public string Name { get; set; }
        public string StatusText { get; set; }
        public int Count { get; set; }
        public bool IsBusy { get; set; }
    }

    public class ListeningPortItem
    {
        public int Port { get; set; }
        public string Protocol { get; set; }
        public string LocalAddress { get; set; }
        public int Pid { get; set; }
        public string ProcessName { get; set; }
        public string DisplayName { get; set; }
        public bool IsCommonDevPort { get; set; }
        public bool IsProtectedSystem { get; set; }
    }

    public class DevActivitySnapshot
    {
        public int ActiveCount { get; set; }
        public List<DevActivityItem> Items { get; set; }
        public List<ListeningPortItem> ListeningPorts { get; set; }

        public DevActivitySnapshot()
        {
            Items = new List<DevActivityItem>();
            ListeningPorts = new List<ListeningPortItem>();
        }
    }

    public class DailyForecastItem
    {
        public string DayLabel { get; set; }
        public int WeatherCode { get; set; }
        public string Condition { get; set; }
        public double HighCelsius { get; set; }
        public double LowCelsius { get; set; }
    }

    public class WeatherSnapshot
    {
        public bool Available { get; set; }
        public bool IsStale { get; set; }
        public bool IsRateLimited { get; set; }
        public string LocationName { get; set; }
        public double TemperatureCelsius { get; set; }
        public double FeelsLikeCelsius { get; set; }
        public double? TodayHighCelsius { get; set; }
        public double? TodayLowCelsius { get; set; }
        public int HumidityPercent { get; set; }
        public double WindKmh { get; set; }
        public int WeatherCode { get; set; }
        public string Condition { get; set; }
        public bool IsDay { get; set; }
        public string ErrorMessage { get; set; }
        public DateTime UpdatedAt { get; set; }
        public List<DailyForecastItem> DailyForecast { get; set; }

        public bool AirQualityAvailable { get; set; }
        public bool AqiStale { get; set; }
        public int UsAqi { get; set; }
        public double Pm25 { get; set; }
        public string AqiCategory { get; set; }

        public WeatherSnapshot()
        {
            DailyForecast = new List<DailyForecastItem>();
        }
    }

    public enum MediaRepeatState
    {
        None = 0,
        Track = 1,
        List = 2
    }

    public enum MediaSessionState
    {
        Unknown = 0,
        Playing = 1,
        Paused = 2,
        Stopped = 3,
        Closed = 4
    }

    public class MediaSessionSummary
    {
        public string SessionKey { get; set; }
        public string AppId { get; set; }
        public string DisplayName { get; set; }
        public bool IsPlaying { get; set; }
        public bool IsSelected { get; set; }
    }

    public class MediaSessionCardItem
    {
        public string SessionKey { get; set; }
        public string SourceAppId { get; set; }
        public string DisplayName { get; set; }
        public string Title { get; set; }
        public string Artist { get; set; }
        public string Album { get; set; }
        public MediaSessionState PlaybackState { get; set; }
        public bool IsPlaying { get; set; }
        public bool IsCurrent { get; set; }
        public bool IsLoading { get; set; }
        public byte[] ThumbnailBytes { get; set; }

        public bool CanPlayPause { get; set; }
        public bool CanPlay { get; set; }
        public bool CanPause { get; set; }
        public bool CanSkipNext { get; set; }
        public bool CanSkipPrevious { get; set; }
        public bool CanSeek { get; set; }
        public bool CanShuffle { get; set; }
        public bool CanRepeat { get; set; }
        public bool? IsShuffleActive { get; set; }
        public MediaRepeatState RepeatMode { get; set; }

        public bool HasTimeline { get; set; }
        public TimeSpan StartTime { get; set; }
        public TimeSpan EndTime { get; set; }
        public TimeSpan Position { get; set; }
        public DateTime TimelineLastUpdatedUtc { get; set; }
        public DateTime LastUpdatedUtc { get; set; }

        public MediaSessionCardItem()
        {
            SessionKey = string.Empty;
            SourceAppId = string.Empty;
            DisplayName = string.Empty;
            Title = string.Empty;
            Artist = string.Empty;
            Album = string.Empty;
        }
    }

    public class MediaSnapshot
    {
        public bool HasSession { get; set; }
        public string PrimarySessionKey { get; set; }
        public bool IsPlaying { get; set; }
        public string Title { get; set; }
        public string Artist { get; set; }
        public string Album { get; set; }
        public string SourceApp { get; set; }
        public string SourceAppId { get; set; }
        public byte[] ThumbnailBytes { get; set; }

        public bool CanPlayPause { get; set; }
        public bool CanSkipNext { get; set; }
        public bool CanSkipPrevious { get; set; }
        public bool CanSeek { get; set; }
        public bool CanShuffle { get; set; }
        public bool CanRepeat { get; set; }
        public bool? IsShuffleActive { get; set; }
        public MediaRepeatState RepeatMode { get; set; }

        public bool HasTimeline { get; set; }
        public TimeSpan StartTime { get; set; }
        public TimeSpan EndTime { get; set; }
        public TimeSpan Position { get; set; }
        public DateTime TimelineLastUpdatedUtc { get; set; }

        public List<MediaSessionSummary> Sessions { get; set; }
        public List<MediaSessionCardItem> ActiveSessionCards { get; set; }

        public MediaSnapshot()
        {
            PrimarySessionKey = string.Empty;
            Sessions = new List<MediaSessionSummary>();
            ActiveSessionCards = new List<MediaSessionCardItem>();
        }
    }

    public class NetworkEndpointEntry
    {
        public string Protocol { get; set; }
        public string RemoteAddress { get; set; }
        public int RemotePort { get; set; }
        public int LocalPort { get; set; }
        public string ResolvedHostname { get; set; }
        public string PortServiceLabel { get; set; }
        public string TcpState { get; set; }
    }

    public class NetworkAppUsage
    {
        public string ProcessKey { get; set; }
        public string DisplayName { get; set; }
        public string Description { get; set; }
        public string CompanyName { get; set; }
        public string ExecutablePath { get; set; }
        public bool PathAccessDenied { get; set; }
        public int PrimaryPid { get; set; }
        public int[] Pids { get; set; }
        public int EstablishedCount { get; set; }
        public int TotalConnectionCount { get; set; }
        public bool HasRecentActivity { get; set; }
        public List<NetworkEndpointEntry> Endpoints { get; set; }

        public NetworkAppUsage()
        {
            Pids = new int[0];
            Endpoints = new List<NetworkEndpointEntry>();
        }
    }

    public class NetworkSnapshot
    {
        public bool IsConnected { get; set; }
        public string ConnectionName { get; set; }
        public double UploadBytesPerSec { get; set; }
        public double DownloadBytesPerSec { get; set; }
        public long? PingMs { get; set; }
        public string ProbeMethod { get; set; }
        public string PublicIp { get; set; }
        public double[] DownHistoryKb { get; set; }
        public int TotalActiveSockets { get; set; }
        public List<NetworkAppUsage> ActiveApps { get; set; }

        public NetworkSnapshot()
        {
            DownHistoryKb = new double[0];
            ActiveApps = new List<NetworkAppUsage>();
        }
    }

    public class CpuProcessItem
    {
        public int Pid { get; set; }
        public string RawProcessName { get; set; }
        public string DisplayName { get; set; }
        public double CpuPercent { get; set; }
        public long MemoryBytes { get; set; }
        public ulong CreationTimeTicks { get; set; }
        public bool AccessDenied { get; set; }
    }

    public class CpuMonitorSnapshot
    {
        public List<CpuProcessItem> Processes { get; set; }
        public int TotalProcessCount { get; set; }
        public int LogicalCoreCount { get; set; }
        public double SampleElapsedMs { get; set; }
        public bool IsInitializing { get; set; }
        public string ErrorMessage { get; set; }
        public DateTime UpdatedAtUtc { get; set; }

        public CpuMonitorSnapshot()
        {
            Processes = new List<CpuProcessItem>();
            ErrorMessage = string.Empty;
        }
    }
}
