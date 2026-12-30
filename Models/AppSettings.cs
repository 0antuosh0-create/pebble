using System;
using System.Collections.Generic;

namespace Pebble.Models
{
    public enum ThemePreference
    {
        System = 0,
        Light = 1,
        Dark = 2
    }

    public enum WindowLayerMode
    {
        Desktop = 0,
        Floating = 1,
        AlwaysOnTop = 2
    }

    public enum CalendarDisplayMode
    {
        Both = 0,
        JalaliOnly = 1,
        GregorianOnly = 2
    }

    public enum MediaSourcePreference
    {
        Auto = 0,
        Spotify = 1,
        Edge = 2,
        Chrome = 3,
        Vlc = 4,
        MediaPlayer = 5
    }

    public enum ShowHideHotkeyPreset
    {
        CtrlAltSpace = 0,
        CtrlShiftSpace = 1,
        WinAltSpace = 2,
        CtrlF12 = 3
    }

    public enum ExpandHotkeyPreset
    {
        CtrlAltE = 0,
        CtrlShiftE = 1,
        WinAltE = 2,
        CtrlF11 = 3
    }

    public enum AwakeModePreference
    {
        Off = 0,
        KeepDisplayAwake = 1,
        KeepSystemAwake = 2
    }

    public class ModuleVisibilitySettings
    {
        public bool ShowWeather { get; set; }
        public bool ShowNowPlaying { get; set; }
        public bool ShowCalendar { get; set; }
        public bool ShowSystem { get; set; }
        public bool ShowProcesses { get; set; }
        public bool ShowCpuMonitor { get; set; }
        public bool ShowDevActivity { get; set; }
        public bool ShowInternet { get; set; }
        public bool ShowPersonality { get; set; }
        public bool ShowQuickActions { get; set; }

        public ModuleVisibilitySettings()
        {
            ShowWeather = true;
            ShowNowPlaying = true;
            ShowCalendar = true;
            ShowSystem = true;
            ShowProcesses = true;
            ShowCpuMonitor = true;
            ShowDevActivity = true;
            ShowInternet = true;
            ShowPersonality = true;
            ShowQuickActions = true;
        }
    }

    public class AppSettings
    {
        public double Left { get; set; }
        public double Top { get; set; }
        public bool HasSavedPosition { get; set; }

        public bool IsExpanded { get; set; }
        public bool ClickThrough { get; set; }
        public WindowLayerMode LayerMode { get; set; }
        public ThemePreference Theme { get; set; }
        public double Opacity { get; set; }
        public double WidgetScale { get; set; }
        public bool AutoStartWithWindows { get; set; }
        public bool AutoHideFullscreen { get; set; }
        public int TelemetryIntervalSeconds { get; set; }
        public ShowHideHotkeyPreset ShowHideHotkey { get; set; }
        public ExpandHotkeyPreset ExpandHotkey { get; set; }
        public bool EnableMediaHotkey { get; set; }

        public bool AutoDetectLocation { get; set; }
        public string ManualCity { get; set; }
        public double? ManualLatitude { get; set; }
        public double? ManualLongitude { get; set; }
        public bool UseFahrenheit { get; set; }
        public CalendarDisplayMode CalendarMode { get; set; }

        public bool ShowPublicIp { get; set; }
        public bool EnableNetworkInspector { get; set; }
        public bool EnableReverseDnsLookup { get; set; }
        public bool ShowAllDisks { get; set; }
        public bool ShowThermals { get; set; }
        public int ProcessCount { get; set; }
        public int CpuMonitorCount { get; set; }
        public int CpuMonitorIntervalSeconds { get; set; }

        public bool ShowMediaControls { get; set; }
        public bool ShowAlbumArt { get; set; }
        public bool ShowMediaInCompact { get; set; }
        public bool HideMediaWhenIdle { get; set; }
        public bool ShowMediaTimeline { get; set; }
        public bool ShowMediaExtraControls { get; set; }
        public bool ShowMasterVolumeInMedia { get; set; }
        public MediaSourcePreference PreferredMediaSource { get; set; }

        // Progressive disclosure defaults for secondary sections
        public bool CalendarCollapsed { get; set; }
        public bool CpuMonitorCollapsed { get; set; }
        public bool InternetCollapsed { get; set; }
        public bool BonfireKindled { get; set; }

        // System Health & Bottleneck Advisor
        public bool EnableBottleneckAdvisor { get; set; }
        public int AdvisorRamThresholdPercent { get; set; }
        public int AdvisorCpuThresholdPercent { get; set; }
        public int AdvisorSingleProcessCpuPercent { get; set; }
        public int AdvisorGpuVramThresholdPercent { get; set; }
        public int AdvisorGpuTempThresholdC { get; set; }
        public double AdvisorDiskFreeThresholdGb { get; set; }
        public int AdvisorSustainedSeconds { get; set; }
        public List<string> AdvisorIgnoredApps { get; set; }
        public long AdvisorSnoozedUntilUtcTicks { get; set; }

        // Pack of 6 lightweight modules
        public bool EnableDevPorts { get; set; }
        public AwakeModePreference AwakeMode { get; set; }
        public int AwakeDurationMinutes { get; set; } // 0 = Indefinite, 30, 60, 120
        public bool ShowAirQuality { get; set; }
        public bool ShowAudioDeviceSwitcher { get; set; }
        public bool EnableScratchpad { get; set; }
        public bool EnableClipboardManager { get; set; }
        public bool PersistClipboardHistory { get; set; }
        public int ClipboardMaxItems { get; set; }
        public bool ClipboardCollapsed { get; set; }
        public bool EnableFocusTimer { get; set; }
        public bool PauseMediaOnFocusEnd { get; set; }
        public bool ScratchpadCollapsed { get; set; }
        public bool FocusTimerCollapsed { get; set; }
        public bool DevPortsCollapsed { get; set; }

        public ModuleVisibilitySettings Modules { get; set; }

        public AppSettings()
        {
            Left = double.NaN;
            Top = double.NaN;
            HasSavedPosition = false;
            IsExpanded = false;
            ClickThrough = false;
            LayerMode = WindowLayerMode.Floating;
            Theme = ThemePreference.System;
            Opacity = 0.94;
            WidgetScale = 1.0;
            AutoStartWithWindows = true;
            AutoHideFullscreen = false;
            TelemetryIntervalSeconds = 2;
            ShowHideHotkey = ShowHideHotkeyPreset.CtrlAltSpace;
            ExpandHotkey = ExpandHotkeyPreset.CtrlAltE;
            EnableMediaHotkey = false;

            AutoDetectLocation = false;
            ManualCity = "Bandar Abbas";
            UseFahrenheit = false;
            CalendarMode = CalendarDisplayMode.Both;

            ShowPublicIp = false;
            EnableNetworkInspector = true;
            EnableReverseDnsLookup = true;
            ShowAllDisks = false;
            ShowThermals = true;
            ProcessCount = 4;
            CpuMonitorCount = 6;
            CpuMonitorIntervalSeconds = 3;

            ShowMediaControls = true;
            ShowAlbumArt = true;
            ShowMediaInCompact = true;
            HideMediaWhenIdle = false;
            ShowMediaTimeline = true;
            ShowMediaExtraControls = true;
            ShowMasterVolumeInMedia = true;
            PreferredMediaSource = MediaSourcePreference.Auto;

            CalendarCollapsed = true;
            CpuMonitorCollapsed = false;
            InternetCollapsed = true;
            BonfireKindled = false;

            EnableBottleneckAdvisor = true;
            AdvisorRamThresholdPercent = 85;
            AdvisorCpuThresholdPercent = 85;
            AdvisorSingleProcessCpuPercent = 40;
            AdvisorGpuVramThresholdPercent = 90;
            AdvisorGpuTempThresholdC = 85;
            AdvisorDiskFreeThresholdGb = 10.0;
            AdvisorSustainedSeconds = 15;
            AdvisorIgnoredApps = new List<string>();
            AdvisorSnoozedUntilUtcTicks = 0;

            EnableDevPorts = true;
            AwakeMode = AwakeModePreference.Off;
            AwakeDurationMinutes = 60;
            ShowAirQuality = true;
            ShowAudioDeviceSwitcher = true;
            EnableScratchpad = true;
            EnableClipboardManager = true;
            PersistClipboardHistory = true;
            ClipboardMaxItems = 50;
            ClipboardCollapsed = false;
            EnableFocusTimer = true;
            PauseMediaOnFocusEnd = false;
            ScratchpadCollapsed = false;
            FocusTimerCollapsed = true;
            DevPortsCollapsed = true;

            Modules = new ModuleVisibilitySettings();
        }
    }
}
