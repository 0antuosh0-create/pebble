using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Pebble.Interop;
using Pebble.Models;
using Pebble.Services;
using Forms = System.Windows.Forms;

namespace Pebble.UI
{
    public partial class MainWindow : Window
    {
        private const int HotkeyIdClickThrough = 9001;
        private const int HotkeyIdShowHide = 9002;
        private const int HotkeyIdMediaPlayPause = 9003;
        private const int HotkeyIdResetPosition = 9004;
        private const int HotkeyIdExpandCollapse = 9005;

        private readonly SettingsService _settingsService;
        private readonly SystemMonitorService _systemService;
        private readonly DevActivityService _devService;
        private readonly NetworkMonitorService _networkService;
        private readonly WeatherService _weatherService;
        private readonly MediaControlService _mediaService;
        private readonly AudioControlService _audioService;
        private readonly AiUsageService _aiService;
        private readonly PersonalityService _personalityService;

        private AppSettings _settings;
        private LocalAiSecrets _secrets;
        private PebblePalette _palette;

        private SystemSnapshot _lastSys;
        private DevActivitySnapshot _lastDev;
        private NetworkSnapshot _lastNet;
        private WeatherSnapshot _lastWeather;
        private MediaSnapshot _lastMedia;
        private AudioStatus _lastAudio;
        private AiUsageSnapshot _lastAi;

        // Unified single scheduler tick (1s cadence, due-gated internally)
        private readonly DispatcherTimer _schedulerTimer;

        private bool _dragCandidateActive;
        private bool _isDragging;
        private Point _dragDownWindowPos;
        private NativeMethods.POINT _dragDownCursorPx;
        private const double EdgeSnapDistance = 12.0;

        private bool _anchorTrackingActive;
        private bool _anchorRight;
        private bool _anchorBottom;
        private double _anchorRefX;
        private double _anchorRefY;
        private Rect _anchorWorkArea;
        private bool _hasPreExpandPos;
        private double _preExpandLeft;
        private double _preExpandTop;
        private double _preExpandRight;
        private double _preExpandBottom;
        private bool _preExpandAnchorRight;
        private bool _preExpandAnchorBottom;

        private bool _isSeekingMedia;
        private bool _isDraggingVolume;
        private bool _showMoreProcesses;
        private bool _isFastSampling;
        private bool _isWeatherRefreshing;
        private bool _isAiRefreshing;
        private bool _isMediaRefreshing;
        private bool _isManualRefreshing;

        private bool _manuallyHidden;
        private bool _hiddenByFullscreen;

        private DateTime _lastTelemetryPollUtc = DateTime.MinValue;
        private DateTime _lastMediaPollUtc = DateTime.MinValue;
        private DateTime _lastAiPollUtc = DateTime.MinValue;
        private DateTime _lastWeatherPollUtc = DateTime.MinValue;
        private DateTime _lastFullscreenCheckUtc = DateTime.MinValue;
        private DateTime _lastTelemetryUtc = DateTime.MinValue;
        private DateTime _lastDataRefreshUtc = DateTime.MinValue;
        private DateTime _justUpdatedUntilUtc = DateTime.MinValue;
        private DateTime _bonfireWhisperUntilUtc = DateTime.MinValue;
        private string _bonfireWhisperText = string.Empty;
        private string _actionFeedbackText = string.Empty;
        private DateTime _actionFeedbackUntilUtc = DateTime.MinValue;

        private HwndSource _hwndSource;
        private int _calYear;
        private int _calMonth;
        private DateTime _lastRenderedCalendarDay = DateTime.MinValue;

        private bool _showHideHotkeyRegistered = true;
        private bool _resetHotkeyRegistered = true;
        private bool _expandHotkeyRegistered = true;

        private static readonly CubicEase SharedEaseOut = CreateFrozenEase();
        private static readonly Geometry ChevronDownGeom = FreezePath("M4,8 L10,14 L16,8");
        private static readonly Geometry ChevronUpGeom = FreezePath("M4,14 L10,8 L16,14");
        private static readonly Geometry PlayIconGeom = FreezePath("M7,5 L18,12 L7,19 Z");
        private static readonly Geometry PauseIconGeom = FreezePath("M6,5 L10,5 L10,19 L6,19 Z M14,5 L18,5 L18,19 L14,19 Z");
        private static readonly Geometry MuteOffGeom = FreezePath("M3,9 L7,9 L12,5 L12,19 L7,15 L3,15 Z M15.5,8.5 C17,10 17,14 15.5,15.5");
        private static readonly Geometry MuteOnGeom = FreezePath("M3,9 L7,9 L12,5 L12,19 L7,15 L3,15 Z M16,9 L20,15 M20,9 L16,15");
        private static readonly Brush EmberGlowBrush = CreateFrozenBrush(232, 131, 58);
        private static readonly Brush SwordKindledBrush = CreateFrozenBrush(244, 198, 130);

        private string _lastClockMinute = string.Empty;
        private string _lastFreshnessStr = string.Empty;
        private string _lastSystemRenderKey = string.Empty;
        private string _lastProcRenderKey = string.Empty;
        private string _lastDevRenderKey = string.Empty;
        private string _lastNetRenderKey = string.Empty;
        private string _lastAiRenderKey = string.Empty;
        private string _lastMediaRenderKey = string.Empty;
        private string _lastMediaTrackIdentity = string.Empty;
        private string _lastSessionStripKey = string.Empty;
        private bool _mediaChangeDebouncePending;

        public event Action SettingsRequested;
        public event Action WidgetStateChanged;

        public AppSettings CurrentSettings
        {
            get { return _settings; }
        }

        public bool ShowHideHotkeyRegistered
        {
            get { return _showHideHotkeyRegistered; }
        }

        public bool ResetHotkeyRegistered
        {
            get { return _resetHotkeyRegistered; }
        }

        public bool ExpandHotkeyRegistered
        {
            get { return _expandHotkeyRegistered; }
        }

        public string ActiveGpuBackend
        {
            get { return _systemService.ActiveGpuBackend; }
        }

        public string LastNetProbeMethod
        {
            get { return _lastNet != null && !string.IsNullOrEmpty(_lastNet.ProbeMethod) ? _lastNet.ProbeMethod : "Pending"; }
        }

        public string ActiveSessionsDiagnostic
        {
            get
            {
                List<MediaSessionSummary> sessions = _mediaService.GetActiveSessionSummaries();
                if (sessions == null || sessions.Count == 0)
                {
                    return "None";
                }
                List<string> names = new List<string>();
                foreach (MediaSessionSummary s in sessions)
                {
                    names.Add(s.DisplayName + (s.IsPlaying ? " (playing)" : " (paused)"));
                }
                return string.Join(", ", names.ToArray());
            }
        }

        private static CubicEase CreateFrozenEase()
        {
            CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            ease.Freeze();
            return ease;
        }

        private static Geometry FreezePath(string data)
        {
            Geometry g = Geometry.Parse(data);
            g.Freeze();
            return g;
        }

        private static Brush CreateFrozenBrush(byte r, byte g, byte b)
        {
            SolidColorBrush sb = new SolidColorBrush(Color.FromRgb(r, g, b));
            sb.Freeze();
            return sb;
        }

        public MainWindow(
            SettingsService settingsService,
            AppSettings settings,
            LocalAiSecrets secrets)
        {
            InitializeComponent();

            _settingsService = settingsService;
            _settings = settings;
            _secrets = secrets;

            _systemService = new SystemMonitorService();
            _devService = new DevActivityService();
            _networkService = new NetworkMonitorService();
            _weatherService = new WeatherService();
            _mediaService = new MediaControlService();
            _audioService = new AudioControlService();
            _aiService = new AiUsageService();
            _personalityService = new PersonalityService();

            _mediaService.MediaChanged += delegate
            {
                if (_mediaChangeDebouncePending) return;
                _mediaChangeDebouncePending = true;
                Dispatcher.BeginInvoke(new Action(async delegate
                {
                    await Task.Delay(70);
                    _mediaChangeDebouncePending = false;
                    if (IsVisible)
                    {
                        await RefreshMediaAsync();
                    }
                }));
            };

            _schedulerTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _schedulerTimer.Tick += async delegate { await OnSchedulerTickAsync(); };

            int unusedDay;
            JalaliCalendarHelper.GetJalaliDate(DateTime.Now, out _calYear, out _calMonth, out unusedDay);

            SourceInitialized += MainWindow_SourceInitialized;
            Loaded += MainWindow_Loaded;
            Closed += MainWindow_Closed;

            SystemEvents.DisplaySettingsChanged += SystemEvents_DisplaySettingsChanged;
            SystemEvents.UserPreferenceChanged += SystemEvents_UserPreferenceChanged;
        }

        private async Task OnSchedulerTickAsync()
        {
            try
            {
                DateTime now = DateTime.UtcNow;

                // 1. Optional Auto-Hide during fullscreen apps (every 2s)
                if (_settings.AutoHideFullscreen && !_manuallyHidden && (now - _lastFullscreenCheckUtc).TotalSeconds >= 2.0)
                {
                    _lastFullscreenCheckUtc = now;
                    EvaluateFullscreenVisibility();
                }

                if (!IsVisible)
                {
                    return;
                }

                // 2. Clock + Freshness + Temporary Whispers (cheap string checks)
                UpdateClockDisplay();
                UpdateFreshnessLabel();

                if (_bonfireWhisperUntilUtc != DateTime.MinValue && now >= _bonfireWhisperUntilUtc)
                {
                    _bonfireWhisperUntilUtc = DateTime.MinValue;
                    RenderPersonality();
                }

                // 3. Smooth live media timeline interpolation while playing
                if (_lastMedia != null && _lastMedia.HasSession && _lastMedia.HasTimeline && _lastMedia.IsPlaying && !_isSeekingMedia)
                {
                    UpdateLiveMediaTimeline();
                }

                // 4. Fast System/Dev/Net/Audio telemetry gated by user cadence (1s / 2s / 4s)
                int cadence = Math.Max(1, _settings.TelemetryIntervalSeconds);
                if ((now - _lastTelemetryPollUtc).TotalSeconds >= cadence - 0.15)
                {
                    _lastTelemetryPollUtc = now;
                    await SampleFastTelemetryAsync(false);
                }

                // 5. Backup SMTC sync every 12s (event-driven callbacks handle instant changes)
                if (_settings.Modules.ShowNowPlaying && (now - _lastMediaPollUtc).TotalSeconds >= 12.0)
                {
                    _lastMediaPollUtc = now;
                    await RefreshMediaAsync();
                }

                // 6. AI Usage every 60s (only when expanded & enabled)
                if (_settings.Modules.ShowAiUsage && _settings.IsExpanded && (now - _lastAiPollUtc).TotalSeconds >= 60.0)
                {
                    _lastAiPollUtc = now;
                    await RefreshAiAsync();
                    _lastDataRefreshUtc = DateTime.UtcNow;
                    UpdateFreshnessLabel();
                }

                // 7. Weather every 15 minutes
                if (_settings.Modules.ShowWeather && (now - _lastWeatherPollUtc).TotalMinutes >= 15.0)
                {
                    _lastWeatherPollUtc = now;
                    await RefreshWeatherAsync(false);
                    _lastDataRefreshUtc = DateTime.UtcNow;
                    UpdateFreshnessLabel();
                }
            }
            catch
            {
            }
        }

        private void EvaluateFullscreenVisibility()
        {
            try
            {
                IntPtr fg = NativeMethods.GetForegroundWindow();
                IntPtr self = new WindowInteropHelper(this).Handle;
                if (fg == IntPtr.Zero || fg == self)
                {
                    return;
                }

                StringBuilder cls = new StringBuilder(64);
                NativeMethods.GetClassName(fg, cls, 64);
                string clsName = cls.ToString();
                if (string.Equals(clsName, "Progman", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(clsName, "WorkerW", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(clsName, "Shell_TrayWnd", StringComparison.OrdinalIgnoreCase))
                {
                    if (_hiddenByFullscreen)
                    {
                        _hiddenByFullscreen = false;
                        Show();
                        ApplyWindowStyles();
                    }
                    return;
                }

                NativeMethods.RECT winRect;
                if (!NativeMethods.GetWindowRect(fg, out winRect))
                {
                    return;
                }

                IntPtr mon = NativeMethods.MonitorFromWindow(fg, NativeMethods.MONITOR_DEFAULTTONEAREST);
                NativeMethods.MONITORINFO mi = new NativeMethods.MONITORINFO();
                mi.cbSize = (uint)Marshal.SizeOf(typeof(NativeMethods.MONITORINFO));
                if (!NativeMethods.GetMonitorInfo(mon, ref mi))
                {
                    return;
                }

                bool coversMonitor = winRect.Left <= mi.rcMonitor.Left + 2 &&
                                     winRect.Top <= mi.rcMonitor.Top + 2 &&
                                     winRect.Right >= mi.rcMonitor.Right - 2 &&
                                     winRect.Bottom >= mi.rcMonitor.Bottom - 2;

                if (coversMonitor && IsVisible)
                {
                    _hiddenByFullscreen = true;
                    Hide();
                }
                else if (!coversMonitor && _hiddenByFullscreen && !_manuallyHidden)
                {
                    _hiddenByFullscreen = false;
                    Show();
                    ApplyWindowStyles();
                }
            }
            catch
            {
            }
        }

        private void MainWindow_SourceInitialized(object sender, EventArgs e)
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            _hwndSource = HwndSource.FromHwnd(hwnd);
            if (_hwndSource != null)
            {
                _hwndSource.AddHook(WndProc);
            }

            RegisterHotkeys();
            ApplyWindowStyles();
            RestoreOrDefaultPosition();
        }

        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            ApplySettings(_settings, _secrets, false);
            UpdateClockDisplay();

            // Paint system telemetry & media immediately on load before weather/AI network requests settle
            _lastTelemetryPollUtc = DateTime.UtcNow;
            _lastMediaPollUtc = DateTime.UtcNow;
            _lastWeatherPollUtc = DateTime.UtcNow;
            _lastAiPollUtc = DateTime.UtcNow;

            _schedulerTimer.Start();

            await _mediaService.InitializeAsync();
            await SampleFastTelemetryAsync(true);
            await RefreshMediaAsync();
            await ForceRefreshInternalAsync(false);
        }

        private void MainWindow_Closed(object sender, EventArgs e)
        {
            _schedulerTimer.Stop();
            _mediaService.Dispose();
            _systemService.Dispose();

            SystemEvents.DisplaySettingsChanged -= SystemEvents_DisplaySettingsChanged;
            SystemEvents.UserPreferenceChanged -= SystemEvents_UserPreferenceChanged;

            if (_hwndSource != null)
            {
                NativeMethods.UnregisterHotKey(_hwndSource.Handle, HotkeyIdClickThrough);
                NativeMethods.UnregisterHotKey(_hwndSource.Handle, HotkeyIdShowHide);
                NativeMethods.UnregisterHotKey(_hwndSource.Handle, HotkeyIdMediaPlayPause);
                NativeMethods.UnregisterHotKey(_hwndSource.Handle, HotkeyIdResetPosition);
                NativeMethods.UnregisterHotKey(_hwndSource.Handle, HotkeyIdExpandCollapse);
                _hwndSource.RemoveHook(WndProc);
            }
        }

        private void RegisterHotkeys()
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;

            NativeMethods.UnregisterHotKey(hwnd, HotkeyIdClickThrough);
            NativeMethods.UnregisterHotKey(hwnd, HotkeyIdShowHide);
            NativeMethods.UnregisterHotKey(hwnd, HotkeyIdMediaPlayPause);
            NativeMethods.UnregisterHotKey(hwnd, HotkeyIdResetPosition);
            NativeMethods.UnregisterHotKey(hwnd, HotkeyIdExpandCollapse);

            // Ctrl+Shift+P toggles Click-Through
            NativeMethods.RegisterHotKey(hwnd, HotkeyIdClickThrough,
                NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT | NativeMethods.MOD_NOREPEAT, 0x50);

            uint mods;
            uint vk;
            GetHotkeyParts(_settings.ShowHideHotkey, out mods, out vk);
            _showHideHotkeyRegistered = NativeMethods.RegisterHotKey(hwnd, HotkeyIdShowHide, mods | NativeMethods.MOD_NOREPEAT, vk);

            // Ctrl+Alt+R resets position to deterministic default (Primary Display Top-Right)
            _resetHotkeyRegistered = NativeMethods.RegisterHotKey(hwnd, HotkeyIdResetPosition,
                NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_NOREPEAT, 0x52);

            // Configurable Expand/Collapse hotkey (default Ctrl+Alt+E)
            uint expMods;
            uint expVk;
            GetExpandHotkeyParts(_settings.ExpandHotkey, out expMods, out expVk);
            _expandHotkeyRegistered = NativeMethods.RegisterHotKey(hwnd, HotkeyIdExpandCollapse, expMods | NativeMethods.MOD_NOREPEAT, expVk);

            // Optional global Play/Pause: Ctrl+Alt+M
            if (_settings.EnableMediaHotkey)
            {
                NativeMethods.RegisterHotKey(hwnd, HotkeyIdMediaPlayPause,
                    NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_NOREPEAT, 0x4D);
            }
        }

        public static void GetExpandHotkeyParts(ExpandHotkeyPreset preset, out uint mods, out uint vk)
        {
            switch (preset)
            {
                case ExpandHotkeyPreset.CtrlShiftE:
                    mods = NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT;
                    vk = 0x45;
                    break;
                case ExpandHotkeyPreset.WinAltE:
                    mods = NativeMethods.MOD_WIN | NativeMethods.MOD_ALT;
                    vk = 0x45;
                    break;
                case ExpandHotkeyPreset.CtrlF11:
                    mods = NativeMethods.MOD_CONTROL;
                    vk = 0x7A;
                    break;
                default:
                    mods = NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT;
                    vk = 0x45;
                    break;
            }
        }

        public static string FormatExpandHotkeyLabel(ExpandHotkeyPreset preset)
        {
            switch (preset)
            {
                case ExpandHotkeyPreset.CtrlShiftE: return "Ctrl + Shift + E";
                case ExpandHotkeyPreset.WinAltE: return "Win + Alt + E";
                case ExpandHotkeyPreset.CtrlF11: return "Ctrl + F11";
                default: return "Ctrl + Alt + E";
            }
        }

        public static void GetHotkeyParts(ShowHideHotkeyPreset preset, out uint mods, out uint vk)
        {
            switch (preset)
            {
                case ShowHideHotkeyPreset.CtrlShiftSpace:
                    mods = NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT;
                    vk = 0x20;
                    break;
                case ShowHideHotkeyPreset.WinAltSpace:
                    mods = NativeMethods.MOD_WIN | NativeMethods.MOD_ALT;
                    vk = 0x20;
                    break;
                case ShowHideHotkeyPreset.CtrlF12:
                    mods = NativeMethods.MOD_CONTROL;
                    vk = 0x7B;
                    break;
                default:
                    mods = NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT;
                    vk = 0x20;
                    break;
            }
        }

        public static string FormatHotkeyLabel(ShowHideHotkeyPreset preset)
        {
            switch (preset)
            {
                case ShowHideHotkeyPreset.CtrlShiftSpace: return "Ctrl + Shift + Space";
                case ShowHideHotkeyPreset.WinAltSpace: return "Win + Alt + Space";
                case ShowHideHotkeyPreset.CtrlF12: return "Ctrl + F12";
                default: return "Ctrl + Alt + Space";
            }
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == NativeMethods.WM_HOTKEY)
            {
                int id = wParam.ToInt32();
                if (id == HotkeyIdClickThrough)
                {
                    ToggleClickThrough();
                    handled = true;
                }
                else if (id == HotkeyIdShowHide)
                {
                    ToggleWidgetVisibility();
                    handled = true;
                }
                else if (id == HotkeyIdMediaPlayPause)
                {
                    Dispatcher.BeginInvoke(new Action(async delegate
                    {
                        await _mediaService.TogglePlayPauseAsync();
                        await Task.Delay(140);
                        await RefreshMediaAsync();
                    }));
                    handled = true;
                }
                else if (id == HotkeyIdResetPosition)
                {
                    ResetPosition();
                    handled = true;
                }
                else if (id == HotkeyIdExpandCollapse)
                {
                    ToggleExpanded();
                    handled = true;
                }
            }
            else if (msg == NativeMethods.WM_MOUSEACTIVATE)
            {
                handled = true;
                return NativeMethods.MA_NOACTIVATE;
            }
            else if (msg == NativeMethods.WM_DPICHANGED)
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    ApplyModeLayout(false);
                    ClampToVirtualScreen();
                }), DispatcherPriority.Loaded);
            }
            else if (msg == NativeMethods.WM_WINDOWPOSCHANGING &&
                     _settings != null &&
                     _settings.LayerMode == WindowLayerMode.Desktop &&
                     !_isDragging)
            {
                NativeMethods.WINDOWPOS pos = (NativeMethods.WINDOWPOS)Marshal.PtrToStructure(lParam, typeof(NativeMethods.WINDOWPOS));
                if ((pos.flags & NativeMethods.SWP_NOZORDER) == 0)
                {
                    pos.hwndInsertAfter = NativeMethods.HWND_BOTTOM;
                    Marshal.StructureToPtr(pos, lParam, true);
                }
            }
            return IntPtr.Zero;
        }

        public async void ToggleWidgetVisibility()
        {
            if (IsVisible)
            {
                _manuallyHidden = true;
                _hiddenByFullscreen = false;
                Hide();
            }
            else
            {
                _manuallyHidden = false;
                _hiddenByFullscreen = false;
                Show();
                ApplyWindowStyles();
                ClampToVirtualScreen();
                await SampleFastTelemetryAsync(false);
                await RefreshMediaAsync();
                if ((DateTime.UtcNow - _lastWeatherPollUtc).TotalMinutes >= 15.0)
                {
                    _lastWeatherPollUtc = DateTime.UtcNow;
                    await RefreshWeatherAsync(false);
                }
                UpdateFreshnessLabel();
            }

            if (WidgetStateChanged != null)
            {
                WidgetStateChanged();
            }
        }

        public async void ApplySettings(AppSettings updatedSettings, LocalAiSecrets updatedSecrets, bool refreshExternal)
        {
            bool hotkeyChanged = _settings.ShowHideHotkey != updatedSettings.ShowHideHotkey ||
                                 _settings.ExpandHotkey != updatedSettings.ExpandHotkey ||
                                 _settings.EnableMediaHotkey != updatedSettings.EnableMediaHotkey;
            _settings = updatedSettings;
            _secrets = updatedSecrets;

            if (hotkeyChanged)
            {
                RegisterHotkeys();
            }

            double scale = Math.Max(0.85, Math.Min(1.30, _settings.WidgetScale));
            CardScaleTransform.ScaleX = scale;
            CardScaleTransform.ScaleY = scale;

            ApplyTheme();
            ApplyModeLayout(false);
            ApplyModuleVisibility();
            ApplyCollapsibleStates();
            ApplyWindowStyles();
            UpdateClockDisplay();
            ExpandButton.ToolTip = string.Format("Expand / Collapse ({0})", FormatExpandHotkeyLabel(_settings.ExpandHotkey));
            _mediaService.SetPreferredSource(_settings.PreferredMediaSource);
            ClampToVirtualScreen();

            if (refreshExternal)
            {
                await ForceRefreshInternalAsync(true);
            }

            RenderAllSnapshots();
            if (WidgetStateChanged != null)
            {
                WidgetStateChanged();
            }
        }

        public void ClearCaches()
        {
            _mediaService.ClearCache();
            _weatherService.ClearCache();
            _lastMediaTrackIdentity = string.Empty;
            _lastMediaRenderKey = string.Empty;
        }

        public void ToggleExpanded()
        {
            bool expanding = !_settings.IsExpanded;
            BeginAnchorTransition(expanding, true);

            _settings.IsExpanded = expanding;
            _settingsService.SaveSettings(_settings);
            ApplyModeLayout(true);
            ApplyModuleVisibility();
            ApplyCollapsibleStates();
            UpdateLayout();
            ApplyAnchorAlignment(ActualWidth, ActualHeight);
            if (_settings.IsExpanded)
            {
                Task t = SampleFastTelemetryAsync(true);
                Task m = RefreshMediaAsync();
            }
            RenderAllSnapshots();
            UpdateLayout();
            ApplyAnchorAlignment(ActualWidth, ActualHeight);
            if (WidgetStateChanged != null)
            {
                WidgetStateChanged();
            }
        }

        public void ToggleClickThrough()
        {
            _settings.ClickThrough = !_settings.ClickThrough;
            _settingsService.SaveSettings(_settings);
            ApplyWindowStyles();
            if (WidgetStateChanged != null)
            {
                WidgetStateChanged();
            }
        }

        public void SetLayerMode(WindowLayerMode mode)
        {
            _settings.LayerMode = mode;
            _settingsService.SaveSettings(_settings);
            ApplyWindowStyles();
            if (WidgetStateChanged != null)
            {
                WidgetStateChanged();
            }
        }

        public void SetTheme(ThemePreference pref)
        {
            _settings.Theme = pref;
            _settingsService.SaveSettings(_settings);
            ApplyTheme();
            RenderAllSnapshots();
            if (WidgetStateChanged != null)
            {
                WidgetStateChanged();
            }
        }

        public void ResetPosition()
        {
            _anchorTrackingActive = false;
            _hasPreExpandPos = false;
            MoveToPrimaryDisplay();
            if (IsVisible)
            {
                PulseSectionOpacity(CardBorder);
                ShowTransientActionFeedback("Position reset");
            }
        }

        public void SnapToCorner(bool topRight)
        {
            UpdateLayout();
            Forms.Screen screen = GetCurrentScreen();
            Rect wa = GetScreenWorkingAreaDips(screen);

            double w = ActualWidth > 10 ? ActualWidth : (CardBorder.Width + 20) * CardScaleTransform.ScaleX;
            double h = ActualHeight > 10 ? ActualHeight : 190 * CardScaleTransform.ScaleY;

            Left = Math.Max(wa.Left + 8, wa.Right - w - 14);
            double desiredTop = topRight ? (wa.Top + 14) : (wa.Bottom - h - 14);
            Top = Math.Max(wa.Top + 10, desiredTop);
            ClampToVirtualScreen();
            SaveCurrentPosition();
        }

        public void MoveToPrimaryDisplay()
        {
            UpdateLayout();
            Forms.Screen primary = Forms.Screen.PrimaryScreen;
            Rect wa = GetScreenWorkingAreaDips(primary);

            double w = ActualWidth > 10 ? ActualWidth : (CardBorder.Width + 20) * CardScaleTransform.ScaleX;
            Left = Math.Max(wa.Left + 8, wa.Right - w - 14);
            Top = wa.Top + 14;
            ClampToVirtualScreen();
            SaveCurrentPosition();
        }

        private Forms.Screen GetCurrentScreen()
        {
            PresentationSource src = PresentationSource.FromVisual(this);
            double toDeviceX = 1.0, toDeviceY = 1.0;
            if (src != null && src.CompositionTarget != null)
            {
                toDeviceX = src.CompositionTarget.TransformToDevice.M11;
                toDeviceY = src.CompositionTarget.TransformToDevice.M22;
            }
            double w = ActualWidth > 10 ? ActualWidth : (CardBorder.Width + 20);
            double h = ActualHeight > 10 ? ActualHeight : 180;
            int centerPxX = (int)Math.Round(((double.IsNaN(Left) ? 100 : Left) + w / 2.0) * toDeviceX);
            int centerPxY = (int)Math.Round(((double.IsNaN(Top) ? 100 : Top) + h / 2.0) * toDeviceY);
            Forms.Screen screen = Forms.Screen.FromPoint(new System.Drawing.Point(centerPxX, centerPxY));
            return screen ?? Forms.Screen.PrimaryScreen;
        }

        private double GetMonitorDpiScale(Forms.Screen screen)
        {
            if (screen != null)
            {
                try
                {
                    NativeMethods.POINT pt = new NativeMethods.POINT
                    {
                        X = screen.WorkingArea.Left + Math.Max(1, screen.WorkingArea.Width / 2),
                        Y = screen.WorkingArea.Top + Math.Max(1, screen.WorkingArea.Height / 2)
                    };
                    IntPtr hMon = NativeMethods.MonitorFromPoint(pt, NativeMethods.MONITOR_DEFAULTTONEAREST);
                    if (hMon != IntPtr.Zero)
                    {
                        uint dpiX, dpiY;
                        if (NativeMethods.GetDpiForMonitor(hMon, NativeMethods.MDT_EFFECTIVE_DPI, out dpiX, out dpiY) == 0 && dpiX >= 72)
                        {
                            return dpiX / 96.0;
                        }
                    }
                }
                catch
                {
                }
            }

            PresentationSource src = PresentationSource.FromVisual(this);
            if (src != null && src.CompositionTarget != null && src.CompositionTarget.TransformToDevice.M11 > 0.2)
            {
                return src.CompositionTarget.TransformToDevice.M11;
            }
            return 1.0;
        }

        private Rect GetScreenWorkingAreaDips(Forms.Screen screen)
        {
            double scale = GetMonitorDpiScale(screen);
            return new Rect(
                screen.WorkingArea.Left / scale,
                screen.WorkingArea.Top / scale,
                screen.WorkingArea.Width / scale,
                screen.WorkingArea.Height / scale);
        }

        public Task ForceRefreshAllAsync()
        {
            return ForceRefreshInternalAsync(true);
        }

        private async Task ForceRefreshInternalAsync(bool bypassCaches)
        {
            if (_isManualRefreshing)
            {
                return;
            }
            _isManualRefreshing = true;
            SetRefreshingVisual(true);

            try
            {
                await Task.WhenAll(
                    SampleFastTelemetryAsync(bypassCaches),
                    RefreshWeatherAsync(bypassCaches),
                    RefreshMediaAsync(),
                    RefreshAiAsync());

                _lastTelemetryPollUtc = DateTime.UtcNow;
                _lastWeatherPollUtc = DateTime.UtcNow;
                _lastMediaPollUtc = DateTime.UtcNow;
                _lastAiPollUtc = DateTime.UtcNow;
                _lastDataRefreshUtc = DateTime.UtcNow;
                _justUpdatedUntilUtc = DateTime.UtcNow.AddSeconds(2.2);
                UpdateFreshnessLabel();
            }
            finally
            {
                _isManualRefreshing = false;
                SetRefreshingVisual(false);
            }
        }

        private void ApplyWindowStyles()
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            int exStyle = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
            exStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_NOACTIVATE;

            if (_settings.ClickThrough)
            {
                exStyle |= NativeMethods.WS_EX_TRANSPARENT;
            }
            else
            {
                exStyle &= ~NativeMethods.WS_EX_TRANSPARENT;
            }

            NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE, exStyle);

            if (_settings.LayerMode == WindowLayerMode.AlwaysOnTop)
            {
                Topmost = true;
                NativeMethods.SetWindowPos(hwnd, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0,
                    NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_FRAMECHANGED);
            }
            else if (_settings.LayerMode == WindowLayerMode.Desktop)
            {
                Topmost = false;
                NativeMethods.SetWindowPos(hwnd, NativeMethods.HWND_BOTTOM, 0, 0, 0, 0,
                    NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_FRAMECHANGED);
            }
            else
            {
                Topmost = false;
                NativeMethods.SetWindowPos(hwnd, NativeMethods.HWND_NOTOPMOST, 0, 0, 0, 0,
                    NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_FRAMECHANGED);
            }

            ClickThroughBadge.Visibility = _settings.ClickThrough ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ApplyTheme()
        {
            _palette = ThemeManager.ResolvePalette(_settings.Theme, _settings.Opacity);

            CardBorder.Background = _palette.SurfaceBrush;
            CardBorder.BorderBrush = _palette.BorderBrush;
            ShadowOuter.Background = new SolidColorBrush(_palette.IsDark
                ? Color.FromArgb(44, 0, 0, 0)
                : Color.FromArgb(20, 0, 0, 0));

            TimeText.Foreground = _palette.TextPrimary;
            DateText.Foreground = _palette.TextSecondary;
            DateSepText.Foreground = _palette.TextMuted;
            JalaliHeaderDateText.Foreground = _palette.TextSecondary;
            ClickThroughBadge.Foreground = _palette.Accent;

            ExpandButton.Tag = _palette.HoverBrush;
            MenuButton.Tag = _palette.HoverBrush;
            MoreProcessesBtn.Tag = _palette.HoverBrush;
            CompactPlayPauseBtn.Tag = _palette.HoverBrush;
            MediaShuffleBtn.Tag = _palette.HoverBrush;
            MediaRepeatBtn.Tag = _palette.HoverBrush;
            MediaSeekBackBtn.Tag = _palette.HoverBrush;
            MediaPrevBtn.Tag = _palette.HoverBrush;
            MediaPlayPauseBtn.Tag = _palette.HoverBrush;
            MediaNextBtn.Tag = _palette.HoverBrush;
            MediaSeekFwdBtn.Tag = _palette.HoverBrush;
            MediaMuteBtn.Tag = _palette.HoverBrush;
            UnifiedRefreshButton.Tag = _palette.HoverBrush;
            BonfireButton.Tag = _palette.HoverBrush;
            CalendarToggleBtn.Tag = _palette.HoverBrush;
            AiToggleBtn.Tag = _palette.HoverBrush;
            InternetToggleBtn.Tag = _palette.HoverBrush;
            CalPrevBtn.Tag = _palette.HoverBrush;
            CalTodayBtn.Tag = _palette.HoverBrush;
            CalNextBtn.Tag = _palette.HoverBrush;

            QaTerminalBtn.Tag = _palette.HoverBrush;
            QaTaskMgrBtn.Tag = _palette.HoverBrush;
            QaDownloadsBtn.Tag = _palette.HoverBrush;
            QaMuteBtn.Tag = _palette.HoverBrush;
            QaLockBtn.Tag = _palette.HoverBrush;
            QuickActionsBorder.Background = _palette.PillBg;
            QaTerminalIcon.Stroke = _palette.TextSecondary;
            QaTaskMgrIcon.Stroke = _palette.TextSecondary;
            QaDownloadsIcon.Stroke = _palette.TextSecondary;
            QaMuteIcon.Stroke = _palette.TextSecondary;
            QaLockIcon.Stroke = _palette.TextSecondary;

            RefreshIconPath.Fill = _palette.TextSecondary;
            ExpandChevronPath.Stroke = _palette.TextSecondary;
            MenuDotsPath.Fill = _palette.TextSecondary;
            CalPrevPath.Stroke = _palette.TextSecondary;
            CalNextPath.Stroke = _palette.TextSecondary;
            CalendarChevronPath.Stroke = _palette.TextMuted;
            AiChevronPath.Stroke = _palette.TextMuted;
            InternetChevronPath.Stroke = _palette.TextMuted;
            FreshnessText.Foreground = _palette.TextMuted;

            WeatherPillBorder.Background = _palette.PillBg;
            ForecastPillBorder.Background = _palette.PillBg;
            CalendarSurfaceBorder.Background = _palette.PillBg;
            AlbumArtBorder.Background = _palette.PillBg;

            HeaderTempText.Foreground = _palette.TextPrimary;
            HeaderCityText.Foreground = _palette.TextSecondary;

            CpuLabel.Foreground = _palette.TextSecondary;
            RamLabel.Foreground = _palette.TextSecondary;
            GpuLabel.Foreground = _palette.TextSecondary;
            CpuTempSub.Foreground = _palette.TextMuted;
            RamSub.Foreground = _palette.TextMuted;
            GpuTempSub.Foreground = _palette.TextMuted;
            CpuValText.Foreground = _palette.TextPrimary;
            RamValText.Foreground = _palette.TextPrimary;
            GpuValText.Foreground = _palette.TextPrimary;

            CpuTrack.Background = _palette.TrackBrush;
            RamTrack.Background = _palette.TrackBrush;
            GpuTrack.Background = _palette.TrackBrush;

            WhisperText.Foreground = _palette.TextSecondary;
            CompactDevDot.Fill = _palette.TextMuted;
            CompactDevText.Foreground = _palette.TextMuted;
            CompactNetText.Foreground = _palette.TextMuted;
            CompactNoteIcon.Fill = _palette.Accent;
            CompactMediaText.Foreground = _palette.TextSecondary;
            CompactMediaState.Foreground = _palette.TextMuted;
            CompactPlayPauseIcon.Fill = _palette.TextPrimary;
            CompactMediaProgTrack.Background = _palette.TrackBrush;
            CompactMediaProgFill.Background = _palette.Accent;

            DivWeather.Fill = _palette.DividerBrush;
            DivMedia.Fill = _palette.DividerBrush;
            DivCalendar.Fill = _palette.DividerBrush;
            DivSystem.Fill = _palette.DividerBrush;
            DivProcesses.Fill = _palette.DividerBrush;
            DivDev.Fill = _palette.DividerBrush;
            DivAi.Fill = _palette.DividerBrush;
            DivInternet.Fill = _palette.DividerBrush;

            HdrWeather.Foreground = _palette.TextMuted;
            HdrMedia.Foreground = _palette.TextMuted;
            MediaNoteIcon.Fill = _palette.Accent;
            MediaSourceText.Foreground = _palette.TextMuted;
            NothingPlayingText.Foreground = _palette.TextMuted;
            MediaTitleText.Foreground = _palette.TextPrimary;
            MediaSubtitleText.Foreground = _palette.TextSecondary;
            MediaSeekTrack.Background = _palette.TrackBrush;
            MediaSeekFill.Background = _palette.Accent;
            MediaElapsedText.Foreground = _palette.TextMuted;
            MediaRemainingText.Foreground = _palette.TextMuted;
            MediaSeekBackTxt.Foreground = _palette.TextSecondary;
            MediaSeekFwdTxt.Foreground = _palette.TextSecondary;
            MediaPrevIcon.Fill = _palette.TextSecondary;
            MediaPlayPauseIcon.Fill = _palette.TextPrimary;
            MediaNextIcon.Fill = _palette.TextSecondary;
            MediaPlayPauseBtn.Background = _palette.PillBg;
            VolumeTrack.Background = _palette.TrackBrush;
            VolumeFill.Background = _palette.Accent;
            MediaMuteIcon.Stroke = _palette.TextSecondary;

            HdrCalendar.Foreground = _palette.TextMuted;
            CalendarSummaryText.Foreground = _palette.TextSecondary;
            HdrSystem.Foreground = _palette.TextMuted;
            SystemLoadStateText.Foreground = _palette.TextMuted;
            HdrProcesses.Foreground = _palette.TextMuted;
            HdrDev.Foreground = _palette.TextMuted;
            HdrAi.Foreground = _palette.TextMuted;
            AiSummaryText.Foreground = _palette.TextSecondary;
            HdrInternet.Foreground = _palette.TextMuted;

            CalMonthTitle.Foreground = _palette.TextPrimary;
            CalGregorianSubText.Foreground = _palette.TextMuted;

            WeatherConditionText.Foreground = _palette.TextSecondary;
            WeatherMetaText.Foreground = _palette.TextPrimary;
            UptimeText.Foreground = _palette.TextMuted;
            MoreProcessesText.Foreground = _palette.Accent;
            DevCountBadge.Foreground = _palette.TextMuted;
            InternetStatusText.Foreground = _palette.TextSecondary;

            ApplyBonfireVisual();

            _lastSystemRenderKey = string.Empty;
            _lastProcRenderKey = string.Empty;
            _lastDevRenderKey = string.Empty;
            _lastNetRenderKey = string.Empty;
            _lastAiRenderKey = string.Empty;
            _lastMediaRenderKey = string.Empty;
            _lastSessionStripKey = string.Empty;
        }

        private void ApplyBonfireVisual()
        {
            if (_palette == null) return;

            if (_settings.BonfireKindled)
            {
                BonfireBasePath.Stroke = _palette.TextSecondary;
                BonfireSwordPath.Stroke = SwordKindledBrush;
                BonfireEmberPath.Fill = EmberGlowBrush;
                BonfireEmberPath.Opacity = 0.92;
                BonfireButton.Opacity = 0.85;
                BonfireButton.ToolTip = "Kindled · Rest at the bonfire";
            }
            else
            {
                BonfireBasePath.Stroke = _palette.TextMuted;
                BonfireSwordPath.Stroke = _palette.TextMuted;
                BonfireEmberPath.Fill = EmberGlowBrush;
                BonfireEmberPath.Opacity = 0.0;
                BonfireButton.Opacity = 0.42;
                BonfireButton.ToolTip = "Bonfire";
            }
        }

        private void ApplyModeLayout(bool animate)
        {
            double targetWidth = _settings.IsExpanded ? 356 : 288;
            if (animate)
            {
                bool collapsingToPreExpand = !_settings.IsExpanded && _hasPreExpandPos;
                DoubleAnimation widthAnim = new DoubleAnimation
                {
                    To = targetWidth,
                    Duration = TimeSpan.FromMilliseconds(170),
                    EasingFunction = SharedEaseOut
                };
                widthAnim.Completed += delegate
                {
                    CardBorder.BeginAnimation(FrameworkElement.WidthProperty, null);
                    CardBorder.Width = targetWidth;
                    UpdateLayout();
                    if (collapsingToPreExpand && _hasPreExpandPos && !_isDragging && !_settings.IsExpanded)
                    {
                        Left = _preExpandLeft;
                        Top = _preExpandTop;
                        _hasPreExpandPos = false;
                    }
                    ClampToVirtualScreen();
                    _anchorTrackingActive = false;
                };
                CardBorder.BeginAnimation(FrameworkElement.WidthProperty, widthAnim);
            }
            else
            {
                CardBorder.BeginAnimation(FrameworkElement.WidthProperty, null);
                CardBorder.Width = targetWidth;
                _anchorTrackingActive = false;
            }

            if (_settings.IsExpanded)
            {
                WhisperText.MaxWidth = 310;
                ExpandedScroll.MaxHeight = ComputeMaxExpandedHeight();
                ExpandedScroll.Visibility = Visibility.Visible;
                CompactFooterRow.Visibility = Visibility.Collapsed;
                CompactMediaRow.Visibility = Visibility.Collapsed;
                ExpandChevronPath.Data = ChevronUpGeom;
                if (animate)
                {
                    DoubleAnimation fadeIn = new DoubleAnimation
                    {
                        From = 0.0,
                        To = 1.0,
                        Duration = TimeSpan.FromMilliseconds(180),
                        EasingFunction = SharedEaseOut
                    };
                    ExpandedScroll.BeginAnimation(UIElement.OpacityProperty, fadeIn);
                }
                else
                {
                    ExpandedScroll.BeginAnimation(UIElement.OpacityProperty, null);
                    ExpandedScroll.Opacity = 1.0;
                }
            }
            else
            {
                WhisperText.MaxWidth = 248;
                ExpandedScroll.Visibility = Visibility.Collapsed;
                CompactFooterRow.Visibility = Visibility.Visible;
                ExpandChevronPath.Data = ChevronDownGeom;
            }
        }

        private void ApplyCollapsibleStates()
        {
            CalendarBody.Visibility = _settings.CalendarCollapsed ? Visibility.Collapsed : Visibility.Visible;
            CalendarChevronPath.Data = _settings.CalendarCollapsed ? ChevronDownGeom : ChevronUpGeom;

            AiList.Visibility = _settings.AiCollapsed ? Visibility.Collapsed : Visibility.Visible;
            AiChevronPath.Data = _settings.AiCollapsed ? ChevronDownGeom : ChevronUpGeom;

            InternetList.Visibility = _settings.InternetCollapsed ? Visibility.Collapsed : Visibility.Visible;
            InternetChevronPath.Data = _settings.InternetCollapsed ? ChevronDownGeom : ChevronUpGeom;
        }

        private double ComputeMaxExpandedHeight()
        {
            try
            {
                Forms.Screen screen = GetCurrentScreen();
                Rect wa = GetScreenWorkingAreaDips(screen);
                double scale = Math.Max(0.85, _settings.WidgetScale);
                return Math.Max(140, Math.Min(640, ((wa.Height - 24.0) / scale) - 256.0));
            }
            catch
            {
                return 600;
            }
        }

        private void ApplyModuleVisibility()
        {
            ModuleVisibilitySettings m = _settings.Modules;
            WeatherPillBorder.Visibility = m.ShowWeather ? Visibility.Visible : Visibility.Collapsed;
            VitalStripGrid.Visibility = m.ShowSystem ? Visibility.Visible : Visibility.Collapsed;
            WhisperRow.Visibility = m.ShowPersonality ? Visibility.Visible : Visibility.Collapsed;
            QuickActionsBorder.Visibility = (_settings.IsExpanded && m.ShowQuickActions) ? Visibility.Visible : Visibility.Collapsed;

            WeatherDetailSection.Visibility = m.ShowWeather ? Visibility.Visible : Visibility.Collapsed;
            NowPlayingSection.Visibility = m.ShowNowPlaying ? Visibility.Visible : Visibility.Collapsed;
            CalendarSection.Visibility = m.ShowCalendar ? Visibility.Visible : Visibility.Collapsed;
            SystemDetailSection.Visibility = m.ShowSystem ? Visibility.Visible : Visibility.Collapsed;
            ProcessesSection.Visibility = m.ShowProcesses ? Visibility.Visible : Visibility.Collapsed;
            DevSection.Visibility = m.ShowDevActivity ? Visibility.Visible : Visibility.Collapsed;
            AiSection.Visibility = m.ShowAiUsage ? Visibility.Visible : Visibility.Collapsed;
            InternetSection.Visibility = m.ShowInternet ? Visibility.Visible : Visibility.Collapsed;
        }

        private void UpdateClockDisplay()
        {
            DateTime now = DateTime.Now;
            string minuteKey = now.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture) + "|" + (int)_settings.CalendarMode;
            if (string.Equals(minuteKey, _lastClockMinute, StringComparison.Ordinal))
            {
                return;
            }
            _lastClockMinute = minuteKey;

            TimeText.Text = now.ToString("HH:mm", CultureInfo.InvariantCulture);

            if (_settings.CalendarMode == CalendarDisplayMode.JalaliOnly)
            {
                DateText.Visibility = Visibility.Collapsed;
                DateSepText.Visibility = Visibility.Collapsed;
                JalaliHeaderDateText.Visibility = Visibility.Visible;
                JalaliHeaderDateText.Text = JalaliCalendarHelper.FormatFullJalali(now);
            }
            else if (_settings.CalendarMode == CalendarDisplayMode.GregorianOnly)
            {
                DateText.Visibility = Visibility.Visible;
                DateText.Text = now.ToString("ddd, MMM d", CultureInfo.InvariantCulture);
                DateSepText.Visibility = Visibility.Collapsed;
                JalaliHeaderDateText.Visibility = Visibility.Collapsed;
            }
            else
            {
                DateText.Visibility = Visibility.Visible;
                DateText.Text = now.ToString("ddd, MMM d", CultureInfo.InvariantCulture);
                DateSepText.Visibility = Visibility.Visible;
                JalaliHeaderDateText.Visibility = Visibility.Visible;
                JalaliHeaderDateText.Text = JalaliCalendarHelper.FormatShortJalali(now, true);
            }

            CalendarSummaryText.Text = JalaliCalendarHelper.FormatShortJalali(now, true);

            if (_settings.IsExpanded && _settings.Modules.ShowCalendar && !_settings.CalendarCollapsed && _lastRenderedCalendarDay.Date != now.Date)
            {
                RenderJalaliCalendar();
            }
        }

        private async Task SampleFastTelemetryAsync(bool forceRefresh)
        {
            if (_isFastSampling)
            {
                return;
            }
            _isFastSampling = true;
            try
            {
                int procCount = _showMoreProcesses ? Math.Max(8, _settings.ProcessCount + 4) : _settings.ProcessCount;
                bool expanded = _settings.IsExpanded;
                Task<SystemSnapshot> sysTask = _systemService.SampleAsync(procCount, _settings.ShowAllDisks, expanded, forceRefresh);
                Task<DevActivitySnapshot> devTask = _devService.SampleAsync(expanded, forceRefresh);
                Task<NetworkSnapshot> netTask = _networkService.SampleAsync(_settings.ShowPublicIp, forceRefresh);

                await Task.WhenAll(sysTask, devTask, netTask);

                _lastSys = sysTask.Result;
                _lastDev = devTask.Result;
                _lastNet = netTask.Result;
                _lastAudio = _audioService.GetStatus();
                _lastTelemetryUtc = DateTime.UtcNow;

                RenderSystem();
                RenderProcesses();
                RenderDev();
                RenderInternet();
                RenderAudioControls();
                RenderPersonality();
                UpdateFreshnessLabel();
            }
            catch
            {
            }
            finally
            {
                _isFastSampling = false;
            }
        }

        private async Task RefreshWeatherAsync(bool forceRefresh)
        {
            if (!_settings.Modules.ShowWeather || _isWeatherRefreshing)
            {
                return;
            }
            _isWeatherRefreshing = true;
            try
            {
                _lastWeather = await _weatherService.GetWeatherAsync(_settings, forceRefresh);
                RenderWeather();
                RenderPersonality();
                PulseSectionOpacity(WeatherPillBorder);
                if (_settings.IsExpanded)
                {
                    PulseSectionOpacity(WeatherDetailSection);
                }
                UpdateFreshnessLabel();
            }
            catch
            {
            }
            finally
            {
                _isWeatherRefreshing = false;
            }
        }

        private async Task RefreshMediaAsync()
        {
            if (!_settings.Modules.ShowNowPlaying || _isMediaRefreshing)
            {
                return;
            }
            _isMediaRefreshing = true;
            try
            {
                _lastMedia = await _mediaService.GetCurrentMediaAsync();
                RenderMedia();
            }
            catch
            {
            }
            finally
            {
                _isMediaRefreshing = false;
            }
        }

        private async Task RefreshAiAsync()
        {
            if (!_settings.Modules.ShowAiUsage || _isAiRefreshing)
            {
                return;
            }
            _isAiRefreshing = true;
            try
            {
                _lastAi = await _aiService.FetchAllAsync(_secrets, _settings);
                RenderAi();
                if (_settings.IsExpanded && !_settings.AiCollapsed)
                {
                    PulseSectionOpacity(AiSection);
                }
                UpdateFreshnessLabel();
            }
            catch
            {
            }
            finally
            {
                _isAiRefreshing = false;
            }
        }

        private void RenderAllSnapshots()
        {
            if (_palette == null)
            {
                return;
            }

            RenderSystem();
            RenderProcesses();
            RenderDev();
            RenderInternet();
            RenderWeather();
            RenderMedia();
            RenderAudioControls();
            RenderAi();
            RenderPersonality();
            RenderJalaliCalendar();
        }

        private void RenderMedia()
        {
            if (!_settings.Modules.ShowNowPlaying)
            {
                CompactMediaRow.Visibility = Visibility.Collapsed;
                NowPlayingSection.Visibility = Visibility.Collapsed;
                return;
            }

            if (_lastMedia == null || !_lastMedia.HasSession)
            {
                CompactMediaRow.Visibility = Visibility.Collapsed;
                if (_settings.IsExpanded)
                {
                    NowPlayingSection.Visibility = _settings.HideMediaWhenIdle ? Visibility.Collapsed : Visibility.Visible;
                    NothingPlayingText.Visibility = Visibility.Visible;
                    MediaContentGrid.Visibility = Visibility.Collapsed;
                    RenderMediaSessionPills(_lastMedia != null ? _lastMedia.Sessions : null);
                }
                return;
            }

            string summary = string.IsNullOrEmpty(_lastMedia.Artist)
                ? _lastMedia.Title
                : string.Format("{0} · {1}", _lastMedia.Title, _lastMedia.Artist);

            if (!_settings.IsExpanded)
            {
                CompactMediaRow.Visibility = _settings.ShowMediaInCompact ? Visibility.Visible : Visibility.Collapsed;
                CompactMediaText.Text = summary;
                CompactMediaState.Text = _lastMedia.IsPlaying ? "Playing" : "Paused";
                CompactPlayPauseIcon.Data = _lastMedia.IsPlaying ? PauseIconGeom : PlayIconGeom;
                UpdateLiveMediaTimeline();
                return;
            }

            NowPlayingSection.Visibility = Visibility.Visible;
            CompactMediaRow.Visibility = Visibility.Collapsed;
            NothingPlayingText.Visibility = Visibility.Collapsed;
            MediaContentGrid.Visibility = Visibility.Visible;

            RenderMediaSessionPills(_lastMedia.Sessions);

            MediaControlsPanel.Visibility = _settings.ShowMediaControls ? Visibility.Visible : Visibility.Collapsed;
            MediaPlayPauseIcon.Data = _lastMedia.IsPlaying ? PauseIconGeom : PlayIconGeom;
            MediaPrevBtn.IsEnabled = _lastMedia.CanSkipPrevious;
            MediaNextBtn.IsEnabled = _lastMedia.CanSkipNext;
            MediaPlayPauseBtn.IsEnabled = _lastMedia.CanPlayPause || _lastMedia.HasSession;

            MediaSeekBackBtn.Visibility = (_settings.ShowMediaTimeline && _lastMedia.HasTimeline && _lastMedia.CanSeek)
                ? Visibility.Visible : Visibility.Collapsed;
            MediaSeekFwdBtn.Visibility = MediaSeekBackBtn.Visibility;

            MediaExtraLeftPanel.Visibility = _settings.ShowMediaExtraControls ? Visibility.Visible : Visibility.Collapsed;
            if (_settings.ShowMediaExtraControls)
            {
                MediaShuffleBtn.IsEnabled = _lastMedia.CanShuffle;
                bool shufOn = _lastMedia.IsShuffleActive.HasValue && _lastMedia.IsShuffleActive.Value;
                MediaShuffleIcon.Stroke = _lastMedia.CanShuffle
                    ? (shufOn ? _palette.Accent : _palette.TextSecondary)
                    : _palette.TextMuted;
                MediaShuffleBtn.ToolTip = _lastMedia.CanShuffle
                    ? (shufOn ? "Shuffle: On" : "Shuffle: Off")
                    : "Shuffle (unsupported by this player)";

                MediaRepeatBtn.IsEnabled = _lastMedia.CanRepeat;
                bool repOn = _lastMedia.RepeatMode != MediaRepeatState.None;
                MediaRepeatIcon.Stroke = _lastMedia.CanRepeat
                    ? (repOn ? _palette.Accent : _palette.TextSecondary)
                    : _palette.TextMuted;
                MediaRepeatBtn.ToolTip = !_lastMedia.CanRepeat
                    ? "Repeat (unsupported by this player)"
                    : (_lastMedia.RepeatMode == MediaRepeatState.Track
                        ? "Repeat: Track"
                        : (_lastMedia.RepeatMode == MediaRepeatState.List ? "Repeat: Playlist" : "Repeat: Off"));
            }

            string stateLabel = _lastMedia.IsPlaying ? "Playing" : "Paused";
            MediaSourceText.Text = string.IsNullOrEmpty(_lastMedia.SourceApp)
                ? stateLabel
                : string.Format("{0} · {1}", _lastMedia.SourceApp, stateLabel);
            MediaSourceText.Foreground = _lastMedia.IsPlaying ? _palette.DotGood : _palette.TextMuted;

            string trackId = string.Format("{0}|{1}|{2}", _lastMedia.SourceAppId, _lastMedia.Title, _lastMedia.Artist);
            bool trackChanged = !string.Equals(_lastMediaTrackIdentity, trackId, StringComparison.Ordinal);
            if (trackChanged)
            {
                _lastMediaTrackIdentity = trackId;
                StopTitleMarquee();
                MediaTitleText.Text = _lastMedia.Title;
                PulseSectionOpacity(MediaContentGrid);
            }
            else if (!string.Equals(MediaTitleText.Text, _lastMedia.Title, StringComparison.Ordinal))
            {
                MediaTitleText.Text = _lastMedia.Title;
            }

            string sub = _lastMedia.Artist;
            if (!string.IsNullOrEmpty(_lastMedia.Album) && !string.Equals(_lastMedia.Album, _lastMedia.Title, StringComparison.OrdinalIgnoreCase))
            {
                sub = string.IsNullOrEmpty(sub) ? _lastMedia.Album : string.Format("{0} · {1}", sub, _lastMedia.Album);
            }
            MediaSubtitleText.Text = string.IsNullOrEmpty(sub) ? "Media session" : sub;

            MediaTimelinePanel.Visibility = (_settings.ShowMediaTimeline && _lastMedia.HasTimeline)
                ? Visibility.Visible : Visibility.Collapsed;
            UpdateLiveMediaTimeline();

            if (!_settings.ShowAlbumArt)
            {
                AlbumArtBorder.Visibility = Visibility.Collapsed;
                return;
            }

            string thumbKey = string.Format("{0}|{1}", trackId, _lastMedia.ThumbnailBytes != null ? _lastMedia.ThumbnailBytes.Length : 0);
            if (!string.Equals(_lastMediaRenderKey, thumbKey, StringComparison.Ordinal))
            {
                _lastMediaRenderKey = thumbKey;
                if (_lastMedia.ThumbnailBytes != null && _lastMedia.ThumbnailBytes.Length > 0)
                {
                    try
                    {
                        using (MemoryStream ms = new MemoryStream(_lastMedia.ThumbnailBytes))
                        {
                            BitmapImage bmp = new BitmapImage();
                            bmp.BeginInit();
                            bmp.CacheOption = BitmapCacheOption.OnLoad;
                            bmp.DecodePixelWidth = 76;
                            bmp.StreamSource = ms;
                            bmp.EndInit();
                            bmp.Freeze();
                            AlbumArtImage.Source = bmp;
                            AlbumArtBorder.Visibility = Visibility.Visible;
                            PulseSectionOpacity(AlbumArtBorder);
                        }
                    }
                    catch
                    {
                        AlbumArtBorder.Visibility = Visibility.Collapsed;
                    }
                }
                else
                {
                    AlbumArtBorder.Visibility = Visibility.Collapsed;
                }
            }
        }

        private void RenderMediaSessionPills(List<MediaSessionSummary> sessions)
        {
            if (sessions == null || sessions.Count <= 1)
            {
                if (!string.Equals(_lastSessionStripKey, "single", StringComparison.Ordinal))
                {
                    _lastSessionStripKey = "single";
                    MediaSessionsPanel.Children.Clear();
                    MediaSessionsPanel.Visibility = Visibility.Collapsed;
                }
                return;
            }

            StringBuilder sb = new StringBuilder();
            foreach (MediaSessionSummary s in sessions)
            {
                sb.Append(s.AppId).Append(':').Append(s.IsSelected).Append(':').Append(s.IsPlaying).Append('|');
            }
            string key = sb.ToString();
            if (string.Equals(_lastSessionStripKey, key, StringComparison.Ordinal))
            {
                return;
            }
            _lastSessionStripKey = key;

            MediaSessionsPanel.Visibility = Visibility.Visible;
            MediaSessionsPanel.Children.Clear();

            for (int i = 0; i < sessions.Count && i < 4; i++)
            {
                MediaSessionSummary s = sessions[i];
                string appIdCaptured = s.AppId;

                Border pill = new Border
                {
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(6, 2, 6, 2),
                    Margin = new Thickness(i == 0 ? 0 : 4, 0, 0, 0),
                    Cursor = Cursors.Hand,
                    Background = s.IsSelected ? _palette.PillBg : Brushes.Transparent,
                    BorderThickness = new Thickness(1),
                    BorderBrush = s.IsSelected ? _palette.Accent : _palette.DividerBrush,
                    ToolTip = "Switch control to " + s.DisplayName
                };

                StackPanel content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                if (s.IsPlaying)
                {
                    content.Children.Add(new Ellipse
                    {
                        Width = 4.5,
                        Height = 4.5,
                        Fill = _palette.DotGood,
                        Margin = new Thickness(0, 0, 4, 0),
                        VerticalAlignment = VerticalAlignment.Center
                    });
                }
                content.Children.Add(new TextBlock
                {
                    Text = s.DisplayName,
                    FontSize = 9.5,
                    FontWeight = s.IsSelected ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = s.IsSelected ? _palette.TextPrimary : _palette.TextMuted
                });
                pill.Child = content;
                pill.MouseLeftButtonUp += delegate { _mediaService.SelectSessionAppId(appIdCaptured); };
                MediaSessionsPanel.Children.Add(pill);
            }
        }

        private void UpdateLiveMediaTimeline()
        {
            if (_lastMedia == null || !_lastMedia.HasSession || !_lastMedia.HasTimeline || !_settings.ShowMediaTimeline)
            {
                CompactMediaProgGrid.Visibility = Visibility.Collapsed;
                return;
            }

            TimeSpan total = _lastMedia.EndTime - _lastMedia.StartTime;
            if (total.TotalSeconds < 1.0)
            {
                CompactMediaProgGrid.Visibility = Visibility.Collapsed;
                return;
            }

            TimeSpan livePos = MediaControlService.ComputeLivePosition(_lastMedia);
            TimeSpan elapsed = livePos - _lastMedia.StartTime;
            if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;
            if (elapsed > total) elapsed = total;

            double ratio = Math.Max(0.0, Math.Min(1.0, elapsed.TotalSeconds / total.TotalSeconds));

            if (!_settings.IsExpanded)
            {
                CompactMediaProgGrid.Visibility = Visibility.Visible;
                CompactMediaProgScale.ScaleX = ratio;
                return;
            }

            double trackWidth = MediaSeekBarHost.ActualWidth;
            if (trackWidth <= 10)
            {
                trackWidth = CardBorder.Width - 32;
            }
            MediaSeekFill.Width = Math.Max(0.0, trackWidth * ratio);

            MediaElapsedText.Text = FormatDuration(elapsed);
            TimeSpan remaining = total - elapsed;
            MediaRemainingText.Text = "-" + FormatDuration(remaining);
        }

        private static string FormatDuration(TimeSpan ts)
        {
            if (ts < TimeSpan.Zero) ts = TimeSpan.Zero;
            if (ts.TotalHours >= 1.0)
            {
                return string.Format("{0}:{1:00}:{2:00}", (int)ts.TotalHours, ts.Minutes, ts.Seconds);
            }
            return string.Format("{0}:{1:00}", (int)ts.TotalMinutes, ts.Seconds);
        }

        private void RenderAudioControls()
        {
            if (_palette == null || _lastAudio == null) return;

            bool showVol = _settings.ShowMasterVolumeInMedia && _lastAudio.Available;
            MediaVolumePanel.Visibility = showVol ? Visibility.Visible : Visibility.Collapsed;

            QaMuteIcon.Data = _lastAudio.IsMuted ? MuteOnGeom : MuteOffGeom;
            QaMuteIcon.Stroke = _lastAudio.IsMuted ? _palette.DotWarn : _palette.TextSecondary;
            QaMuteBtn.ToolTip = _lastAudio.Available
                ? string.Format("{0} ({1:F0}%)", _lastAudio.IsMuted ? "Muted — Click to Unmute" : "Mute Audio", _lastAudio.VolumePercent)
                : "Audio control unavailable";

            if (showVol)
            {
                MediaMuteIcon.Data = _lastAudio.IsMuted ? MuteOnGeom : MuteOffGeom;
                MediaMuteIcon.Stroke = _lastAudio.IsMuted ? _palette.DotWarn : _palette.TextSecondary;
                VolumeFill.Background = _lastAudio.IsMuted ? _palette.TextMuted : _palette.Accent;
                double w = VolumeBarHost.Width > 0 ? VolumeBarHost.Width : 40;
                VolumeFill.Width = Math.Max(0.0, w * (_lastAudio.VolumePercent / 100.0));
                VolumeBarHost.ToolTip = string.Format("System Volume: {0:F0}%", _lastAudio.VolumePercent);
            }
        }

        private void RenderJalaliCalendar()
        {
            DateTime today = DateTime.Now.Date;
            CalendarSummaryText.Text = JalaliCalendarHelper.FormatShortJalali(today, true);

            if (!_settings.IsExpanded || !_settings.Modules.ShowCalendar || _settings.CalendarCollapsed || _palette == null)
            {
                return;
            }

            _lastRenderedCalendarDay = today;

            CalMonthTitle.Text = JalaliCalendarHelper.FormatMonthHeader(_calYear, _calMonth);
            CalGregorianSubText.Text = JalaliCalendarHelper.FormatGregorianSpanForJalaliMonth(_calYear, _calMonth);

            CalWeekdayGrid.Children.Clear();
            for (int i = 0; i < JalaliCalendarHelper.WeekdayShortLetters.Length; i++)
            {
                bool isFri = (i == 6);
                CalWeekdayGrid.Children.Add(new TextBlock
                {
                    Text = JalaliCalendarHelper.WeekdayShortLetters[i],
                    FontSize = 10,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Foreground = isFri ? _palette.DotAlert : _palette.TextMuted,
                    Margin = new Thickness(0, 0, 0, 2)
                });
            }

            CalDaysGrid.Children.Clear();
            List<JalaliDayCell> cells = JalaliCalendarHelper.BuildMonthGrid(_calYear, _calMonth, today);
            Brush todayFg = new SolidColorBrush(_palette.IsDark ? Color.FromRgb(20, 24, 32) : Colors.White);
            todayFg.Freeze();

            foreach (JalaliDayCell cell in cells)
            {
                Border pill = new Border
                {
                    Width = 24,
                    Height = 22,
                    CornerRadius = new CornerRadius(11),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 1, 0, 1),
                    Background = cell.IsToday ? _palette.Accent : Brushes.Transparent,
                    ToolTip = string.Format("{0} · {1}",
                        JalaliCalendarHelper.FormatFullJalali(cell.GregorianDate),
                        cell.GregorianDate.ToString("ddd, MMM d, yyyy", CultureInfo.InvariantCulture))
                };

                Brush fg = cell.IsToday
                    ? todayFg
                    : (!cell.IsCurrentMonth
                        ? _palette.TextMuted
                        : (cell.IsFriday ? _palette.DotAlert : _palette.TextPrimary));

                TextBlock num = new TextBlock
                {
                    Text = JalaliCalendarHelper.ToPersianDigits(cell.JalaliDay),
                    FontSize = 11,
                    FontWeight = cell.IsToday ? FontWeights.SemiBold : FontWeights.Normal,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = fg,
                    Opacity = cell.IsCurrentMonth || cell.IsToday ? 1.0 : 0.42
                };

                pill.Child = num;
                CalDaysGrid.Children.Add(pill);
            }
        }

        private void CalendarToggleBtn_Click(object sender, RoutedEventArgs e)
        {
            BeginAnchorTransition(true, false);
            _settings.CalendarCollapsed = !_settings.CalendarCollapsed;
            _settingsService.SaveSettings(_settings);
            ApplyCollapsibleStates();
            if (!_settings.CalendarCollapsed)
            {
                RenderJalaliCalendar();
            }
            UpdateLayout();
            ApplyAnchorAlignment(ActualWidth, ActualHeight);
            _anchorTrackingActive = false;
        }

        private void AiToggleBtn_Click(object sender, RoutedEventArgs e)
        {
            BeginAnchorTransition(true, false);
            _settings.AiCollapsed = !_settings.AiCollapsed;
            _settingsService.SaveSettings(_settings);
            ApplyCollapsibleStates();
            if (!_settings.AiCollapsed)
            {
                _lastAiRenderKey = string.Empty;
                RenderAi();
            }
            UpdateLayout();
            ApplyAnchorAlignment(ActualWidth, ActualHeight);
            _anchorTrackingActive = false;
        }

        private void InternetToggleBtn_Click(object sender, RoutedEventArgs e)
        {
            BeginAnchorTransition(true, false);
            _settings.InternetCollapsed = !_settings.InternetCollapsed;
            _settingsService.SaveSettings(_settings);
            ApplyCollapsibleStates();
            if (!_settings.InternetCollapsed)
            {
                _lastNetRenderKey = string.Empty;
                RenderInternet();
            }
            UpdateLayout();
            ApplyAnchorAlignment(ActualWidth, ActualHeight);
            _anchorTrackingActive = false;
        }

        private void CalPrevBtn_Click(object sender, RoutedEventArgs e)
        {
            JalaliCalendarHelper.AddMonths(ref _calYear, ref _calMonth, -1);
            RenderJalaliCalendar();
        }

        private void CalNextBtn_Click(object sender, RoutedEventArgs e)
        {
            JalaliCalendarHelper.AddMonths(ref _calYear, ref _calMonth, 1);
            RenderJalaliCalendar();
        }

        private void CalTodayBtn_Click(object sender, RoutedEventArgs e)
        {
            int unusedDay;
            JalaliCalendarHelper.GetJalaliDate(DateTime.Now, out _calYear, out _calMonth, out unusedDay);
            RenderJalaliCalendar();
        }

        private void RenderSystem()
        {
            if (_lastSys == null || _palette == null)
            {
                return;
            }

            CpuValText.Text = string.Format("{0:F0}%", _lastSys.CpuPercent);
            CpuTempSub.Text = _lastSys.CpuTempCelsius.HasValue
                ? string.Format("{0:F0}°", FormatTemp(_lastSys.CpuTempCelsius.Value))
                : GetLoadWord(_lastSys.CpuPercent);
            UpdateProgressBar(CpuBar, _lastSys.CpuPercent);
            UpdateSparkline(CpuSparkLine, _lastSys.CpuHistory, 42, 13, 100.0, PickMetricColor(_lastSys.CpuPercent));

            RamValText.Text = string.Format("{0:F0}%", _lastSys.RamPercent);
            RamSub.Text = string.Format(CultureInfo.InvariantCulture, "{0:F1}G", _lastSys.RamUsedGb);
            UpdateProgressBar(RamBar, _lastSys.RamPercent);
            UpdateSparkline(RamSparkLine, _lastSys.RamHistory, 42, 13, 100.0, PickMetricColor(_lastSys.RamPercent));

            if (_lastSys.GpuAvailable && _lastSys.GpuPercent.HasValue)
            {
                GpuValText.Text = string.Format("{0:F0}%", _lastSys.GpuPercent.Value);
                GpuTempSub.Text = _lastSys.GpuTempCelsius.HasValue
                    ? string.Format("{0:F0}°", FormatTemp(_lastSys.GpuTempCelsius.Value))
                    : GetLoadWord(_lastSys.GpuPercent.Value);
                UpdateProgressBar(GpuBar, _lastSys.GpuPercent.Value);
                UpdateSparkline(GpuSparkLine, _lastSys.GpuHistory, 42, 13, 100.0, PickMetricColor(_lastSys.GpuPercent.Value));
            }
            else
            {
                GpuValText.Text = "N/A";
                GpuTempSub.Text = string.Empty;
                UpdateProgressBar(GpuBar, 0);
                GpuSparkLine.Points.Clear();
            }

            double peak = Math.Max(_lastSys.CpuPercent, Math.Max(_lastSys.RamPercent, _lastSys.GpuPercent ?? 0.0));
            string sysStateWord = GetOverallHealthWord(_lastSys.CpuPercent, _lastSys.RamPercent, _lastSys.GpuPercent ?? 0.0);
            SystemLoadStateText.Text = "· " + sysStateWord;
            SystemLoadStateText.Foreground = peak >= 85 ? _palette.DotAlert : (peak >= 65 ? _palette.DotWarn : _palette.DotGood);

            if (!_settings.IsExpanded)
            {
                return;
            }

            string uptimeStr = "up " + FormatUptime(_lastSys.Uptime);
            UptimeText.Text = uptimeStr;

            StringBuilder keySb = new StringBuilder();
            keySb.Append(uptimeStr).Append('|')
                .AppendFormat(CultureInfo.InvariantCulture, "{0:F1}/{1:F1}", _lastSys.RamUsedGb, _lastSys.RamTotalGb).Append('|')
                .Append(_lastSys.GpuAvailable).Append('|')
                .AppendFormat(CultureInfo.InvariantCulture, "{0:F1}/{1:F0}", _lastSys.VramUsedGb ?? -1, _lastSys.GpuTempCelsius ?? -1).Append('|')
                .Append(_lastSys.HasBattery ? _lastSys.BatteryPercent : -1).Append('|').Append(_lastSys.IsCharging);
            foreach (DiskUsageItem d in _lastSys.Disks)
            {
                keySb.Append('|').Append(d.Name).AppendFormat(CultureInfo.InvariantCulture, "{0:F0}", d.UsedGb);
            }
            string renderKey = keySb.ToString();
            if (string.Equals(_lastSystemRenderKey, renderKey, StringComparison.Ordinal))
            {
                return;
            }
            _lastSystemRenderKey = renderKey;

            SystemDetailList.Children.Clear();
            AddKeyValueRow(SystemDetailList, "Memory",
                string.Format(CultureInfo.InvariantCulture, "{0:F1} / {1:F1} GB ({2:F0}%)", _lastSys.RamUsedGb, _lastSys.RamTotalGb, _lastSys.RamPercent));

            if (_lastSys.GpuAvailable)
            {
                string gpuText = _lastSys.VramUsedGb.HasValue && _lastSys.VramTotalGb.HasValue
                    ? string.Format(CultureInfo.InvariantCulture, "{0:F1} / {1:F1} GB VRAM", _lastSys.VramUsedGb.Value, _lastSys.VramTotalGb.Value)
                    : "Active";
                if (_lastSys.GpuTempCelsius.HasValue)
                {
                    gpuText += string.Format(" · {0:F0}°{1}", FormatTemp(_lastSys.GpuTempCelsius.Value), TempUnit());
                }
                AddKeyValueRow(SystemDetailList, string.IsNullOrEmpty(_lastSys.GpuName) ? "GPU" : ShortenGpuName(_lastSys.GpuName), gpuText);
            }
            else
            {
                AddKeyValueRow(SystemDetailList, "GPU", "Unavailable");
            }

            foreach (DiskUsageItem disk in _lastSys.Disks)
            {
                AddKeyValueRow(SystemDetailList, "Disk " + disk.Name,
                    string.Format(CultureInfo.InvariantCulture, "{0:F0} / {1:F0} GB ({2:F0}%)", disk.UsedGb, disk.TotalGb, disk.UsagePercent));
            }

            if (_lastSys.HasBattery)
            {
                string bat = string.Format("{0}% · {1}", _lastSys.BatteryPercent, _lastSys.IsCharging ? "Plugged in" : "On battery");
                if (_lastSys.BatterySaver)
                {
                    bat += " (Saver)";
                }
                AddKeyValueRow(SystemDetailList, "Battery", bat);
            }
        }

        private static string GetLoadWord(double pct)
        {
            if (pct >= 85) return "heavy";
            if (pct >= 55) return "busy";
            if (pct >= 18) return "norm";
            return "idle";
        }

        private static string GetOverallHealthWord(double cpu, double ram, double gpu)
        {
            if (cpu >= 85 || gpu >= 88 || ram >= 90) return "Heavily loaded";
            if (cpu >= 55 || gpu >= 55 || ram >= 80) return "Busy";
            if (cpu >= 15 || gpu >= 15) return "Normal";
            return "Idle";
        }

        private Brush PickMetricColor(double pct)
        {
            if (pct >= 85) return _palette.DotAlert;
            if (pct >= 68) return _palette.DotWarn;
            return _palette.Accent;
        }

        private static void UpdateSparkline(Polyline line, double[] samples, double width, double height, double maxVal, Brush stroke)
        {
            line.Stroke = stroke;
            line.Opacity = 0.72;
            PointCollection pts = new PointCollection();
            if (samples == null || samples.Length < 2)
            {
                line.Points = pts;
                return;
            }

            double ceiling = maxVal > 0 ? maxVal : 1.0;
            if (maxVal <= 0)
            {
                double peak = 1.0;
                for (int i = 0; i < samples.Length; i++)
                {
                    if (samples[i] > peak) peak = samples[i];
                }
                ceiling = peak;
            }

            int n = samples.Length;
            for (int i = 0; i < n; i++)
            {
                double x = n > 1 ? (i * width / (n - 1)) : width;
                double norm = Math.Max(0.0, Math.Min(1.0, samples[i] / ceiling));
                double y = (height - 1.5) - (norm * (height - 3.0));
                pts.Add(new Point(x, y));
            }
            line.Points = pts;
        }

        private void RenderProcesses()
        {
            if (!_settings.IsExpanded)
            {
                return;
            }
            if (_lastSys == null || _lastSys.TopProcesses.Count == 0)
            {
                if (!string.Equals(_lastProcRenderKey, "empty", StringComparison.Ordinal))
                {
                    _lastProcRenderKey = "empty";
                    ProcessesList.Children.Clear();
                    AddMutedLine(ProcessesList, "Sampling processes...");
                }
                return;
            }

            MoreProcessesText.Text = _showMoreProcesses ? "Less" : "More";

            StringBuilder keySb = new StringBuilder();
            keySb.Append(_showMoreProcesses);
            foreach (ProcessConsumerItem p in _lastSys.TopProcesses)
            {
                keySb.Append('|').Append(p.DisplayName).Append(':').Append(p.MemoryBytes / (1024 * 1024)).Append(':').Append((int)Math.Round(p.CpuPercent));
            }
            string renderKey = keySb.ToString();
            if (string.Equals(_lastProcRenderKey, renderKey, StringComparison.Ordinal))
            {
                return;
            }
            _lastProcRenderKey = renderKey;

            ProcessesList.Children.Clear();
            foreach (ProcessConsumerItem p in _lastSys.TopProcesses)
            {
                string memText = FormatBytes(p.MemoryBytes);
                if (p.CpuPercent >= 1.5)
                {
                    memText = string.Format(CultureInfo.InvariantCulture, "{0} · {1:F0}%", memText, p.CpuPercent);
                }
                AddKeyValueRow(ProcessesList, p.DisplayName, memText);
            }
        }

        private void RenderDev()
        {
            if (_lastDev == null || _lastDev.Items.Count == 0)
            {
                CompactDevDot.Fill = _palette.TextMuted;
                CompactDevText.Text = "Desk quiet";
                if (_settings.IsExpanded && !string.Equals(_lastDevRenderKey, "idle", StringComparison.Ordinal))
                {
                    _lastDevRenderKey = "idle";
                    DevList.Children.Clear();
                    DevCountBadge.Text = "idle";
                    AddMutedLine(DevList, "No active terminal or dev processes");
                }
                return;
            }

            CompactDevDot.Fill = _palette.DotGood;
            CompactDevText.Text = string.Format("{0} dev active", _lastDev.ActiveCount);
            if (!_settings.IsExpanded)
            {
                return;
            }

            StringBuilder keySb = new StringBuilder();
            keySb.Append(_lastDev.ActiveCount);
            foreach (DevActivityItem item in _lastDev.Items)
            {
                keySb.Append('|').Append(item.Name).Append(':').Append(item.StatusText).Append(':').Append(item.IsBusy);
            }
            string renderKey = keySb.ToString();
            if (string.Equals(_lastDevRenderKey, renderKey, StringComparison.Ordinal))
            {
                return;
            }
            _lastDevRenderKey = renderKey;

            DevList.Children.Clear();
            DevCountBadge.Text = string.Format("{0} active", _lastDev.ActiveCount);

            foreach (DevActivityItem item in _lastDev.Items)
            {
                AddStatusRow(DevList, item.Name, item.StatusText, item.IsBusy ? _palette.DotGood : _palette.TextMuted);
            }
        }

        private void RenderInternet()
        {
            if (_lastNet == null)
            {
                return;
            }

            string rateStr = string.Format("↑ {0}/s  ↓ {1}/s",
                FormatShortRate(_lastNet.UploadBytesPerSec),
                FormatShortRate(_lastNet.DownloadBytesPerSec));
            CompactNetText.Text = rateStr;

            if (!_settings.IsExpanded)
            {
                return;
            }

            if (_lastNet.IsConnected)
            {
                string pingText = _lastNet.PingMs == 0 ? "<1 ms" : string.Format("{0} ms", _lastNet.PingMs.Value);
                string pingPart = _lastNet.PingMs.HasValue ? (" · " + pingText) : string.Empty;
                InternetStatusText.Text = _lastNet.ConnectionName + pingPart;
                InternetStatusText.Foreground = _palette.DotGood;
            }
            else
            {
                InternetStatusText.Text = "Offline";
                InternetStatusText.Foreground = _palette.DotAlert;
            }

            if (_settings.InternetCollapsed)
            {
                return;
            }

            string renderKey = string.Format("{0}|{1}|{2}|{3}|{4}|{5}",
                _lastNet.IsConnected, _lastNet.ConnectionName, _lastNet.PingMs, rateStr,
                _lastNet.DownHistoryKb != null ? _lastNet.DownHistoryKb.Length : 0,
                _settings.ShowPublicIp ? _lastNet.PublicIp : "");
            if (string.Equals(_lastNetRenderKey, renderKey, StringComparison.Ordinal))
            {
                return;
            }
            _lastNetRenderKey = renderKey;

            InternetList.Children.Clear();
            AddKeyValueRow(InternetList, "Throughput",
                string.Format("↑ {0}/s   ↓ {1}/s", FormatShortRate(_lastNet.UploadBytesPerSec), FormatShortRate(_lastNet.DownloadBytesPerSec)));

            if (_lastNet.DownHistoryKb != null && _lastNet.DownHistoryKb.Length >= 2)
            {
                Canvas netCanvas = new Canvas { Width = 310, Height = 16, Margin = new Thickness(0, 3, 0, 2) };
                Polyline netLine = new Polyline { StrokeThickness = 1.3, StrokeLineJoin = PenLineJoin.Round };
                UpdateSparkline(netLine, _lastNet.DownHistoryKb, 310, 16, 0.0, _palette.Accent);
                netCanvas.Children.Add(netLine);
                InternetList.Children.Add(netCanvas);
            }

            if (_settings.ShowPublicIp)
            {
                AddKeyValueRow(InternetList, "Public IP", string.IsNullOrEmpty(_lastNet.PublicIp) ? "Unavailable" : _lastNet.PublicIp);
            }
        }

        private void RenderWeather()
        {
            if (_lastWeather == null)
            {
                return;
            }

            if (!_lastWeather.Available)
            {
                HeaderTempText.Text = "--°";
                HeaderCityText.Text = string.IsNullOrEmpty(_lastWeather.ErrorMessage) ? "Tehran · Offline" : ("Tehran · " + _lastWeather.ErrorMessage);
                HeaderWeatherIcon.Content = WeatherIconHelper.BuildIcon(3, true, _palette.IsDark, 22);
                WeatherConditionText.Text = "Weather unavailable";
                WeatherConditionText.Foreground = _palette.DotAlert;
                WeatherMetaText.Text = _lastWeather.ErrorMessage == "Rate limited"
                    ? "Open-Meteo rate limit — retrying shortly"
                    : "Tehran weather offline";
                ForecastGrid.Children.Clear();
                ForecastPillBorder.Visibility = Visibility.Collapsed;
                return;
            }

            double currentT = FormatTemp(_lastWeather.TemperatureCelsius);
            HeaderTempText.Text = string.Format("{0:F0}°", currentT);
            HeaderCityText.Text = _lastWeather.IsStale ? "Tehran · cached" : "Tehran";
            HeaderWeatherIcon.Content = WeatherIconHelper.BuildIcon(_lastWeather.WeatherCode, _lastWeather.IsDay, _palette.IsDark, 22);

            if (_lastWeather.IsStale)
            {
                int staleMins = Math.Max(1, (int)(DateTime.Now - _lastWeather.UpdatedAt).TotalMinutes);
                WeatherConditionText.Text = string.Format("{0:F0}° · {1} (cached {2}m ago)", currentT, _lastWeather.Condition, staleMins);
                WeatherConditionText.Foreground = _palette.DotWarn;
            }
            else
            {
                WeatherConditionText.Text = string.Format("{0:F0}° · {1}", currentT, _lastWeather.Condition);
                WeatherConditionText.Foreground = _palette.TextSecondary;
            }

            string hiLo = (_lastWeather.TodayHighCelsius.HasValue && _lastWeather.TodayLowCelsius.HasValue)
                ? string.Format(CultureInfo.InvariantCulture, "↑ {0:F0}° ↓ {1:F0}° · ",
                    FormatTemp(_lastWeather.TodayHighCelsius.Value),
                    FormatTemp(_lastWeather.TodayLowCelsius.Value))
                : string.Empty;

            WeatherMetaText.Text = string.Format(
                CultureInfo.InvariantCulture,
                "{0}Feels {1:F0}°{2} · {3}% · {4:F0} km/h",
                hiLo,
                FormatTemp(_lastWeather.FeelsLikeCelsius),
                TempUnit(),
                _lastWeather.HumidityPercent,
                _lastWeather.WindKmh);

            ForecastGrid.Children.Clear();
            ForecastPillBorder.Visibility = _lastWeather.DailyForecast.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            for (int i = 0; i < _lastWeather.DailyForecast.Count && i < 4; i++)
            {
                DailyForecastItem day = _lastWeather.DailyForecast[i];
                StackPanel cell = new StackPanel
                {
                    Orientation = Orientation.Vertical,
                    HorizontalAlignment = HorizontalAlignment.Center
                };

                TextBlock lbl = new TextBlock
                {
                    Text = day.DayLabel,
                    FontSize = 9.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = i == 0 ? _palette.Accent : _palette.TextMuted,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 0, 0, 3)
                };

                UIElement ico = WeatherIconHelper.BuildIcon(day.WeatherCode, true, _palette.IsDark, 16);
                if (ico is FrameworkElement)
                {
                    ((FrameworkElement)ico).HorizontalAlignment = HorizontalAlignment.Center;
                    ((FrameworkElement)ico).ToolTip = day.Condition;
                }

                TextBlock temps = new TextBlock
                {
                    Text = string.Format(CultureInfo.InvariantCulture, "{0:F0}° / {1:F0}°",
                        FormatTemp(day.HighCelsius), FormatTemp(day.LowCelsius)),
                    FontSize = 10.5,
                    FontWeight = FontWeights.Medium,
                    Foreground = _palette.TextPrimary,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 3, 0, 0)
                };
                System.Windows.Documents.Typography.SetNumeralAlignment(temps, FontNumeralAlignment.Tabular);

                cell.Children.Add(lbl);
                cell.Children.Add(ico);
                cell.Children.Add(temps);
                Grid.SetColumn(cell, i);
                ForecastGrid.Children.Add(cell);
            }
        }

        private void RenderAi()
        {
            if (!_settings.IsExpanded)
            {
                return;
            }
            if (_lastAi == null || _lastAi.Providers.Count == 0)
            {
                AiSummaryText.Text = "Checking…";
                if (!string.Equals(_lastAiRenderKey, "checking", StringComparison.Ordinal))
                {
                    _lastAiRenderKey = "checking";
                    AiList.Children.Clear();
                    AddMutedLine(AiList, "Checking providers...");
                }
                return;
            }

            int connected = 0;
            string firstConnected = string.Empty;
            foreach (AiProviderUsage p in _lastAi.Providers)
            {
                if (p.State == AiProviderState.Connected)
                {
                    connected++;
                    if (string.IsNullOrEmpty(firstConnected))
                    {
                        firstConnected = string.Format("{0} · {1}", p.ProviderName, p.PrimaryMetric);
                    }
                }
            }
            AiSummaryText.Text = connected > 0
                ? (connected == 1 ? firstConnected : string.Format("{0} connected", connected))
                : "None active";

            if (_settings.AiCollapsed)
            {
                return;
            }

            string updatedStr = _lastAi.UpdatedAt.ToString("HH:mm", CultureInfo.InvariantCulture);
            StringBuilder keySb = new StringBuilder(updatedStr);
            foreach (AiProviderUsage p in _lastAi.Providers)
            {
                keySb.Append('|').Append(p.ProviderName).Append(':').Append((int)p.State).Append(':').Append(p.PrimaryMetric).Append(':').Append(p.SecondaryMetric);
            }
            string renderKey = keySb.ToString();
            if (string.Equals(_lastAiRenderKey, renderKey, StringComparison.Ordinal))
            {
                return;
            }
            _lastAiRenderKey = renderKey;

            AiList.Children.Clear();
            foreach (AiProviderUsage p in _lastAi.Providers)
            {
                Brush dotColor = p.State == AiProviderState.Connected
                    ? _palette.DotGood
                    : (p.State == AiProviderState.Unavailable ? _palette.DotWarn : _palette.TextMuted);

                string rightText = string.IsNullOrEmpty(p.SecondaryMetric)
                    ? p.PrimaryMetric
                    : string.Format("{0} · {1}", p.PrimaryMetric, p.SecondaryMetric);

                AddStatusRow(AiList, p.ProviderName, rightText, dotColor);
            }
        }

        private void RenderPersonality()
        {
            if (!_settings.Modules.ShowPersonality)
            {
                return;
            }

            if (_bonfireWhisperUntilUtc != DateTime.MinValue && DateTime.UtcNow < _bonfireWhisperUntilUtc)
            {
                WhisperText.Text = _bonfireWhisperText;
                MoodDot.Fill = EmberGlowBrush;
                return;
            }

            string whisper = _personalityService.GetContextualWhisper(_lastSys, _lastWeather, _lastNet, _lastDev);
            WhisperText.Text = whisper;

            if (_lastNet != null && !_lastNet.IsConnected)
            {
                MoodDot.Fill = _palette.DotAlert;
            }
            else if (_lastSys != null && (_lastSys.RamPercent >= 85 || _lastSys.CpuPercent >= 78))
            {
                MoodDot.Fill = _palette.DotWarn;
            }
            else
            {
                MoodDot.Fill = _palette.DotGood;
            }
        }

        private void UpdateProgressBar(Border bar, double percent)
        {
            double clamped = Math.Max(0.0, Math.Min(100.0, percent));
            double target = clamped / 100.0;
            ScaleTransform st = bar.RenderTransform as ScaleTransform;
            if (st != null && Math.Abs(st.ScaleX - target) > 0.004)
            {
                DoubleAnimation anim = new DoubleAnimation
                {
                    To = target,
                    Duration = TimeSpan.FromMilliseconds(280),
                    EasingFunction = SharedEaseOut
                };
                st.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
            }
            bar.Background = PickMetricColor(clamped);
        }

        private void SetRefreshingVisual(bool refreshing)
        {
            UnifiedRefreshButton.IsEnabled = !refreshing;

            RotateTransform rt = RefreshIconPath.RenderTransform as RotateTransform;
            if (rt != null)
            {
                if (refreshing)
                {
                    DoubleAnimation spin = new DoubleAnimation
                    {
                        From = 0,
                        To = 360,
                        Duration = TimeSpan.FromMilliseconds(720),
                        RepeatBehavior = RepeatBehavior.Forever
                    };
                    rt.BeginAnimation(RotateTransform.AngleProperty, spin);
                }
                else
                {
                    rt.BeginAnimation(RotateTransform.AngleProperty, null);
                    rt.Angle = 0;
                }
            }

            UpdateFreshnessLabel();
        }

        private void ShowTransientActionFeedback(string message)
        {
            _actionFeedbackText = message;
            _actionFeedbackUntilUtc = DateTime.UtcNow.AddSeconds(2.2);
            UpdateFreshnessLabel();
        }

        private void UpdateFreshnessLabel()
        {
            if (_palette == null)
            {
                return;
            }

            string nextText;
            Brush nextBrush;

            DateTime now = DateTime.UtcNow;
            DateTime stamp = _lastDataRefreshUtc != DateTime.MinValue ? _lastDataRefreshUtc : _lastTelemetryUtc;

            if (_actionFeedbackUntilUtc != DateTime.MinValue && now < _actionFeedbackUntilUtc)
            {
                nextText = _actionFeedbackText;
                nextBrush = _palette.Accent;
            }
            else if (_isManualRefreshing)
            {
                nextText = "Updating…";
                nextBrush = _palette.Accent;
            }
            else if (_lastNet != null && !_lastNet.IsConnected)
            {
                nextText = "Offline · Retry";
                nextBrush = _palette.DotWarn;
            }
            else if (_settings.Modules.ShowWeather && _lastWeather != null && (!_lastWeather.Available || _lastWeather.IsStale))
            {
                nextText = _lastWeather.IsRateLimited
                    ? "Rate limited · Retry"
                    : (_lastWeather.IsStale ? "Weather cached · Retry" : "Tehran offline · Retry");
                nextBrush = _palette.DotWarn;
            }
            else if (now < _justUpdatedUntilUtc)
            {
                nextText = "Updated just now";
                nextBrush = _palette.DotGood;
            }
            else if (stamp == DateTime.MinValue)
            {
                nextText = "Updating…";
                nextBrush = _palette.TextMuted;
            }
            else
            {
                int secs = Math.Max(0, (int)(now - stamp).TotalSeconds);
                if (secs < 5)
                {
                    nextText = "Updated just now";
                }
                else if (secs < 60)
                {
                    nextText = string.Format("Updated {0}s ago", secs);
                }
                else
                {
                    nextText = string.Format("Updated {0}m ago", Math.Max(1, secs / 60));
                }
                nextBrush = _palette.TextMuted;
            }

            if (!string.Equals(_lastFreshnessStr, nextText, StringComparison.Ordinal))
            {
                _lastFreshnessStr = nextText;
                FreshnessText.Text = nextText;
            }
            FreshnessText.Foreground = nextBrush;
        }

        private static void PulseSectionOpacity(UIElement element)
        {
            if (element == null || element.Visibility != Visibility.Visible)
            {
                return;
            }
            DoubleAnimation pulse = new DoubleAnimation
            {
                From = 0.62,
                To = 1.0,
                Duration = TimeSpan.FromMilliseconds(260),
                EasingFunction = SharedEaseOut
            };
            element.BeginAnimation(UIElement.OpacityProperty, pulse);
        }

        private void MediaCard_MouseEnter(object sender, MouseEventArgs e)
        {
            StartTitleMarqueeIfNeeded();
        }

        private void MediaCard_MouseLeave(object sender, MouseEventArgs e)
        {
            StopTitleMarquee();
        }

        private void StartTitleMarqueeIfNeeded()
        {
            double clipW = MediaTitleClip.ActualWidth;
            if (clipW <= 10 || string.IsNullOrEmpty(MediaTitleText.Text))
            {
                return;
            }
            MediaTitleText.TextTrimming = TextTrimming.None;
            MediaTitleText.Measure(new Size(double.PositiveInfinity, 24));
            double txtW = MediaTitleText.DesiredSize.Width;
            if (txtW <= clipW + 2)
            {
                MediaTitleText.TextTrimming = TextTrimming.CharacterEllipsis;
                return;
            }
            double overflow = txtW - clipW + 6;
            double secs = Math.Max(1.6, overflow / 34.0);
            DoubleAnimation anim = new DoubleAnimation
            {
                From = 0,
                To = -overflow,
                Duration = TimeSpan.FromSeconds(secs),
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever
            };
            MediaTitleMarquee.BeginAnimation(TranslateTransform.XProperty, anim);
        }

        private void StopTitleMarquee()
        {
            MediaTitleMarquee.BeginAnimation(TranslateTransform.XProperty, null);
            MediaTitleMarquee.X = 0;
            MediaTitleText.TextTrimming = TextTrimming.CharacterEllipsis;
        }

        private void MediaSeekBarHost_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (_lastMedia == null || !_lastMedia.HasTimeline || !_lastMedia.CanSeek)
            {
                return;
            }
            _isSeekingMedia = true;
            MediaSeekBarHost.CaptureMouse();
            PreviewSeekFromPoint(e.GetPosition(MediaSeekBarHost).X);
            e.Handled = true;
        }

        private void MediaSeekBarHost_MouseMove(object sender, MouseEventArgs e)
        {
            if (_isSeekingMedia && e.LeftButton == MouseButtonState.Pressed)
            {
                PreviewSeekFromPoint(e.GetPosition(MediaSeekBarHost).X);
            }
        }

        private async void MediaSeekBarHost_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!_isSeekingMedia)
            {
                return;
            }
            _isSeekingMedia = false;
            MediaSeekBarHost.ReleaseMouseCapture();

            TimeSpan target = ComputeTargetSeek(e.GetPosition(MediaSeekBarHost).X);
            await _mediaService.SeekToPositionAsync(target);
            await Task.Delay(120);
            await RefreshMediaAsync();
            e.Handled = true;
        }

        private void PreviewSeekFromPoint(double x)
        {
            double w = MediaSeekBarHost.ActualWidth;
            if (w <= 1 || _lastMedia == null || !_lastMedia.HasTimeline) return;
            double ratio = Math.Max(0.0, Math.Min(1.0, x / w));
            MediaSeekFill.Width = w * ratio;
            TimeSpan total = _lastMedia.EndTime - _lastMedia.StartTime;
            TimeSpan elapsed = TimeSpan.FromSeconds(total.TotalSeconds * ratio);
            MediaElapsedText.Text = FormatDuration(elapsed);
            MediaRemainingText.Text = "-" + FormatDuration(total - elapsed);
        }

        private TimeSpan ComputeTargetSeek(double x)
        {
            if (_lastMedia == null || !_lastMedia.HasTimeline) return TimeSpan.Zero;
            double w = Math.Max(1.0, MediaSeekBarHost.ActualWidth);
            double ratio = Math.Max(0.0, Math.Min(1.0, x / w));
            TimeSpan total = _lastMedia.EndTime - _lastMedia.StartTime;
            return _lastMedia.StartTime + TimeSpan.FromSeconds(total.TotalSeconds * ratio);
        }

        private void VolumeBarHost_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _isDraggingVolume = true;
            VolumeBarHost.CaptureMouse();
            ApplyVolumeFromPoint(e.GetPosition(VolumeBarHost).X);
            e.Handled = true;
        }

        private void VolumeBarHost_MouseMove(object sender, MouseEventArgs e)
        {
            if (_isDraggingVolume && e.LeftButton == MouseButtonState.Pressed)
            {
                ApplyVolumeFromPoint(e.GetPosition(VolumeBarHost).X);
            }
        }

        private void VolumeBarHost_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!_isDraggingVolume) return;
            _isDraggingVolume = false;
            VolumeBarHost.ReleaseMouseCapture();
            ApplyVolumeFromPoint(e.GetPosition(VolumeBarHost).X);
            e.Handled = true;
        }

        private void ApplyVolumeFromPoint(double x)
        {
            double w = Math.Max(1.0, VolumeBarHost.Width);
            double pct = Math.Max(0.0, Math.Min(100.0, (x / w) * 100.0));
            if (_audioService.SetMasterVolumePercent(pct))
            {
                _lastAudio = _audioService.GetStatus();
                RenderAudioControls();
                ShowTransientActionFeedback(string.Format("Volume {0:F0}%", pct));
            }
        }

        private void AddKeyValueRow(Panel host, string leftText, string rightText)
        {
            Grid row = new Grid { Margin = new Thickness(0, 1.5, 0, 1.5) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock left = new TextBlock
            {
                Text = leftText,
                FontSize = 11.5,
                Foreground = _palette.TextSecondary,
                TextTrimming = TextTrimming.CharacterEllipsis,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 8, 0)
            };
            TextBlock right = new TextBlock
            {
                Text = rightText,
                FontSize = 11.5,
                Foreground = _palette.TextPrimary,
                HorizontalAlignment = HorizontalAlignment.Right,
                TextAlignment = TextAlignment.Right
            };
            System.Windows.Documents.Typography.SetNumeralAlignment(right, FontNumeralAlignment.Tabular);
            Grid.SetColumn(left, 0);
            Grid.SetColumn(right, 1);
            row.Children.Add(left);
            row.Children.Add(right);
            host.Children.Add(row);
        }

        private void AddStatusRow(Panel host, string leftText, string rightText, Brush dotBrush)
        {
            Grid row = new Grid { Margin = new Thickness(0, 1.5, 0, 1.5) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            StackPanel leftGroup = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            Ellipse dot = new Ellipse
            {
                Width = 5.5,
                Height = 5.5,
                Fill = dotBrush,
                Margin = new Thickness(0, 1, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            TextBlock left = new TextBlock
            {
                Text = leftText,
                FontSize = 11.5,
                Foreground = _palette.TextPrimary
            };
            leftGroup.Children.Add(dot);
            leftGroup.Children.Add(left);

            TextBlock right = new TextBlock
            {
                Text = rightText,
                FontSize = 11,
                Foreground = _palette.TextSecondary,
                HorizontalAlignment = HorizontalAlignment.Right,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            System.Windows.Documents.Typography.SetNumeralAlignment(right, FontNumeralAlignment.Tabular);
            Grid.SetColumn(leftGroup, 0);
            Grid.SetColumn(right, 1);

            row.Children.Add(leftGroup);
            row.Children.Add(right);
            host.Children.Add(row);
        }

        private void AddMutedLine(Panel host, string text)
        {
            host.Children.Add(new TextBlock
            {
                Text = text,
                FontSize = 11,
                Foreground = _palette.TextMuted,
                Margin = new Thickness(0, 1, 0, 1)
            });
        }

        private double FormatTemp(double c)
        {
            return _settings.UseFahrenheit ? (c * 9.0 / 5.0) + 32.0 : c;
        }

        private string TempUnit()
        {
            return _settings.UseFahrenheit ? "F" : "C";
        }

        private static string FormatUptime(TimeSpan u)
        {
            if (u.TotalDays >= 1.0)
            {
                return string.Format("{0}d {1}h", (int)u.TotalDays, u.Hours);
            }
            if (u.TotalHours >= 1.0)
            {
                return string.Format("{0}h {1}m", u.Hours, u.Minutes);
            }
            return string.Format("{0}m", Math.Max(1, u.Minutes));
        }

        private static string FormatBytes(long bytes)
        {
            double mb = bytes / (1024.0 * 1024.0);
            if (mb >= 1024.0)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:F1} GB", mb / 1024.0);
            }
            return string.Format(CultureInfo.InvariantCulture, "{0:F0} MB", mb);
        }

        private static string FormatShortRate(double bytesPerSec)
        {
            if (bytesPerSec >= 1024 * 1024)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:F1}M", bytesPerSec / (1024.0 * 1024.0));
            }
            if (bytesPerSec >= 1024)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:F0}K", bytesPerSec / 1024.0);
            }
            return string.Format(CultureInfo.InvariantCulture, "{0:F0}B", bytesPerSec);
        }

        private static string ShortenGpuName(string name)
        {
            string cleaned = name.Replace("NVIDIA GeForce ", "").Replace(" Laptop GPU", "").Replace("AMD Radeon ", "");
            return cleaned.Length > 18 ? cleaned.Substring(0, 18) : cleaned;
        }

        private void CardBorder_MouseEnter(object sender, MouseEventArgs e)
        {
            AnimateOpacity(ActionBarPanel, 1.0, 150);
        }

        private void CardBorder_MouseLeave(object sender, MouseEventArgs e)
        {
            AnimateOpacity(ActionBarPanel, 0.46, 220);
        }

        private static void AnimateOpacity(UIElement el, double to, int ms)
        {
            DoubleAnimation anim = new DoubleAnimation
            {
                To = to,
                Duration = TimeSpan.FromMilliseconds(ms),
                EasingFunction = SharedEaseOut
            };
            el.BeginAnimation(UIElement.OpacityProperty, anim);
        }

        private async void UnifiedRefreshButton_Click(object sender, RoutedEventArgs e)
        {
            await ForceRefreshAllAsync();
        }

        private void BonfireButton_Click(object sender, RoutedEventArgs e)
        {
            _settings.BonfireKindled = !_settings.BonfireKindled;
            _settingsService.SaveSettings(_settings);
            ApplyBonfireVisual();

            if (_settings.BonfireKindled)
            {
                _bonfireWhisperText = "Bonfire lit.";
                _bonfireWhisperUntilUtc = DateTime.UtcNow.AddSeconds(4.0);
                DoubleAnimation pulse = new DoubleAnimation
                {
                    From = 0.35,
                    To = 0.95,
                    Duration = TimeSpan.FromMilliseconds(450),
                    EasingFunction = SharedEaseOut
                };
                BonfireEmberPath.BeginAnimation(UIElement.OpacityProperty, pulse);
            }
            else
            {
                _bonfireWhisperText = "Ashes rest quietly.";
                _bonfireWhisperUntilUtc = DateTime.UtcNow.AddSeconds(3.0);
            }
            RenderPersonality();
        }

        private void QaTerminalBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo { FileName = "wt.exe", UseShellExecute = true });
                ShowTransientActionFeedback("Opened Terminal");
            }
            catch
            {
                try
                {
                    Process.Start(new ProcessStartInfo { FileName = "powershell.exe", UseShellExecute = true });
                    ShowTransientActionFeedback("Opened PowerShell");
                }
                catch
                {
                }
            }
        }

        private void QaTaskMgrBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo { FileName = "taskmgr.exe", UseShellExecute = true });
                ShowTransientActionFeedback("Opened Task Manager");
            }
            catch
            {
            }
        }

        private void QaDownloadsBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string dl = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
                Process.Start(new ProcessStartInfo { FileName = dl, UseShellExecute = true });
                ShowTransientActionFeedback("Opened Downloads");
            }
            catch
            {
            }
        }

        private void QaMuteBtn_Click(object sender, RoutedEventArgs e)
        {
            bool nextMuted;
            if (_audioService.ToggleMute(out nextMuted))
            {
                _lastAudio = _audioService.GetStatus();
                RenderAudioControls();
                ShowTransientActionFeedback(nextMuted ? "Audio muted" : "Audio unmuted");
            }
        }

        private void QaLockBtn_Click(object sender, RoutedEventArgs e)
        {
            ShowTransientActionFeedback("Double-click lock icon to lock PC");
        }

        private void QaLockBtn_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            NativeMethods.LockWorkStation();
        }

        private void CardBorder_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (IsInteractiveDescendant(e.OriginalSource as DependencyObject))
            {
                return;
            }

            if (e.ClickCount == 2)
            {
                _dragCandidateActive = false;
                _isDragging = false;
                ToggleExpanded();
                e.Handled = true;
                return;
            }

            if (e.ButtonState == MouseButtonState.Pressed)
            {
                _dragDownWindowPos = e.GetPosition(this);
                NativeMethods.GetCursorPos(out _dragDownCursorPx);
                _dragCandidateActive = true;
            }
        }

        private void CardBorder_MouseMove(object sender, MouseEventArgs e)
        {
            if (!_dragCandidateActive && !_isDragging)
            {
                return;
            }

            if (e.LeftButton != MouseButtonState.Pressed)
            {
                FinishDrag(false);
                return;
            }

            NativeMethods.POINT cursorPx;
            if (!NativeMethods.GetCursorPos(out cursorPx))
            {
                return;
            }

            if (!_isDragging)
            {
                double scaleNow = GetMonitorDpiScale(GetCurrentScreen());
                double dx = Math.Abs(cursorPx.X - _dragDownCursorPx.X) / Math.Max(0.5, scaleNow);
                double dy = Math.Abs(cursorPx.Y - _dragDownCursorPx.Y) / Math.Max(0.5, scaleNow);
                double minX = Math.Max(4.0, SystemParameters.MinimumHorizontalDragDistance);
                double minY = Math.Max(4.0, SystemParameters.MinimumVerticalDragDistance);

                if (dx < minX && dy < minY)
                {
                    return;
                }

                _isDragging = true;
                _anchorTrackingActive = false;
                _hasPreExpandPos = false;
                CardBorder.CaptureMouse();
            }

            Forms.Screen cursorScreen = Forms.Screen.FromPoint(new System.Drawing.Point(cursorPx.X, cursorPx.Y));
            double scale = GetMonitorDpiScale(cursorScreen);
            double targetLeft = (cursorPx.X / scale) - _dragDownWindowPos.X;
            double targetTop = (cursorPx.Y / scale) - _dragDownWindowPos.Y;

            // Keep drag reachable across virtual desktop without allowing widget to escape completely
            Rect wa = GetScreenWorkingAreaDips(cursorScreen);
            double w = ActualWidth > 10 ? ActualWidth : (CardBorder.Width + 20) * CardScaleTransform.ScaleX;
            double h = ActualHeight > 10 ? ActualHeight : 180 * CardScaleTransform.ScaleY;
            double minLeft = Math.Min(wa.Left - (w * 0.35), SystemParameters.VirtualScreenLeft + 4);
            double maxLeft = Math.Max(wa.Right - (w * 0.65), SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - w - 4);
            if (targetLeft < minLeft) targetLeft = minLeft;
            if (targetLeft > maxLeft) targetLeft = maxLeft;
            if (targetTop < wa.Top - 16) targetTop = wa.Top - 16;
            if (targetTop > wa.Bottom - 44) targetTop = wa.Bottom - 44;

            Left = targetLeft;
            Top = targetTop;
        }

        private void CardBorder_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            FinishDrag(true);
        }

        private void CardBorder_LostMouseCapture(object sender, MouseEventArgs e)
        {
            if (_isDragging || _dragCandidateActive)
            {
                FinishDrag(false);
            }
        }

        private void FinishDrag(bool allowSave)
        {
            bool wasDragging = _isDragging;
            _dragCandidateActive = false;
            _isDragging = false;

            if (CardBorder.IsMouseCaptured)
            {
                CardBorder.ReleaseMouseCapture();
            }

            if (wasDragging)
            {
                ApplySubtleEdgeSnapAndClamp();
                if (allowSave)
                {
                    SaveCurrentPosition();
                }
                if (_settings.LayerMode == WindowLayerMode.Desktop)
                {
                    ApplyWindowStyles();
                }
            }
        }

        private void ApplySubtleEdgeSnapAndClamp()
        {
            try
            {
                Forms.Screen screen = GetCurrentScreen();
                Rect wa = GetScreenWorkingAreaDips(screen);
                double w = ActualWidth > 10 ? ActualWidth : (CardBorder.Width + 20) * CardScaleTransform.ScaleX;
                double h = ActualHeight > 10 ? ActualHeight : 180 * CardScaleTransform.ScaleY;

                const double margin = 10.0;
                if (Math.Abs(Left - (wa.Left + margin)) <= EdgeSnapDistance)
                {
                    Left = wa.Left + margin;
                }
                else if (Math.Abs((Left + w) - (wa.Right - margin)) <= EdgeSnapDistance)
                {
                    Left = wa.Right - w - margin;
                }

                if (Math.Abs(Top - (wa.Top + margin)) <= EdgeSnapDistance)
                {
                    Top = wa.Top + margin;
                }
                else if (Math.Abs((Top + h) - (wa.Bottom - margin)) <= EdgeSnapDistance)
                {
                    Top = wa.Bottom - h - margin;
                }
            }
            catch
            {
            }

            ClampToVirtualScreen();
        }

        private bool IsInteractiveDescendant(DependencyObject source)
        {
            DependencyObject cur = source;
            while (cur != null && cur != CardBorder)
            {
                if (cur is System.Windows.Controls.Primitives.ButtonBase ||
                    cur is System.Windows.Controls.Primitives.Thumb ||
                    cur is System.Windows.Controls.Primitives.ScrollBar ||
                    cur == MediaSeekBarHost ||
                    cur == VolumeBarHost ||
                    cur == MediaSessionsPanel)
                {
                    return true;
                }
                cur = VisualTreeHelper.GetParent(cur);
            }
            return false;
        }

        private void CardBorder_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            ShowWidgetContextMenu(false);
            e.Handled = true;
        }

        private void ExpandButton_Click(object sender, RoutedEventArgs e)
        {
            ToggleExpanded();
        }

        private void MenuButton_Click(object sender, RoutedEventArgs e)
        {
            ShowWidgetContextMenu(true);
            e.Handled = true;
        }

        private async void MoreProcessesBtn_Click(object sender, RoutedEventArgs e)
        {
            BeginAnchorTransition(true, false);
            _showMoreProcesses = !_showMoreProcesses;
            await SampleFastTelemetryAsync(true);
            UpdateLayout();
            ApplyAnchorAlignment(ActualWidth, ActualHeight);
            _anchorTrackingActive = false;
        }

        private async void MediaPrevBtn_Click(object sender, RoutedEventArgs e)
        {
            await _mediaService.SkipPreviousAsync();
            await Task.Delay(160);
            await RefreshMediaAsync();
        }

        private async void MediaPlayPauseBtn_Click(object sender, RoutedEventArgs e)
        {
            await _mediaService.TogglePlayPauseAsync();
            await Task.Delay(150);
            await RefreshMediaAsync();
        }

        private async void MediaNextBtn_Click(object sender, RoutedEventArgs e)
        {
            await _mediaService.SkipNextAsync();
            await Task.Delay(160);
            await RefreshMediaAsync();
        }

        private async void MediaSeekBackBtn_Click(object sender, RoutedEventArgs e)
        {
            await _mediaService.SeekByDeltaAsync(_lastMedia, TimeSpan.FromSeconds(-10));
            await Task.Delay(120);
            await RefreshMediaAsync();
        }

        private async void MediaSeekFwdBtn_Click(object sender, RoutedEventArgs e)
        {
            await _mediaService.SeekByDeltaAsync(_lastMedia, TimeSpan.FromSeconds(10));
            await Task.Delay(120);
            await RefreshMediaAsync();
        }

        private async void MediaShuffleBtn_Click(object sender, RoutedEventArgs e)
        {
            if (await _mediaService.ToggleShuffleAsync())
            {
                await Task.Delay(120);
                await RefreshMediaAsync();
            }
        }

        private async void MediaRepeatBtn_Click(object sender, RoutedEventArgs e)
        {
            if (await _mediaService.CycleRepeatAsync())
            {
                await Task.Delay(120);
                await RefreshMediaAsync();
            }
        }

        private void ShowWidgetContextMenu(bool anchorToButton)
        {
            PebblePalette palette = _palette ?? ThemeManager.ResolvePalette(_settings.Theme, _settings.Opacity);
            string expandHotkey = FormatExpandHotkeyLabel(_settings.ExpandHotkey);

            WidgetMenuCallbacks callbacks = new WidgetMenuCallbacks
            {
                ToggleExpanded = delegate { ToggleExpanded(); },
                ToggleClickThrough = delegate { ToggleClickThrough(); },
                SetLayerMode = delegate(WindowLayerMode mode) { SetLayerMode(mode); },
                SetTheme = delegate(ThemePreference pref) { SetTheme(pref); },
                RefreshNow = delegate { Task t = ForceRefreshAllAsync(); },
                ResetPosition = delegate { ResetPosition(); },
                OpenSettings = delegate
                {
                    if (SettingsRequested != null) SettingsRequested();
                },
                ExitApp = delegate
                {
                    if (Application.Current != null) Application.Current.Shutdown();
                    else Close();
                }
            };

            ContextMenu menu = WidgetMenuHelper.BuildWidgetMenu(
                _settings,
                palette,
                MenuButton,
                anchorToButton,
                expandHotkey,
                callbacks);
            menu.IsOpen = true;
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
        {
            base.OnRenderSizeChanged(sizeInfo);

            if (_anchorTrackingActive && !_isDragging)
            {
                ApplyAnchorAlignment(sizeInfo.NewSize.Width, sizeInfo.NewSize.Height);
            }
        }

        private void BeginAnchorTransition(bool savePreExpand, bool isModeToggle)
        {
            try
            {
                UpdateLayout();
                double w = ActualWidth > 10 ? ActualWidth : (CardBorder.Width + 20) * CardScaleTransform.ScaleX;
                double h = ActualHeight > 10 ? ActualHeight : 180 * CardScaleTransform.ScaleY;
                Rect cur = new Rect(
                    double.IsNaN(Left) ? 0 : Left,
                    double.IsNaN(Top) ? 0 : Top,
                    w,
                    h);

                Forms.Screen screen = GetCurrentScreen();
                Rect wa = GetScreenWorkingAreaDips(screen);
                _anchorWorkArea = wa;

                if (isModeToggle && !savePreExpand && _hasPreExpandPos)
                {
                    _anchorRight = _preExpandAnchorRight;
                    _anchorBottom = _preExpandAnchorBottom;
                    _anchorRefX = _anchorRight ? _preExpandRight : _preExpandLeft;
                    _anchorRefY = _anchorBottom ? _preExpandBottom : _preExpandTop;
                    _anchorTrackingActive = true;
                    return;
                }

                double distRight = wa.Right - cur.Right;
                double distLeft = cur.Left - wa.Left;
                double expectedDeltaW = Math.Max(0.0, (356 - 288) * CardScaleTransform.ScaleX);

                // Near right edge or expanding rightward would overflow -> pin right edge (expand leftward)
                if (isModeToggle && !_settings.IsExpanded)
                {
                    _anchorRight = (distRight <= distLeft + 24) || (cur.Right + expectedDeltaW > wa.Right - 8);
                }
                else
                {
                    _anchorRight = distRight <= distLeft + 24;
                }

                double distBottom = wa.Bottom - cur.Bottom;
                double distTop = cur.Top - wa.Top;
                // Near bottom edge (less space below than above, or bottom corner placement) -> pin bottom edge (expand upward)
                if (isModeToggle && !_settings.IsExpanded)
                {
                    _anchorBottom = (distBottom < distTop - 20) || (distBottom < 260 && distTop > distBottom);
                }
                else
                {
                    _anchorBottom = distBottom < distTop - 20;
                }

                if (savePreExpand && isModeToggle)
                {
                    _hasPreExpandPos = true;
                    _preExpandLeft = cur.Left;
                    _preExpandTop = cur.Top;
                    _preExpandRight = cur.Right;
                    _preExpandBottom = cur.Bottom;
                    _preExpandAnchorRight = _anchorRight;
                    _preExpandAnchorBottom = _anchorBottom;
                }

                _anchorRefX = _anchorRight ? cur.Right : cur.Left;
                _anchorRefY = _anchorBottom ? cur.Bottom : cur.Top;
                _anchorTrackingActive = true;
            }
            catch
            {
                _anchorTrackingActive = false;
            }
        }

        private void ApplyAnchorAlignment(double newW, double newH)
        {
            if (!_anchorTrackingActive || newW <= 10 || newH <= 10)
            {
                return;
            }

            Rect wa = _anchorWorkArea;
            if (wa.Width <= 10 || wa.Height <= 10)
            {
                wa = GetScreenWorkingAreaDips(GetCurrentScreen());
            }

            if (_settings.IsExpanded && newH > wa.Height - 16)
            {
                double scale = Math.Max(0.85, _settings.WidgetScale);
                double excessUnscaled = (newH - (wa.Height - 16)) / scale;
                double nextMax = Math.Max(120, ExpandedScroll.MaxHeight - excessUnscaled - 2.0);
                if (nextMax < ExpandedScroll.MaxHeight - 0.5)
                {
                    ExpandedScroll.MaxHeight = nextMax;
                    newH = Math.Min(newH, wa.Height - 16);
                }
            }

            double targetLeft = _anchorRight ? (_anchorRefX - newW) : _anchorRefX;
            double targetTop = _anchorBottom ? (_anchorRefY - newH) : _anchorRefY;

            // Collision guard: always remain completely inside monitor working area
            if (targetLeft < wa.Left + 8) targetLeft = wa.Left + 8;
            if (targetLeft + newW > wa.Right - 8) targetLeft = Math.Max(wa.Left + 8, wa.Right - newW - 8);
            if (targetTop < wa.Top + 8) targetTop = wa.Top + 8;
            if (targetTop + newH > wa.Bottom - 8) targetTop = Math.Max(wa.Top + 8, wa.Bottom - newH - 8);

            Left = targetLeft;
            Top = targetTop;
        }

        private void RestoreOrDefaultPosition()
        {
            if (_settings.HasSavedPosition &&
                !double.IsNaN(_settings.Left) && !double.IsInfinity(_settings.Left) &&
                !double.IsNaN(_settings.Top) && !double.IsInfinity(_settings.Top))
            {
                UpdateLayout();
                double w = ActualWidth > 10 ? ActualWidth : (CardBorder.Width + 20) * CardScaleTransform.ScaleX;
                double h = ActualHeight > 10 ? ActualHeight : 180 * CardScaleTransform.ScaleY;
                Rect savedRect = new Rect(_settings.Left, _settings.Top, w, h);

                if (IsRectReachableOnAnyScreen(savedRect))
                {
                    Left = _settings.Left;
                    Top = _settings.Top;
                    ClampToVirtualScreen();
                    return;
                }
            }

            MoveToPrimaryDisplay();
        }

        private bool IsRectReachableOnAnyScreen(Rect windowRect)
        {
            try
            {
                foreach (Forms.Screen screen in Forms.Screen.AllScreens)
                {
                    Rect wa = GetScreenWorkingAreaDips(screen);
                    Rect intersection = Rect.Intersect(windowRect, wa);
                    if (!intersection.IsEmpty && intersection.Width >= 48 && intersection.Height >= 48)
                    {
                        return true;
                    }
                }
            }
            catch
            {
                return true;
            }
            return false;
        }

        private void ClampToVirtualScreen()
        {
            UpdateLayout();
            double w = ActualWidth > 10 ? ActualWidth : (CardBorder.Width + 20) * CardScaleTransform.ScaleX;
            double h = ActualHeight > 10 ? ActualHeight : 180 * CardScaleTransform.ScaleY;

            // Clamp against current monitor working area using per-monitor DPI
            try
            {
                Forms.Screen screen = GetCurrentScreen();
                Rect wa = GetScreenWorkingAreaDips(screen);

                if (Left < wa.Left + 4) Left = wa.Left + 8;
                if (Left + w > wa.Right - 4) Left = Math.Max(wa.Left + 8, wa.Right - w - 8);
                if (Top < wa.Top + 4) Top = wa.Top + 8;
                if (Top + h > wa.Bottom - 4) Top = Math.Max(wa.Top + 8, wa.Bottom - h - 8);
                return;
            }
            catch
            {
            }

            double vLeft = SystemParameters.VirtualScreenLeft;
            double vTop = SystemParameters.VirtualScreenTop;
            double vRight = vLeft + SystemParameters.VirtualScreenWidth;
            double vBottom = vTop + SystemParameters.VirtualScreenHeight;

            if (Left + w < vLeft + 40) Left = vLeft + 10;
            if (Left > vRight - 40) Left = vRight - w - 10;
            if (Top < vTop - 10) Top = vTop + 10;
            if (Top > vBottom - 40) Top = vBottom - h - 10;
        }

        private void SaveCurrentPosition()
        {
            _settings.Left = Left;
            _settings.Top = Top;
            _settings.HasSavedPosition = true;
            _settingsService.SaveSettings(_settings);
        }

        private void SystemEvents_DisplaySettingsChanged(object sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                ClampToVirtualScreen();
                SaveCurrentPosition();
            }));
        }

        private void SystemEvents_UserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (_settings != null && _settings.Theme == ThemePreference.System)
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    ApplyTheme();
                    RenderAllSnapshots();
                }));
            }
        }
    }
}
