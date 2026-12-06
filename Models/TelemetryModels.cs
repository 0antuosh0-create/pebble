using System;
using System.Collections.Generic;

namespace Pebble.Models
{
    public class ProcessConsumerItem
    {
        public string DisplayName { get; set; }
        public long MemoryBytes { get; set; }
        public double CpuPercent { get; set; }
        public int InstanceCount { get; set; }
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
        public List<DiskUsageItem> Disks { get; set; }
        public List<ProcessConsumerItem> TopProcesses { get; set; }

        public SystemSnapshot()
        {
            GpuBackend = "None";
            CpuHistory = new double[0];
            RamHistory = new double[0];
            GpuHistory = new double[0];
            Disks = new List<DiskUsageItem>();
            TopProcesses = new List<ProcessConsumerItem>();
        }
    }

    public class DevActivityItem
    {
        public string Name { get; set; }
        public string StatusText { get; set; }
        public int Count { get; set; }
        public bool IsBusy { get; set; }
    }

    public class DevActivitySnapshot
    {
        public int ActiveCount { get; set; }
        public List<DevActivityItem> Items { get; set; }

        public DevActivitySnapshot()
        {
            Items = new List<DevActivityItem>();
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

    public class MediaSessionSummary
    {
        public string AppId { get; set; }
        public string DisplayName { get; set; }
        public bool IsPlaying { get; set; }
        public bool IsSelected { get; set; }
    }

    public class MediaSnapshot
    {
        public bool HasSession { get; set; }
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

        public MediaSnapshot()
        {
            Sessions = new List<MediaSessionSummary>();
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

        public NetworkSnapshot()
        {
            DownHistoryKb = new double[0];
        }
    }

    public enum AiProviderState
    {
        Connected = 0,
        Offline = 1,
        NotConfigured = 2,
        Unavailable = 3
    }

    public class AiProviderUsage
    {
        public string ProviderName { get; set; }
        public AiProviderState State { get; set; }
        public string PrimaryMetric { get; set; }
        public string SecondaryMetric { get; set; }
    }

    public class AiUsageSnapshot
    {
        public List<AiProviderUsage> Providers { get; set; }
        public DateTime UpdatedAt { get; set; }

        public AiUsageSnapshot()
        {
            Providers = new List<AiProviderUsage>();
        }
    }
}
