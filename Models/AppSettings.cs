using System;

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

    public class ModuleVisibilitySettings
    {
        public bool ShowWeather { get; set; }
        public bool ShowNowPlaying { get; set; }
        public bool ShowCalendar { get; set; }
        public bool ShowSystem { get; set; }
        public bool ShowProcesses { get; set; }
        public bool ShowDevActivity { get; set; }
        public bool ShowAiUsage { get; set; }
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
            ShowDevActivity = true;
            ShowAiUsage = true;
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
        public bool ShowAllDisks { get; set; }
        public int ProcessCount { get; set; }
        public bool EnableLocalSessionLogScan { get; set; }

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
        public bool AiCollapsed { get; set; }
        public bool InternetCollapsed { get; set; }
        public bool BonfireKindled { get; set; }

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
            ManualCity = "Tehran";
            UseFahrenheit = false;
            CalendarMode = CalendarDisplayMode.Both;

            ShowPublicIp = false;
            ShowAllDisks = false;
            ProcessCount = 4;
            EnableLocalSessionLogScan = true;

            ShowMediaControls = true;
            ShowAlbumArt = true;
            ShowMediaInCompact = true;
            HideMediaWhenIdle = false;
            ShowMediaTimeline = true;
            ShowMediaExtraControls = true;
            ShowMasterVolumeInMedia = true;
            PreferredMediaSource = MediaSourcePreference.Auto;

            CalendarCollapsed = true;
            AiCollapsed = true;
            InternetCollapsed = true;
            BonfireKindled = false;

            Modules = new ModuleVisibilitySettings();
        }
    }

    public class LocalAiSecrets
    {
        public string OpenRouterApiKey { get; set; }
        public string OpenAiAdminKey { get; set; }
        public string AnthropicAdminKey { get; set; }
        public string OllamaBaseUrl { get; set; }

        public LocalAiSecrets()
        {
            OpenRouterApiKey = string.Empty;
            OpenAiAdminKey = string.Empty;
            AnthropicAdminKey = string.Empty;
            OllamaBaseUrl = "http://127.0.0.1:11434";
        }
    }
}
