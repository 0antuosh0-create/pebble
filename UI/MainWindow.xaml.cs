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
        private readonly CpuMonitorService _cpuMonitorService;
        private readonly DevActivityService _devService;
        private readonly NetworkMonitorService _networkService;
        private readonly WeatherService _weatherService;
        private readonly MediaControlService _mediaService;
        private readonly AudioControlService _audioService;
        private readonly PersonalityService _personalityService;
        private readonly BottleneckAdvisorService _advisorService;
        private readonly AwakeService _awakeService;
        private readonly ClipboardHistoryService _clipboardService;
        private readonly NotesWorkspaceService _notesService;
        private readonly FocusTimerService _focusService;

        private AppSettings _settings;
        private PebblePalette _palette;

        private SystemSnapshot _lastSys;
        private CpuMonitorSnapshot _lastCpuSnap;
        private DevActivitySnapshot _lastDev;
        private NetworkSnapshot _lastNet;
        private WeatherSnapshot _lastWeather;
        private MediaSnapshot _lastMedia;
        private AudioStatus _lastAudio;
        private BottleneckAlert _currentAlert;
        private bool _advisorExpanded;
        private bool _advisorConfirmPending;
        private string _lastAdvisorAlertKey = string.Empty;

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

        private bool _isDraggingVolume;
        private bool _showMoreProcesses;
        private bool _isFastSampling;
        private bool _isWeatherRefreshing;
        private bool _isCpuRefreshing;
        private bool _isMediaRefreshing;
        private bool _isManualRefreshing;
        private bool _tickInFlight;
        private bool _isClosing;

        private bool _manuallyHidden;
        private bool _hiddenByFullscreen;

        private DateTime _lastTelemetryPollUtc = DateTime.MinValue;
        private DateTime _lastMediaPollUtc = DateTime.MinValue;
        private DateTime _lastCpuPollUtc = DateTime.MinValue;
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
        private string _lastCpuRenderKey = string.Empty;
        private readonly Dictionary<string, MediaSessionCardView> _mediaCardViews = new Dictionary<string, MediaSessionCardView>(StringComparer.Ordinal);
        private bool _mediaChangeDebouncePending;
        private bool _timelineDebouncePending;
        private bool _netDnsDebouncePending;
        private string _expandedNetAppKey = string.Empty;
        private bool _suppressNoteUiEvents;
        private bool _inputActivateMode;
        private bool _notePreviewMode;
        private ClipboardFilterKind _clipboardFilter = ClipboardFilterKind.All;
        private readonly HashSet<string> _expandedClipIds = new HashSet<string>(StringComparer.Ordinal);
        private DispatcherTimer _undoDeleteTimer;
        private string _confirmKillPortKey = string.Empty;
        private string _lastPortsRenderKey = string.Empty;
        private string _lastClipboardRenderKey = string.Empty;
        private string _lastNotesListRenderKey = string.Empty;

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
            AppSettings settings)
        {
            InitializeComponent();

            _settingsService = settingsService;
            _settings = settings;

            _systemService = new SystemMonitorService();
            _cpuMonitorService = new CpuMonitorService();
            _devService = new DevActivityService();
            _networkService = new NetworkMonitorService();
            _weatherService = new WeatherService();
            _mediaService = new MediaControlService();
            _audioService = new AudioControlService();
            _personalityService = new PersonalityService();
            _advisorService = new BottleneckAdvisorService();
            _awakeService = new AwakeService();
            _clipboardService = new ClipboardHistoryService(
                _settingsService.AppDataFolder,
                _settings.ClipboardMaxItems,
                _settings.PersistClipboardHistory);
            _notesService = new NotesWorkspaceService(_settingsService.AppDataFolder);
            _focusService = new FocusTimerService();

            _undoDeleteTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
            _undoDeleteTimer.Tick += delegate
            {
                _undoDeleteTimer.Stop();
                NoteUndoDeleteBtn.Visibility = Visibility.Collapsed;
            };

            _mediaService.MediaChanged += delegate
            {
                if (_mediaChangeDebouncePending || _isClosing) return;
                _mediaChangeDebouncePending = true;
                Dispatcher.BeginInvoke(new Action(async delegate
                {
                    await Task.Delay(90);
                    _mediaChangeDebouncePending = false;
                    if (IsVisible && !_isClosing)
                    {
                        await RefreshMediaAsync();
                    }
                }));
            };

            _mediaService.TimelineChanged += delegate
            {
                if (_timelineDebouncePending || _isClosing) return;
                _timelineDebouncePending = true;
                Dispatcher.BeginInvoke(new Action(async delegate
                {
                    await Task.Delay(120);
                    _timelineDebouncePending = false;
                    if (IsVisible && !_isClosing && _lastMedia != null)
                    {
                        _mediaService.RefreshTimelinesInPlace(_lastMedia);
                        UpdateAllMediaTimelines();
                    }
                }));
            };

            _networkService.ReverseDnsUpdated += delegate
            {
                if (_netDnsDebouncePending) return;
                _netDnsDebouncePending = true;
                Dispatcher.BeginInvoke(new Action(async delegate
                {
                    await Task.Delay(250);
                    _netDnsDebouncePending = false;
                    if (IsVisible && _settings.IsExpanded && !_settings.InternetCollapsed && _settings.EnableNetworkInspector)
                    {
                        _lastNetRenderKey = string.Empty;
                        RenderInternet();
                    }
                }));
            };

            _audioService.DevicesChanged += delegate
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    _lastAudio = _audioService.GetStatus();
                    RenderAudioControls();
                }));
            };

            _clipboardService.HistoryChanged += delegate
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    _lastClipboardRenderKey = string.Empty;
                    RenderClipboardHistory();
                }));
            };

            _notesService.NotesChanged += delegate
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    _lastNotesListRenderKey = string.Empty;
                    RenderNotesList();
                    UpdateNoteMetaBar();
                }));
            };

            _notesService.SaveStateChanged += delegate(NoteSaveState st)
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    UpdateNotesSaveStateVisual(st);
                }));
            };

            PreviewKeyDown += MainWindow_PreviewKeyDown;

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
            if (_tickInFlight || _isClosing)
            {
                return;
            }
            _tickInFlight = true;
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
                    if (_schedulerTimer.Interval.TotalSeconds < 2.0)
                    {
                        _schedulerTimer.Interval = TimeSpan.FromSeconds(2);
                    }
                    return;
                }
                if (_schedulerTimer.Interval.TotalSeconds > 1.0)
                {
                    _schedulerTimer.Interval = TimeSpan.FromSeconds(1);
                }

                // 2. Clock + Freshness + Temporary Whispers (cheap string checks)
                UpdateClockDisplay();
                UpdateFreshnessLabel();

                if (_bonfireWhisperUntilUtc != DateTime.MinValue && now >= _bonfireWhisperUntilUtc)
                {
                    _bonfireWhisperUntilUtc = DateTime.MinValue;
                    RenderPersonality();
                }

                // 3. Smooth live media timeline interpolation for active playing sessions
                if (_lastMedia != null && _lastMedia.HasSession && _settings.ShowMediaTimeline)
                {
                    UpdateAllMediaTimelines();
                }

                // 3b. Awake auto-off & Focus timer 1s tick
                if (_awakeService.Tick(now))
                {
                    _settings.AwakeMode = AwakeModePreference.Off;
                    _settingsService.SaveSettings(_settings);
                    RenderAwakeBadge();
                    ShowTransientActionFeedback("Stay Awake ended");
                    if (WidgetStateChanged != null) WidgetStateChanged();
                }
                else if (_awakeService.CurrentMode != AwakeModePreference.Off)
                {
                    AwakeBadgeText.Text = _awakeService.FormatRemainingBadge(now);
                }

                if (_focusService.State == FocusTimerState.Running)
                {
                    bool completed = _focusService.Tick(now);
                    RenderFocusTimer();
                    if (completed)
                    {
                        PulseFocusCompletion();
                        ShowTransientActionFeedback("Focus session complete");
                        if (_settings.PauseMediaOnFocusEnd)
                        {
                            bool paused = await _mediaService.PauseIfPlayingAsync();
                            if (paused)
                            {
                                await Task.Delay(120);
                                await RefreshMediaAsync();
                            }
                        }
                    }
                }

                // 4. Fast System/Dev/Net/Audio telemetry gated by user cadence (1s / 2s / 4s)
                int cadence = Math.Max(1, _settings.TelemetryIntervalSeconds);
                if ((now - _lastTelemetryPollUtc).TotalSeconds >= cadence - 0.15)
                {
                    _lastTelemetryPollUtc = now;
                    await SampleFastTelemetryAsync(false);
                }

                // 5. Backup SMTC sync every 60s (event-driven SessionsChanged/PlaybackInfoChanged/MediaPropertiesChanged handle real-time updates)
                if (_settings.Modules.ShowNowPlaying && (now - _lastMediaPollUtc).TotalSeconds >= 60.0)
                {
                    _lastMediaPollUtc = now;
                    await RefreshMediaAsync();
                }

                // 6. Top CPU Consumers (only when expanded, enabled & uncollapsed)
                int cpuInterval = Math.Max(2, _settings.CpuMonitorIntervalSeconds);
                if (_settings.Modules.ShowCpuMonitor && _settings.IsExpanded && !_settings.CpuMonitorCollapsed &&
                    (now - _lastCpuPollUtc).TotalSeconds >= cpuInterval - 0.15)
                {
                    _lastCpuPollUtc = now;
                    await RefreshCpuMonitorAsync();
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
            catch (Exception ex)
            {
                AppLogger.Warn("Scheduler", ex.Message);
            }
            finally
            {
                _tickInFlight = false;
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
            _clipboardService.AttachListener(hwnd);
        }

        private void AttachInputFocusHandler(TextBox box)
        {
            if (box == null) return;
            box.LostKeyboardFocus += delegate
            {
                if (_inputActivateMode && !IsAnyTextInputFocused())
                {
                    _inputActivateMode = false;
                    ApplyWindowStyles();
                }
            };
        }

        private bool IsAnyTextInputFocused()
        {
            return (ScratchpadBox != null && ScratchpadBox.IsKeyboardFocusWithin) ||
                   (ActiveNoteTitleBox != null && ActiveNoteTitleBox.IsKeyboardFocusWithin) ||
                   (NotesSearchBox != null && NotesSearchBox.IsKeyboardFocusWithin) ||
                   (ClipboardSearchBox != null && ClipboardSearchBox.IsKeyboardFocusWithin);
        }

        private bool IsCursorOverAnyTextInput()
        {
            return IsCursorOverElement(ScratchpadBox) ||
                   IsCursorOverElement(ActiveNoteTitleBox) ||
                   IsCursorOverElement(NotesSearchBox) ||
                   IsCursorOverElement(ClipboardSearchBox);
        }

        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            AttachInputFocusHandler(ScratchpadBox);
            AttachInputFocusHandler(ActiveNoteTitleBox);
            AttachInputFocusHandler(NotesSearchBox);
            AttachInputFocusHandler(ClipboardSearchBox);

            if (_settings.AwakeMode != AwakeModePreference.Off)
            {
                _awakeService.Apply(_settings.AwakeMode, _settings.AwakeDurationMinutes, DateTime.UtcNow);
            }

            ApplySettings(_settings, false);
            UpdateClockDisplay();
            LoadActiveNoteIntoEditor();
            RenderNotesList();
            UpdateNotesSaveStateVisual(_notesService.SaveState);
            RenderClipboardHistory();
            RenderFocusTimer();
            RenderAwakeBadge();

            // Paint system telemetry & media immediately on load before weather/network requests settle
            _lastTelemetryPollUtc = DateTime.UtcNow;
            _lastMediaPollUtc = DateTime.UtcNow;
            _lastWeatherPollUtc = DateTime.UtcNow;
            _lastCpuPollUtc = DateTime.UtcNow;

            _schedulerTimer.Start();

            await _mediaService.InitializeAsync();
            await SampleFastTelemetryAsync(true);
            if (_settings.Modules.ShowCpuMonitor && _settings.IsExpanded)
            {
                // Prime baseline immediately so the first timed tick displays real CPU deltas
                await RefreshCpuMonitorAsync();
            }
            await RefreshMediaAsync();
            await ForceRefreshInternalAsync(false);
        }

        private void MainWindow_Closed(object sender, EventArgs e)
        {
            _isClosing = true;
            _schedulerTimer.Stop();
            _undoDeleteTimer.Stop();
            _awakeService.ResetOnExit();
            _clipboardService.Dispose();
            _notesService.Dispose();
            _networkService.Dispose();
            _audioService.Dispose();
            _mediaService.Dispose();
            _systemService.Dispose();

            PreviewKeyDown -= MainWindow_PreviewKeyDown;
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
            else if (msg == NativeMethods.WM_CLIPBOARDUPDATE)
            {
                Dispatcher.BeginInvoke(new Action(async delegate
                {
                    await _clipboardService.OnClipboardUpdateAsync();
                }));
                handled = true;
            }
            else if (msg == NativeMethods.WM_MOUSEACTIVATE)
            {
                if (IsCursorOverAnyTextInput())
                {
                    _inputActivateMode = true;
                    ApplyWindowStyles();
                    handled = true;
                    return (IntPtr)1; // MA_ACTIVATE only while interacting with text inputs
                }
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

        public async void ApplySettings(AppSettings updatedSettings, bool refreshExternal)
        {
            bool hotkeyChanged = _settings.ShowHideHotkey != updatedSettings.ShowHideHotkey ||
                                 _settings.ExpandHotkey != updatedSettings.ExpandHotkey ||
                                 _settings.EnableMediaHotkey != updatedSettings.EnableMediaHotkey;
            _settings = updatedSettings;

            _clipboardService.Configure(_settings.ClipboardMaxItems, _settings.PersistClipboardHistory);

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
            if (!_settings.EnableBottleneckAdvisor)
            {
                _advisorService.ResetWindows();
                _currentAlert = null;
            }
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
            _mediaCardViews.Clear();
            MultiSessionCardsPanel.Children.Clear();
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
                    RefreshCpuMonitorAsync());

                _lastTelemetryPollUtc = DateTime.UtcNow;
                _lastWeatherPollUtc = DateTime.UtcNow;
                _lastMediaPollUtc = DateTime.UtcNow;
                _lastCpuPollUtc = DateTime.UtcNow;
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
            exStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_LAYERED;
            if (_inputActivateMode)
            {
                exStyle &= ~NativeMethods.WS_EX_NOACTIVATE;
            }
            else
            {
                exStyle |= NativeMethods.WS_EX_NOACTIVATE;
            }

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
            ShadowOuter.Background = _palette.ShadowBrush;

            TimeText.Foreground = _palette.TextPrimary;
            DateText.Foreground = _palette.TextSecondary;
            DateSepText.Foreground = _palette.TextMuted;
            JalaliHeaderDateText.Foreground = _palette.TextSecondary;
            ClickThroughBadge.Foreground = _palette.Accent;

            ExpandButton.Tag = _palette.HoverBrush;
            MenuButton.Tag = _palette.HoverBrush;
            MoreProcessesBtn.Tag = _palette.HoverBrush;
            CompactPlayPauseBtn.Tag = _palette.HoverBrush;
            MediaMuteBtn.Tag = _palette.HoverBrush;
            UnifiedRefreshButton.Tag = _palette.HoverBrush;
            BonfireButton.Tag = _palette.HoverBrush;
            CalendarToggleBtn.Tag = _palette.HoverBrush;
            CpuMonitorToggleBtn.Tag = _palette.HoverBrush;
            CpuMonitorRefreshBtn.Tag = _palette.HoverBrush;
            ClipboardToggleBtn.Tag = _palette.HoverBrush;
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
            CpuMonitorChevronPath.Stroke = _palette.TextMuted;
            CpuRefreshIconPath.Fill = _palette.TextMuted;
            ClipboardChevronPath.Stroke = _palette.TextMuted;
            InternetChevronPath.Stroke = _palette.TextMuted;
            FreshnessText.Foreground = _palette.TextMuted;

            WeatherPillBorder.Background = _palette.PillBg;
            ForecastPillBorder.Background = _palette.PillBg;
            CalendarSurfaceBorder.Background = _palette.PillBg;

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
            AdvisorToggleBtn.Tag = _palette.HoverBrush;
            AdvisorPillText.Foreground = _palette.TextPrimary;
            AdvisorSuggestionText.Foreground = _palette.TextSecondary;
            AdvisorChevronPath.Stroke = _palette.TextMuted;
            AdvisorCopyCmdBtn.Background = _palette.PillBg;
            AdvisorCopyCmdBtn.BorderBrush = _palette.BorderBrush;
            AdvisorCopyCmdBtn.Foreground = _palette.TextPrimary;
            AdvisorSnoozeBtn.Background = _palette.PillBg;
            AdvisorSnoozeBtn.BorderBrush = _palette.BorderBrush;
            AdvisorSnoozeBtn.Foreground = _palette.TextSecondary;
            AdvisorIgnoreBtn.Background = _palette.PillBg;
            AdvisorIgnoreBtn.BorderBrush = _palette.BorderBrush;
            AdvisorIgnoreBtn.Foreground = _palette.TextSecondary;
            AdvisorConfirmPrompt.Foreground = _palette.DotAlert;
            AdvisorConfirmYesBtn.Background = _palette.DotAlert;
            AdvisorConfirmYesBtn.BorderBrush = _palette.DotAlert;
            AdvisorConfirmYesBtn.Foreground = CreateFrozenBrush(255, 255, 255);
            AdvisorConfirmNoBtn.Background = _palette.PillBg;
            AdvisorConfirmNoBtn.BorderBrush = _palette.BorderBrush;
            AdvisorConfirmNoBtn.Foreground = _palette.TextSecondary;
            ApplyAdvisorTone();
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
            DivCpuMonitor.Fill = _palette.DividerBrush;
            DivClipboard.Fill = _palette.DividerBrush;
            DivInternet.Fill = _palette.DividerBrush;

            HdrWeather.Foreground = _palette.TextMuted;
            HdrMedia.Foreground = _palette.TextMuted;
            MediaNoteIcon.Fill = _palette.Accent;
            MediaSessionCountText.Foreground = _palette.TextMuted;
            NothingPlayingText.Foreground = _palette.TextMuted;
            VolumeTrack.Background = _palette.TrackBrush;
            VolumeFill.Background = _palette.Accent;
            MediaMuteIcon.Stroke = _palette.TextSecondary;

            HdrCalendar.Foreground = _palette.TextMuted;
            CalendarSummaryText.Foreground = _palette.TextSecondary;
            HdrSystem.Foreground = _palette.TextMuted;
            SystemLoadStateText.Foreground = _palette.TextMuted;
            HdrProcesses.Foreground = _palette.TextMuted;
            HdrDev.Foreground = _palette.TextMuted;
            HdrCpuMonitor.Foreground = _palette.TextMuted;
            CpuMonitorSummaryText.Foreground = _palette.TextSecondary;
            CpuMonitorFootnoteText.Foreground = _palette.TextMuted;
            HdrInternet.Foreground = _palette.TextMuted;

            CalMonthTitle.Foreground = _palette.TextPrimary;
            CalGregorianSubText.Foreground = _palette.TextMuted;

            WeatherConditionText.Foreground = _palette.TextSecondary;
            WeatherMetaText.Foreground = _palette.TextPrimary;
            UptimeText.Foreground = _palette.TextMuted;
            MoreProcessesText.Foreground = _palette.Accent;
            DevCountBadge.Foreground = _palette.TextMuted;
            InternetStatusText.Foreground = _palette.TextSecondary;

            CompactFocusBadgePill.Background = _palette.PillBg;
            CompactFocusBadge.Foreground = _palette.Accent;
            AwakeBadgeBtn.Tag = _palette.HoverBrush;
            AwakeIconPath.Stroke = _palette.DotWarn;
            AwakeBadgeText.Foreground = _palette.DotWarn;

            AudioDeviceBtn.Background = _palette.PillBg;
            AudioDeviceBtn.BorderBrush = _palette.BorderBrush;
            AudioDeviceNameText.Foreground = _palette.TextPrimary;
            AudioDeviceChevronPath.Stroke = _palette.TextMuted;

            HdrDevPorts.Foreground = _palette.TextMuted;
            DevPortsSummaryText.Foreground = _palette.TextSecondary;
            DevPortsChevronPath.Stroke = _palette.TextMuted;

            DivFocusTimer.Fill = _palette.DividerBrush;
            HdrFocusTimer.Foreground = _palette.TextMuted;
            FocusSummaryText.Foreground = _palette.TextSecondary;
            FocusChevronPath.Stroke = _palette.TextMuted;
            FocusTimerBody.Background = _palette.PillBg;
            FocusTimerBody.BorderBrush = _palette.DividerBrush;
            FocusCountdownText.Foreground = _palette.TextPrimary;

            DivScratchpad.Fill = _palette.DividerBrush;
            HdrScratchpad.Foreground = _palette.TextMuted;
            ScratchpadSummaryText.Foreground = _palette.TextSecondary;
            ScratchpadChevronPath.Stroke = _palette.TextMuted;
            ActiveNoteBorder.Background = _palette.PillBg;
            ActiveNoteBorder.BorderBrush = _palette.DividerBrush;
            ActiveNoteTitleBox.Foreground = _palette.TextPrimary;
            ActiveNoteTitleBox.CaretBrush = _palette.Accent;
            ScratchpadBox.Background = _palette.InputBg;
            ScratchpadBox.BorderBrush = _palette.InputBorder;
            ScratchpadBox.Foreground = _palette.TextPrimary;
            ScratchpadBox.CaretBrush = _palette.Accent;
            ScratchpadBox.Tag = _palette.CardHoverBorder;
            NotesSearchBox.Background = _palette.InputBg;
            NotesSearchBox.BorderBrush = _palette.InputBorder;
            NotesSearchBox.Foreground = _palette.TextPrimary;
            NotesSearchBox.CaretBrush = _palette.Accent;
            NotesSearchBox.Tag = _palette.CardHoverBorder;
            NotesSearchPlaceholder.Foreground = _palette.TextMuted;
            NoteTimestampsText.Foreground = _palette.TextMuted;
            NoteFormatHintText.Foreground = _palette.TextMuted;
            NoteModeToggleBtn.Tag = _palette.HoverBrush;
            NoteModeToggleText.Foreground = _palette.Accent;
            NotePinBtn.Tag = _palette.HoverBrush;
            NotePinText.Foreground = _palette.TextSecondary;
            NoteCopyAllBtn.Tag = _palette.HoverBrush;
            NoteCopyAllText.Foreground = _palette.TextSecondary;
            NoteDeleteBtn.Tag = _palette.HoverBrush;
            NoteDeleteText.Foreground = _palette.DotAlert;
            NoteNewBtn.Background = _palette.AccentTint;
            NoteNewBtn.BorderBrush = _palette.Accent;
            NoteNewBtn.Foreground = _palette.Accent;
            NoteUndoDeleteBtn.Background = _palette.WarnTint;
            NoteUndoDeleteBtn.BorderBrush = _palette.DotWarn;
            NoteUndoDeleteBtn.Foreground = _palette.DotWarn;

            HdrClipboard.Foreground = _palette.TextMuted;
            ClipboardSummaryText.Foreground = _palette.TextSecondary;
            ClipboardSearchBox.Background = _palette.InputBg;
            ClipboardSearchBox.BorderBrush = _palette.InputBorder;
            ClipboardSearchBox.Foreground = _palette.TextPrimary;
            ClipboardSearchBox.CaretBrush = _palette.Accent;
            ClipboardSearchBox.Tag = _palette.CardHoverBorder;
            ClipboardSearchPlaceholder.Foreground = _palette.TextMuted;
            ClipboardClearText.Foreground = _palette.Accent;
            ClipboardClearBtn.Tag = _palette.HoverBrush;

            ApplyBonfireVisual();
            RenderFocusTimer();
            UpdateClipboardFilterStyles();
            _lastClipboardRenderKey = string.Empty;
            RenderClipboardHistory();
            _lastNotesListRenderKey = string.Empty;
            RenderNotesList();
            UpdateNotesSaveStateVisual(_notesService.SaveState);
            UpdateNoteMetaBar();
            if (_notePreviewMode)
            {
                RenderActiveNotePreview();
            }
            RenderAwakeBadge();

            _lastSystemRenderKey = string.Empty;
            _lastProcRenderKey = string.Empty;
            _lastDevRenderKey = string.Empty;
            _lastPortsRenderKey = string.Empty;
            _lastNetRenderKey = string.Empty;
            _lastCpuRenderKey = string.Empty;
            RenderMedia();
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
            double targetWidth = _settings.IsExpanded ? 372 : 288;
            bool allowAnim = animate && SystemParameters.ClientAreaAnimation;
            if (allowAnim)
            {
                bool collapsingToPreExpand = !_settings.IsExpanded && _hasPreExpandPos;
                DoubleAnimation widthAnim = new DoubleAnimation
                {
                    To = targetWidth,
                    Duration = TimeSpan.FromMilliseconds(160),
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
                WhisperText.MaxWidth = 326;
                AdvisorPillText.MaxWidth = 290;
                AdvisorSuggestionText.MaxWidth = 320;
                ExpandedScroll.MaxHeight = ComputeMaxExpandedHeight();
                ExpandedScroll.Visibility = Visibility.Visible;
                CompactFooterRow.Visibility = Visibility.Collapsed;
                CompactMediaRow.Visibility = Visibility.Collapsed;
                ExpandChevronPath.Data = ChevronUpGeom;
                if (allowAnim)
                {
                    DoubleAnimation fadeIn = new DoubleAnimation
                    {
                        From = 0.0,
                        To = 1.0,
                        Duration = TimeSpan.FromMilliseconds(160),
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
                AdvisorPillText.MaxWidth = 206;
                AdvisorSuggestionText.MaxWidth = 236;
                ExpandedScroll.Visibility = Visibility.Collapsed;
                CompactFooterRow.Visibility = Visibility.Visible;
                ExpandChevronPath.Data = ChevronDownGeom;
            }
        }

        private void ApplyCollapsibleStates()
        {
            CalendarBody.Visibility = _settings.CalendarCollapsed ? Visibility.Collapsed : Visibility.Visible;
            CalendarChevronPath.Data = _settings.CalendarCollapsed ? ChevronDownGeom : ChevronUpGeom;

            DevPortsList.Visibility = _settings.DevPortsCollapsed ? Visibility.Collapsed : Visibility.Visible;
            DevPortsChevronPath.Data = _settings.DevPortsCollapsed ? ChevronDownGeom : ChevronUpGeom;

            FocusTimerBody.Visibility = _settings.FocusTimerCollapsed ? Visibility.Collapsed : Visibility.Visible;
            FocusChevronPath.Data = _settings.FocusTimerCollapsed ? ChevronDownGeom : ChevronUpGeom;

            ClipboardBody.Visibility = _settings.ClipboardCollapsed ? Visibility.Collapsed : Visibility.Visible;
            ClipboardChevronPath.Data = _settings.ClipboardCollapsed ? ChevronDownGeom : ChevronUpGeom;

            ScratchpadBody.Visibility = _settings.ScratchpadCollapsed ? Visibility.Collapsed : Visibility.Visible;
            ScratchpadChevronPath.Data = _settings.ScratchpadCollapsed ? ChevronDownGeom : ChevronUpGeom;

            CpuMonitorBody.Visibility = _settings.CpuMonitorCollapsed ? Visibility.Collapsed : Visibility.Visible;
            CpuMonitorChevronPath.Data = _settings.CpuMonitorCollapsed ? ChevronDownGeom : ChevronUpGeom;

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
            DevPortsSection.Visibility = (_settings.IsExpanded && m.ShowDevActivity && _settings.EnableDevPorts) ? Visibility.Visible : Visibility.Collapsed;
            FocusTimerSection.Visibility = _settings.EnableFocusTimer ? Visibility.Visible : Visibility.Collapsed;
            ClipboardSection.Visibility = _settings.EnableClipboardManager ? Visibility.Visible : Visibility.Collapsed;
            ScratchpadSection.Visibility = _settings.EnableScratchpad ? Visibility.Visible : Visibility.Collapsed;
            CpuMonitorSection.Visibility = m.ShowCpuMonitor ? Visibility.Visible : Visibility.Collapsed;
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
                bool inspectConnections = expanded && !_settings.InternetCollapsed && _settings.EnableNetworkInspector;
                bool inspectDevPorts = expanded && _settings.Modules.ShowDevActivity && _settings.EnableDevPorts && !_settings.DevPortsCollapsed;
                Task<SystemSnapshot> sysTask = _systemService.SampleAsync(procCount, _settings.ShowAllDisks, expanded, _settings.EnableBottleneckAdvisor, forceRefresh);
                Task<DevActivitySnapshot> devTask = _devService.SampleAsync(expanded, inspectDevPorts, forceRefresh);
                Task<NetworkSnapshot> netTask = _networkService.SampleAsync(_settings.ShowPublicIp, inspectConnections, _settings.EnableReverseDnsLookup, forceRefresh);

                await Task.WhenAll(sysTask, devTask, netTask);

                _lastSys = sysTask.Result;
                _lastDev = devTask.Result;
                _lastNet = netTask.Result;
                _lastAudio = _audioService.GetStatus();
                _lastTelemetryUtc = DateTime.UtcNow;

                _currentAlert = _advisorService.Evaluate(_lastSys, _settings, _lastTelemetryUtc);

                RenderSystem();
                RenderProcesses();
                RenderDev();
                RenderInternet();
                RenderAudioControls();
                RenderPersonality();
                RenderAdvisorBanner(true);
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

        private async Task RefreshCpuMonitorAsync()
        {
            if (!_settings.Modules.ShowCpuMonitor || _isCpuRefreshing)
            {
                return;
            }
            _isCpuRefreshing = true;
            try
            {
                _lastCpuSnap = await _cpuMonitorService.SampleAsync(_settings.CpuMonitorCount);
                RenderCpuMonitor();
                UpdateFreshnessLabel();
            }
            catch (Exception ex)
            {
                AppLogger.Warn("CpuMonitor", ex.Message);
            }
            finally
            {
                _isCpuRefreshing = false;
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
            RenderCpuMonitor();
            RenderPersonality();
            RenderJalaliCalendar();
            RenderAdvisorBanner(false);
            RenderDevPorts();
            RenderFocusTimer();
            RenderClipboardHistory();
            RenderNotesList();
            RenderAwakeBadge();
        }

        private MediaSessionCardCallbacks BuildMediaCardCallbacks()
        {
            return new MediaSessionCardCallbacks
            {
                OnSelectPrimary = delegate(string key)
                {
                    _mediaService.SelectPrimarySession(key);
                },
                OnTogglePlayPause = delegate(string key)
                {
                    HandleSessionActionAsync(key, delegate { return _mediaService.TogglePlayPauseSessionAsync(key); }, "Playback unavailable");
                },
                OnSkipPrevious = delegate(string key)
                {
                    HandleSessionActionAsync(key, delegate { return _mediaService.SkipPreviousSessionAsync(key); }, "Previous unavailable");
                },
                OnSkipNext = delegate(string key)
                {
                    HandleSessionActionAsync(key, delegate { return _mediaService.SkipNextSessionAsync(key); }, "Next unavailable");
                },
                OnSeek = delegate(string key, TimeSpan pos)
                {
                    HandleSessionActionAsync(key, delegate { return _mediaService.SeekSessionAsync(key, pos); }, "Seek unavailable");
                }
            };
        }

        private async void HandleSessionActionAsync(string sessionKey, Func<Task<bool>> action, string failMessage)
        {
            bool ok = false;
            try
            {
                ok = await action();
            }
            catch
            {
                ok = false;
            }
            if (!ok)
            {
                ShowTransientActionFeedback(failMessage);
            }
            await Task.Delay(120);
            if (!_isClosing)
            {
                await RefreshMediaAsync();
            }
        }

        private void RenderMedia()
        {
            if (!_settings.Modules.ShowNowPlaying)
            {
                CompactMediaRow.Visibility = Visibility.Collapsed;
                NowPlayingSection.Visibility = Visibility.Collapsed;
                return;
            }

            List<MediaSessionCardItem> cards = (_lastMedia != null && _lastMedia.ActiveSessionCards != null)
                ? _lastMedia.ActiveSessionCards
                : new List<MediaSessionCardItem>();

            if (cards.Count == 0)
            {
                CompactMediaRow.Visibility = Visibility.Collapsed;
                if (_settings.IsExpanded)
                {
                    NowPlayingSection.Visibility = _settings.HideMediaWhenIdle ? Visibility.Collapsed : Visibility.Visible;
                    NothingPlayingText.Visibility = Visibility.Visible;
                    MultiSessionScroll.Visibility = Visibility.Collapsed;
                    MediaSessionCountText.Text = string.Empty;
                    if (_mediaCardViews.Count > 0)
                    {
                        _mediaCardViews.Clear();
                        MultiSessionCardsPanel.Children.Clear();
                    }
                }
                return;
            }

            if (!_settings.IsExpanded)
            {
                string summary = string.IsNullOrEmpty(_lastMedia.Artist)
                    ? _lastMedia.Title
                    : string.Format("{0} · {1}", _lastMedia.Title, _lastMedia.Artist);
                CompactMediaRow.Visibility = _settings.ShowMediaInCompact ? Visibility.Visible : Visibility.Collapsed;
                CompactMediaText.Text = summary;
                CompactMediaState.Text = cards.Count > 1
                    ? string.Format("{0} · {1}", _lastMedia.IsPlaying ? "Playing" : "Paused", cards.Count)
                    : (_lastMedia.IsPlaying ? "Playing" : "Paused");
                CompactPlayPauseIcon.Data = _lastMedia.IsPlaying ? PauseIconGeom : PlayIconGeom;
                UpdateAllMediaTimelines();
                return;
            }

            NowPlayingSection.Visibility = Visibility.Visible;
            CompactMediaRow.Visibility = Visibility.Collapsed;
            NothingPlayingText.Visibility = Visibility.Collapsed;
            MultiSessionScroll.Visibility = Visibility.Visible;

            int playingCount = 0;
            for (int i = 0; i < cards.Count; i++)
            {
                if (cards[i].IsPlaying) playingCount++;
            }
            if (cards.Count == 1)
            {
                MediaSessionCountText.Text = playingCount > 0 ? "1 playing" : "1 session";
            }
            else
            {
                MediaSessionCountText.Text = playingCount > 0
                    ? string.Format("{0} active · {1} playing", cards.Count, playingCount)
                    : string.Format("{0} sessions", cards.Count);
            }

            // Reconcile stable per-SessionKey card views in place (no flickering rebuilds!)
            HashSet<string> liveKeys = new HashSet<string>(StringComparer.Ordinal);
            MediaSessionCardCallbacks callbacks = null;

            for (int i = 0; i < cards.Count; i++)
            {
                MediaSessionCardItem c = cards[i];
                liveKeys.Add(c.SessionKey);

                MediaSessionCardView view;
                if (!_mediaCardViews.TryGetValue(c.SessionKey, out view))
                {
                    if (callbacks == null) callbacks = BuildMediaCardCallbacks();
                    view = new MediaSessionCardView(c.SessionKey, callbacks);
                    _mediaCardViews[c.SessionKey] = view;
                }

                bool isPrimary = string.Equals(c.SessionKey, _lastMedia.PrimarySessionKey, StringComparison.Ordinal);
                view.Update(c, _palette, isPrimary, _settings.ShowMediaControls, _settings.ShowMediaTimeline, _settings.ShowAlbumArt);
            }

            // Remove views whose sessions disappeared
            List<string> staleKeys = new List<string>();
            foreach (KeyValuePair<string, MediaSessionCardView> kv in _mediaCardViews)
            {
                if (!liveKeys.Contains(kv.Key))
                {
                    staleKeys.Add(kv.Key);
                }
            }
            for (int i = 0; i < staleKeys.Count; i++)
            {
                MediaSessionCardView dead = _mediaCardViews[staleKeys[i]];
                MultiSessionCardsPanel.Children.Remove(dead.Root);
                _mediaCardViews.Remove(staleKeys[i]);
            }

            // Ensure visual order matches sorted cards without unnecessary churn
            for (int i = 0; i < cards.Count; i++)
            {
                UIElement desired = _mediaCardViews[cards[i].SessionKey].Root;
                if (i >= MultiSessionCardsPanel.Children.Count || MultiSessionCardsPanel.Children[i] != desired)
                {
                    if (MultiSessionCardsPanel.Children.Contains(desired))
                    {
                        MultiSessionCardsPanel.Children.Remove(desired);
                    }
                    MultiSessionCardsPanel.Children.Insert(i, desired);
                }
            }
        }

        private void UpdateAllMediaTimelines()
        {
            if (_lastMedia == null || !_lastMedia.HasSession || !_settings.ShowMediaTimeline)
            {
                CompactMediaProgGrid.Visibility = Visibility.Collapsed;
                return;
            }

            if (!_settings.IsExpanded)
            {
                if (!_lastMedia.HasTimeline)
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
                CompactMediaProgGrid.Visibility = Visibility.Visible;
                CompactMediaProgScale.ScaleX = Math.Max(0.0, Math.Min(1.0, elapsed.TotalSeconds / total.TotalSeconds));
                return;
            }

            foreach (KeyValuePair<string, MediaSessionCardView> kv in _mediaCardViews)
            {
                kv.Value.UpdateTimeline(_settings.ShowMediaTimeline);
            }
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

            if (_settings.ShowAudioDeviceSwitcher && _settings.ShowMasterVolumeInMedia && _lastAudio.Available)
            {
                AudioDeviceRow.Visibility = Visibility.Visible;
                AudioDeviceNameText.Text = string.IsNullOrEmpty(_lastAudio.ActiveDeviceName) ? "Default Output" : _lastAudio.ActiveDeviceName;
            }
            else
            {
                AudioDeviceRow.Visibility = Visibility.Collapsed;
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

        private async void CpuMonitorToggleBtn_Click(object sender, RoutedEventArgs e)
        {
            BeginAnchorTransition(true, false);
            _settings.CpuMonitorCollapsed = !_settings.CpuMonitorCollapsed;
            _settingsService.SaveSettings(_settings);
            ApplyCollapsibleStates();
            if (!_settings.CpuMonitorCollapsed)
            {
                _lastCpuRenderKey = string.Empty;
                RenderCpuMonitor();
                await RefreshCpuMonitorAsync();
            }
            UpdateLayout();
            ApplyAnchorAlignment(ActualWidth, ActualHeight);
            _anchorTrackingActive = false;
        }

        private async void CpuMonitorRefreshBtn_Click(object sender, RoutedEventArgs e)
        {
            await RefreshCpuMonitorAsync();
            ShowTransientActionFeedback("CPU list refreshed");
        }

        private async void InternetToggleBtn_Click(object sender, RoutedEventArgs e)
        {
            BeginAnchorTransition(true, false);
            _settings.InternetCollapsed = !_settings.InternetCollapsed;
            _settingsService.SaveSettings(_settings);
            ApplyCollapsibleStates();
            if (!_settings.InternetCollapsed)
            {
                _lastNetRenderKey = string.Empty;
                RenderInternet();
                if (_settings.EnableNetworkInspector && (_lastNet == null || _lastNet.ActiveApps == null || _lastNet.ActiveApps.Count == 0))
                {
                    await SampleFastTelemetryAsync(true);
                }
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
            keySb.Append('|').Append(_settings.ShowThermals).Append('|').Append(_settings.UseFahrenheit);
            if (_settings.ShowThermals && _lastSys.ThermalSensors != null)
            {
                foreach (ThermalSensorItem s in _lastSys.ThermalSensors)
                {
                    keySb.Append('|').Append(s.ZoneKey).AppendFormat(CultureInfo.InvariantCulture, ":{0:F0}", FormatTemp(s.Celsius));
                }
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

            if (_settings.ShowThermals && _lastSys.ThermalSensors != null && _lastSys.ThermalSensors.Count > 0)
            {
                TextBlock thermalHdr = new TextBlock
                {
                    Text = "THERMALS",
                    FontSize = 9.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = _palette.TextMuted,
                    Margin = new Thickness(0, 6, 0, 2)
                };
                SystemDetailList.Children.Add(thermalHdr);

                foreach (ThermalSensorItem sensor in _lastSys.ThermalSensors)
                {
                    Brush dotBrush = sensor.Celsius >= 82.0
                        ? _palette.DotAlert
                        : (sensor.Celsius >= 65.0 ? _palette.DotWarn : _palette.DotGood);
                    string tempStr = string.Format(CultureInfo.InvariantCulture, "{0:F0}°{1}", FormatTemp(sensor.Celsius), TempUnit());
                    AddStatusRow(SystemDetailList, sensor.Label, tempStr, dotBrush);
                }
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
            PointCollection pts = line.Points;
            if (pts == null || pts.IsFrozen)
            {
                pts = new PointCollection();
                line.Points = pts;
            }
            pts.Clear();
            if (samples == null || samples.Length < 2)
            {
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

            RenderDevPorts();
        }

        public void SetDevPortsForTesting(List<ListeningPortItem> ports)
        {
            if (_lastDev == null) _lastDev = new DevActivitySnapshot();
            _lastDev.ListeningPorts = ports ?? new List<ListeningPortItem>();
            _lastPortsRenderKey = string.Empty;
            RenderDevPorts();
        }

        private void RenderDevPorts()
        {
            if (!_settings.IsExpanded || !_settings.Modules.ShowDevActivity || !_settings.EnableDevPorts || _palette == null)
            {
                return;
            }

            List<ListeningPortItem> ports = (_lastDev != null && _lastDev.ListeningPorts != null)
                ? _lastDev.ListeningPorts
                : new List<ListeningPortItem>();

            DevPortsSummaryText.Text = ports.Count > 0 ? string.Format("{0} open", ports.Count) : "none";
            if (_settings.DevPortsCollapsed)
            {
                return;
            }

            StringBuilder sb = new StringBuilder();
            sb.Append(_palette.IsDark).Append('|').Append(_confirmKillPortKey).Append('|').Append(ports.Count);
            for (int i = 0; i < ports.Count; i++)
            {
                sb.Append(';').Append(ports[i].Port).Append(':').Append(ports[i].Pid);
            }
            string key = sb.ToString();
            if (string.Equals(_lastPortsRenderKey, key, StringComparison.Ordinal))
            {
                return;
            }
            _lastPortsRenderKey = key;

            DevPortsList.Children.Clear();
            if (ports.Count == 0)
            {
                AddMutedLine(DevPortsList, "No active user listening ports");
                return;
            }

            for (int i = 0; i < ports.Count; i++)
            {
                ListeningPortItem item = ports[i];
                string itemKey = item.Port + "|" + item.Pid;
                bool confirmingKill = string.Equals(_confirmKillPortKey, itemKey, StringComparison.Ordinal);

                DockPanel row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };

                StackPanel actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                if (confirmingKill)
                {
                    Button yesBtn = CreateSmallInspectorButton("Kill?");
                    yesBtn.Foreground = _palette.DotAlert;
                    yesBtn.BorderBrush = _palette.DotAlert;
                    ListeningPortItem captured = item;
                    yesBtn.Click += async delegate
                    {
                        _confirmKillPortKey = string.Empty;
                        AdvisorActionResult res = DevActivityService.KillPortProcess(captured, true);
                        ShowTransientActionFeedback(res.Message);
                        _lastPortsRenderKey = string.Empty;
                        if (res.Success) await SampleFastTelemetryAsync(true);
                        else RenderDevPorts();
                    };

                    Button noBtn = CreateSmallInspectorButton("No");
                    noBtn.Margin = new Thickness(4, 0, 0, 0);
                    noBtn.Click += delegate
                    {
                        _confirmKillPortKey = string.Empty;
                        RenderDevPorts();
                    };
                    actions.Children.Add(yesBtn);
                    actions.Children.Add(noBtn);
                }
                else
                {
                    Button openBtn = CreateSmallInspectorButton("Open");
                    int portCaptured = item.Port;
                    openBtn.ToolTip = "Open http://localhost:" + portCaptured;
                    openBtn.Click += delegate
                    {
                        try
                        {
                            Process.Start(new ProcessStartInfo("http://localhost:" + portCaptured) { UseShellExecute = true });
                        }
                        catch
                        {
                        }
                    };
                    actions.Children.Add(openBtn);

                    if (!item.IsProtectedSystem && item.Pid > 4)
                    {
                        Button killBtn = CreateSmallInspectorButton("×");
                        killBtn.Margin = new Thickness(4, 0, 0, 0);
                        killBtn.ToolTip = "Stop process " + item.DisplayName + " (PID " + item.Pid + ")";
                        string kCaptured = itemKey;
                        killBtn.Click += delegate
                        {
                            _confirmKillPortKey = kCaptured;
                            RenderDevPorts();
                        };
                        actions.Children.Add(killBtn);
                    }
                }
                DockPanel.SetDock(actions, Dock.Right);
                row.Children.Add(actions);

                StackPanel left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                left.Children.Add(new Ellipse
                {
                    Width = 5,
                    Height = 5,
                    Margin = new Thickness(0, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Fill = item.IsCommonDevPort ? _palette.Accent : _palette.TextMuted
                });
                left.Children.Add(new TextBlock
                {
                    Text = ":" + item.Port,
                    FontSize = 11,
                    FontWeight = item.IsCommonDevPort ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = item.IsCommonDevPort ? _palette.Accent : _palette.TextPrimary,
                    Margin = new Thickness(0, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
                left.Children.Add(new TextBlock
                {
                    Text = string.Format("{0} ({1})", item.DisplayName, item.Pid),
                    FontSize = 10.5,
                    Foreground = _palette.TextSecondary,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxWidth = 148,
                    VerticalAlignment = VerticalAlignment.Center
                });
                row.Children.Add(left);

                DevPortsList.Children.Add(row);
            }
        }

        public void SetNetworkSnapshotForTesting(NetworkSnapshot snap, string expandedKey)
        {
            _lastNet = snap;
            _expandedNetAppKey = expandedKey ?? string.Empty;
            _lastNetRenderKey = string.Empty;
            RenderInternet();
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

            string inspectorSig = BuildNetworkInspectorKey(_lastNet);
            string renderKey = string.Format("{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}|{8}|{9}",
                _palette != null && _palette.IsDark,
                _lastNet.IsConnected, _lastNet.ConnectionName, _lastNet.PingMs, rateStr,
                _lastNet.DownHistoryKb != null ? _lastNet.DownHistoryKb.Length : 0,
                _settings.ShowPublicIp ? _lastNet.PublicIp : "",
                _settings.EnableNetworkInspector,
                _expandedNetAppKey,
                inspectorSig);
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

            if (_settings.EnableNetworkInspector)
            {
                RenderNetworkInspectorSection(_lastNet);
            }
        }

        private static string BuildNetworkInspectorKey(NetworkSnapshot net)
        {
            if (net == null || net.ActiveApps == null || net.ActiveApps.Count == 0)
            {
                return "empty:" + (net != null ? net.TotalActiveSockets : 0);
            }
            StringBuilder sb = new StringBuilder();
            sb.Append(net.TotalActiveSockets);
            for (int i = 0; i < net.ActiveApps.Count; i++)
            {
                NetworkAppUsage a = net.ActiveApps[i];
                sb.Append(';').Append(a.ProcessKey).Append(':').Append(a.EstablishedCount).Append('/').Append(a.TotalConnectionCount);
                if (a.Endpoints != null)
                {
                    for (int j = 0; j < a.Endpoints.Count; j++)
                    {
                        if (!string.IsNullOrEmpty(a.Endpoints[j].ResolvedHostname))
                        {
                            sb.Append('[').Append(a.Endpoints[j].ResolvedHostname).Append(']');
                        }
                    }
                }
            }
            return sb.ToString();
        }

        private void RenderNetworkInspectorSection(NetworkSnapshot net)
        {
            List<NetworkAppUsage> apps = net.ActiveApps ?? new List<NetworkAppUsage>();

            DockPanel hdr = new DockPanel { Margin = new Thickness(0, 7, 0, 3) };
            TextBlock leftLbl = new TextBlock
            {
                Text = "ACTIVE CONNECTIONS",
                FontSize = 9.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = _palette.TextMuted,
                VerticalAlignment = VerticalAlignment.Center
            };
            TextBlock rightCount = new TextBlock
            {
                Text = apps.Count == 0
                    ? "0 active"
                    : string.Format("{0} apps · {1} sockets", apps.Count, net.TotalActiveSockets),
                FontSize = 9.5,
                Foreground = _palette.TextMuted,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            DockPanel.SetDock(rightCount, Dock.Right);
            hdr.Children.Add(rightCount);
            hdr.Children.Add(leftLbl);
            InternetList.Children.Add(hdr);

            if (apps.Count == 0)
            {
                InternetList.Children.Add(new TextBlock
                {
                    Text = "No active remote connections.",
                    FontSize = 10.5,
                    Foreground = _palette.TextMuted,
                    Margin = new Thickness(0, 2, 0, 2)
                });
                return;
            }

            for (int i = 0; i < apps.Count; i++)
            {
                NetworkAppUsage app = apps[i];
                bool isExpanded = string.Equals(_expandedNetAppKey, app.ProcessKey, StringComparison.OrdinalIgnoreCase);

                StackPanel rowStack = new StackPanel();
                Border rowHeader = BuildNetworkAppRowHeader(app, isExpanded);
                rowStack.Children.Add(rowHeader);

                if (isExpanded)
                {
                    rowStack.Children.Add(BuildNetworkAppDetailsCard(app));
                }

                InternetList.Children.Add(rowStack);
            }
        }

        private Border BuildNetworkAppRowHeader(NetworkAppUsage app, bool isExpanded)
        {
            Border rowBorder = new Border
            {
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(6, 4, 6, 4),
                Margin = new Thickness(0, 1, 0, 1),
                Background = isExpanded ? _palette.HoverBrush : Brushes.Transparent,
                Cursor = Cursors.Hand,
                ToolTip = string.IsNullOrEmpty(app.ExecutablePath) ? app.Description : app.ExecutablePath
            };

            rowBorder.MouseEnter += delegate
            {
                if (!isExpanded) rowBorder.Background = _palette.HoverBrush;
            };
            rowBorder.MouseLeave += delegate
            {
                if (!isExpanded) rowBorder.Background = Brushes.Transparent;
            };

            string keyCaptured = app.ProcessKey;
            rowBorder.MouseLeftButtonUp += delegate
            {
                BeginAnchorTransition(true, false);
                _expandedNetAppKey = string.Equals(_expandedNetAppKey, keyCaptured, StringComparison.OrdinalIgnoreCase)
                    ? string.Empty
                    : keyCaptured;
                _lastNetRenderKey = string.Empty;
                RenderInternet();
                UpdateLayout();
                ApplyAnchorAlignment(ActualWidth, ActualHeight);
                _anchorTrackingActive = false;
            };

            StackPanel inner = new StackPanel();
            DockPanel topLine = new DockPanel();

            StackPanel rightBadge = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0)
            };
            string countStr = app.EstablishedCount > 0
                ? (app.TotalConnectionCount > app.EstablishedCount
                    ? string.Format("{0} est · {1}", app.EstablishedCount, app.TotalConnectionCount)
                    : string.Format("{0} est", app.EstablishedCount))
                : string.Format("{0} sock", app.TotalConnectionCount);
            rightBadge.Children.Add(new TextBlock
            {
                Text = countStr,
                FontSize = 10,
                Foreground = _palette.TextSecondary,
                VerticalAlignment = VerticalAlignment.Center
            });
            System.Windows.Shapes.Path chev = new System.Windows.Shapes.Path
            {
                Width = 7,
                Height = 7,
                Margin = new Thickness(5, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Stretch = Stretch.Uniform,
                Stroke = _palette.TextMuted,
                StrokeThickness = 1.6,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Data = isExpanded ? ChevronUpGeom : ChevronDownGeom
            };
            rightBadge.Children.Add(chev);
            DockPanel.SetDock(rightBadge, Dock.Right);
            topLine.Children.Add(rightBadge);

            StackPanel leftTitle = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            leftTitle.Children.Add(new Ellipse
            {
                Width = 5,
                Height = 5,
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Fill = app.HasRecentActivity ? _palette.DotGood : _palette.TextMuted
            });
            leftTitle.Children.Add(new TextBlock
            {
                Text = app.DisplayName,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = _palette.TextPrimary,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 175
            });
            topLine.Children.Add(leftTitle);
            inner.Children.Add(topLine);

            if (!string.IsNullOrEmpty(app.Description) &&
                !string.Equals(app.Description, app.DisplayName, StringComparison.OrdinalIgnoreCase))
            {
                inner.Children.Add(new TextBlock
                {
                    Text = app.Description,
                    FontSize = 9.5,
                    Foreground = _palette.TextMuted,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(11, 1, 0, 0)
                });
            }

            rowBorder.Child = inner;
            return rowBorder;
        }

        private Border BuildNetworkAppDetailsCard(NetworkAppUsage app)
        {
            Border card = new Border
            {
                Background = _palette.PillBg,
                BorderBrush = _palette.DividerBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(4, 2, 0, 4)
            };

            StackPanel body = new StackPanel();

            // 1. Identity + PID
            string idText = !string.IsNullOrEmpty(app.CompanyName)
                ? string.Format("{0} · PID {1}", app.CompanyName, app.PrimaryPid)
                : string.Format("PID {0}", app.PrimaryPid);
            if (app.Pids != null && app.Pids.Length > 1)
            {
                idText = idText + string.Format(" (+{0})", app.Pids.Length - 1);
            }
            body.Children.Add(new TextBlock
            {
                Text = idText,
                FontSize = 9.8,
                Foreground = _palette.TextSecondary,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 0, 3)
            });

            // 2. Local Executable Path + Open Folder action
            DockPanel pathRow = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
            bool canOpenFolder = !app.PathAccessDenied && !string.IsNullOrEmpty(app.ExecutablePath);
            if (canOpenFolder)
            {
                Button openBtn = CreateSmallInspectorButton("Open Folder");
                string pathCaptured = app.ExecutablePath;
                openBtn.Click += delegate
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + pathCaptured + "\"") { UseShellExecute = true });
                    }
                    catch (Exception ex)
                    {
                        ShowTransientActionFeedback(ex.Message);
                    }
                };
                DockPanel.SetDock(openBtn, Dock.Right);
                pathRow.Children.Add(openBtn);
            }

            string pathDisplay = canOpenFolder
                ? app.ExecutablePath
                : "Protected system process (path unavailable)";
            pathRow.Children.Add(new TextBlock
            {
                Text = pathDisplay,
                FontSize = 9.5,
                Foreground = _palette.TextMuted,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0),
                ToolTip = pathDisplay
            });
            body.Children.Add(pathRow);

            // 3. Remote Destinations
            List<NetworkEndpointEntry> eps = app.Endpoints ?? new List<NetworkEndpointEntry>();
            for (int i = 0; i < eps.Count; i++)
            {
                NetworkEndpointEntry ep = eps[i];
                DockPanel epRow = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };

                string rightMeta = string.Empty;
                if (ep.RemotePort > 0)
                {
                    rightMeta = string.IsNullOrEmpty(ep.PortServiceLabel)
                        ? string.Format(":{0} · {1}", ep.RemotePort, ep.Protocol)
                        : string.Format(":{0} {1}", ep.RemotePort, ep.PortServiceLabel);
                }
                else
                {
                    rightMeta = string.Format(":{0} {1}", ep.LocalPort, ep.Protocol);
                }

                TextBlock epRight = new TextBlock
                {
                    Text = rightMeta,
                    FontSize = 9.8,
                    Foreground = _palette.TextSecondary,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(6, 0, 0, 0)
                };
                DockPanel.SetDock(epRight, Dock.Right);
                epRow.Children.Add(epRight);

                string hostDisplay;
                if (string.Equals(ep.RemoteAddress, "*", StringComparison.Ordinal))
                {
                    hostDisplay = "Any remote (" + ep.TcpState + ")";
                }
                else if (!string.IsNullOrEmpty(ep.ResolvedHostname))
                {
                    hostDisplay = ep.ResolvedHostname;
                }
                else
                {
                    hostDisplay = ep.RemoteAddress;
                }

                epRow.Children.Add(new TextBlock
                {
                    Text = hostDisplay,
                    FontSize = 10,
                    Foreground = _palette.TextPrimary,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    ToolTip = string.IsNullOrEmpty(ep.ResolvedHostname)
                        ? string.Format("{0}:{1} ({2})", ep.RemoteAddress, ep.RemotePort, ep.TcpState)
                        : string.Format("{0} ({1}:{2}) · {3}", ep.ResolvedHostname, ep.RemoteAddress, ep.RemotePort, ep.TcpState)
                });
                body.Children.Add(epRow);
            }

            // 4. Copy Info diagnostic button
            StackPanel footer = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 5, 0, 0) };
            Button copyBtn = CreateSmallInspectorButton("Copy Info");
            NetworkAppUsage appCaptured = app;
            copyBtn.Click += delegate
            {
                try
                {
                    StringBuilder info = new StringBuilder();
                    info.AppendLine(string.Format("{0} ({1})", appCaptured.DisplayName, appCaptured.Description));
                    info.AppendLine(string.Format("PID: {0} | Path: {1}", appCaptured.PrimaryPid, string.IsNullOrEmpty(appCaptured.ExecutablePath) ? "Protected/Unavailable" : appCaptured.ExecutablePath));
                    if (appCaptured.Endpoints != null)
                    {
                        for (int k = 0; k < appCaptured.Endpoints.Count; k++)
                        {
                            NetworkEndpointEntry ep = appCaptured.Endpoints[k];
                            string hostPart = !string.IsNullOrEmpty(ep.ResolvedHostname) ? (ep.ResolvedHostname + " [" + ep.RemoteAddress + "]") : ep.RemoteAddress;
                            info.AppendLine(string.Format("  {0} {1}:{2} ({3}) {4}", ep.Protocol, hostPart, ep.RemotePort > 0 ? ep.RemotePort : ep.LocalPort, ep.TcpState, ep.PortServiceLabel));
                        }
                    }
                    Clipboard.SetText(info.ToString().TrimEnd());
                    ShowTransientActionFeedback("Copied connection info");
                }
                catch
                {
                }
            };
            footer.Children.Add(copyBtn);
            body.Children.Add(footer);

            card.Child = body;
            return card;
        }

        private Button CreateSmallInspectorButton(string label)
        {
            Style st = (Style)TryFindResource("AdvisorChipBtn");
            Button btn = new Button
            {
                Content = label,
                FontSize = 9.8,
                Padding = new Thickness(7, 2, 7, 2),
                Background = _palette.SurfaceBrush,
                BorderBrush = _palette.BorderBrush,
                Foreground = _palette.TextPrimary,
                Cursor = Cursors.Hand
            };
            if (st != null) btn.Style = st;
            return btn;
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
                HeaderCityText.Text = string.IsNullOrEmpty(_lastWeather.ErrorMessage) ? "Bandar Abbas · Offline" : ("Bandar Abbas · " + _lastWeather.ErrorMessage);
                HeaderWeatherIcon.Content = WeatherIconHelper.BuildIcon(3, true, _palette.IsDark, 22);
                RenderAqiBadge();
                WeatherConditionText.Text = "Weather unavailable";
                WeatherConditionText.Foreground = _palette.DotAlert;
                WeatherMetaText.Text = _lastWeather.ErrorMessage == "Rate limited"
                    ? "Open-Meteo rate limit — retrying shortly"
                    : "Bandar Abbas weather offline";
                ForecastGrid.Children.Clear();
                ForecastPillBorder.Visibility = Visibility.Collapsed;
                return;
            }

            double currentT = FormatTemp(_lastWeather.TemperatureCelsius);
            HeaderTempText.Text = string.Format("{0:F0}°", currentT);
            HeaderCityText.Text = _lastWeather.IsStale ? "Bandar Abbas · cached" : "Bandar Abbas";
            HeaderWeatherIcon.Content = WeatherIconHelper.BuildIcon(_lastWeather.WeatherCode, _lastWeather.IsDay, _palette.IsDark, 22);
            RenderAqiBadge();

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

        private void RenderCpuMonitor()
        {
            if (!_settings.IsExpanded || _palette == null)
            {
                return;
            }

            if (_lastCpuSnap == null)
            {
                CpuMonitorSummaryText.Text = "Sampling…";
                if (!string.Equals(_lastCpuRenderKey, "pending", StringComparison.Ordinal))
                {
                    _lastCpuRenderKey = "pending";
                    CpuMonitorList.Children.Clear();
                    AddMutedLine(CpuMonitorList, "Initializing CPU baseline…");
                    CpuMonitorFootnoteText.Text = string.Format("Total-system normalized · {0} logical cores", Environment.ProcessorCount);
                }
                return;
            }

            if (!string.IsNullOrEmpty(_lastCpuSnap.ErrorMessage))
            {
                CpuMonitorSummaryText.Text = "Error";
                if (!string.Equals(_lastCpuRenderKey, "err:" + _lastCpuSnap.ErrorMessage, StringComparison.Ordinal))
                {
                    _lastCpuRenderKey = "err:" + _lastCpuSnap.ErrorMessage;
                    CpuMonitorList.Children.Clear();
                    AddMutedLine(CpuMonitorList, _lastCpuSnap.ErrorMessage);
                    CpuMonitorFootnoteText.Text = string.Empty;
                }
                return;
            }

            if (_lastCpuSnap.IsInitializing)
            {
                CpuMonitorSummaryText.Text = "Warming…";
                if (!string.Equals(_lastCpuRenderKey, "init", StringComparison.Ordinal))
                {
                    _lastCpuRenderKey = "init";
                    CpuMonitorList.Children.Clear();
                    AddMutedLine(CpuMonitorList, "Measuring first CPU delta…");
                    CpuMonitorFootnoteText.Text = string.Format("Total-system % (0–100%) · {0} cores", _lastCpuSnap.LogicalCoreCount);
                }
                return;
            }

            if (_lastCpuSnap.Processes.Count == 0)
            {
                CpuMonitorSummaryText.Text = "Idle";
                if (!string.Equals(_lastCpuRenderKey, "empty", StringComparison.Ordinal))
                {
                    _lastCpuRenderKey = "empty";
                    CpuMonitorList.Children.Clear();
                    AddMutedLine(CpuMonitorList, "No active process samples available");
                    CpuMonitorFootnoteText.Text = string.Empty;
                }
                return;
            }

            CpuProcessItem top = _lastCpuSnap.Processes[0];
            CpuMonitorSummaryText.Text = string.Format(CultureInfo.InvariantCulture, "{0} {1:F1}%", top.DisplayName, top.CpuPercent);

            if (_settings.CpuMonitorCollapsed)
            {
                return;
            }

            StringBuilder keySb = new StringBuilder();
            keySb.Append(_palette.IsDark).Append('|').Append(_lastCpuSnap.Processes.Count);
            for (int i = 0; i < _lastCpuSnap.Processes.Count; i++)
            {
                CpuProcessItem p = _lastCpuSnap.Processes[i];
                keySb.Append('|').Append(p.Pid).Append(':').Append((int)Math.Round(p.CpuPercent * 10)).Append(':').Append(p.MemoryBytes / (1024 * 1024));
            }
            string renderKey = keySb.ToString();
            if (string.Equals(_lastCpuRenderKey, renderKey, StringComparison.Ordinal))
            {
                return;
            }
            _lastCpuRenderKey = renderKey;

            CpuMonitorList.Children.Clear();
            double barScaleMax = Math.Max(20.0, Math.Min(100.0, top.CpuPercent * 1.15));

            for (int i = 0; i < _lastCpuSnap.Processes.Count; i++)
            {
                CpuProcessItem p = _lastCpuSnap.Processes[i];
                Brush barColor = p.CpuPercent >= 40.0
                    ? _palette.DotAlert
                    : (p.CpuPercent >= 15.0 ? _palette.DotWarn : _palette.Accent);

                StackPanel itemPanel = new StackPanel { Margin = new Thickness(0, 2.5, 0, 2.5) };

                Grid row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });

                StackPanel nameStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                nameStack.Children.Add(new TextBlock
                {
                    Text = p.DisplayName,
                    FontSize = 10.6,
                    FontWeight = FontWeights.Medium,
                    Foreground = _palette.TextPrimary,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxWidth = 148
                });
                TextBlock pidTb = new TextBlock
                {
                    Text = string.Format(" #{0}", p.Pid),
                    FontSize = 9.2,
                    Foreground = _palette.TextMuted,
                    VerticalAlignment = VerticalAlignment.Center
                };
                System.Windows.Documents.Typography.SetNumeralAlignment(pidTb, FontNumeralAlignment.Tabular);
                nameStack.Children.Add(pidTb);
                Grid.SetColumn(nameStack, 0);
                row.Children.Add(nameStack);

                TextBlock ramTb = new TextBlock
                {
                    Text = FormatBytes(p.MemoryBytes),
                    FontSize = 9.8,
                    Foreground = _palette.TextMuted,
                    Margin = new Thickness(6, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                System.Windows.Documents.Typography.SetNumeralAlignment(ramTb, FontNumeralAlignment.Tabular);
                Grid.SetColumn(ramTb, 1);
                row.Children.Add(ramTb);

                TextBlock cpuTb = new TextBlock
                {
                    Text = string.Format(CultureInfo.InvariantCulture, "{0:F1}%", p.CpuPercent),
                    FontSize = 10.4,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = p.CpuPercent >= 15.0 ? barColor : _palette.TextPrimary,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center
                };
                System.Windows.Documents.Typography.SetNumeralAlignment(cpuTb, FontNumeralAlignment.Tabular);
                Grid.SetColumn(cpuTb, 2);
                row.Children.Add(cpuTb);

                itemPanel.Children.Add(row);

                Grid barTrack = new Grid { Height = 3.0, Margin = new Thickness(0, 2.5, 0, 0) };
                barTrack.Children.Add(new Border
                {
                    Background = _palette.TrackBrush,
                    CornerRadius = new CornerRadius(1.4)
                });
                double ratio = Math.Max(0.0, Math.Min(1.0, p.CpuPercent / barScaleMax));
                barTrack.Children.Add(new Border
                {
                    Background = barColor,
                    CornerRadius = new CornerRadius(1.4),
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    RenderTransformOrigin = new Point(0, 0.5),
                    RenderTransform = new ScaleTransform(ratio, 1.0)
                });
                itemPanel.Children.Add(barTrack);

                itemPanel.ToolTip = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0} ({1}.exe)\nPID: {2}\nCPU: {3:F2}% of total system ({4} logical cores)\nRAM (Working Set): {5}",
                    p.DisplayName,
                    p.RawProcessName,
                    p.Pid,
                    p.CpuPercent,
                    _lastCpuSnap.LogicalCoreCount,
                    FormatBytes(p.MemoryBytes));

                CpuMonitorList.Children.Add(itemPanel);
            }

            CpuMonitorFootnoteText.Text = string.Format(
                CultureInfo.InvariantCulture,
                "Total-system % · {0} cores · {1} procs · Δ{2:F1}s",
                _lastCpuSnap.LogicalCoreCount,
                _lastCpuSnap.TotalProcessCount,
                _lastCpuSnap.SampleElapsedMs / 1000.0);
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
                if (SystemParameters.ClientAreaAnimation)
                {
                    DoubleAnimation anim = new DoubleAnimation
                    {
                        To = target,
                        Duration = TimeSpan.FromMilliseconds(220),
                        EasingFunction = SharedEaseOut
                    };
                    st.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
                }
                else
                {
                    st.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                    st.ScaleX = target;
                }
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

        public BottleneckAlert CurrentAdvisorAlert
        {
            get { return _currentAlert; }
        }

        public void SetAdvisorAlertForTesting(BottleneckAlert alert, bool expanded)
        {
            _currentAlert = alert;
            _advisorExpanded = expanded;
            _advisorConfirmPending = false;
            RenderAdvisorBanner(true);
        }

        private void ApplyAdvisorTone()
        {
            if (_palette == null)
            {
                return;
            }
            bool isCritical = _currentAlert != null && _currentAlert.SeverityLevel >= 2;
            Brush toneBrush = isCritical ? _palette.DotAlert : _palette.DotWarn;
            AdvisorDot.Fill = toneBrush;

            Color bgCol = _palette.IsDark
                ? (isCritical ? Color.FromArgb(26, 242, 139, 130) : Color.FromArgb(24, 253, 214, 99))
                : (isCritical ? Color.FromArgb(20, 217, 48, 37) : Color.FromArgb(22, 227, 116, 0));
            Color borderCol = _palette.IsDark
                ? (isCritical ? Color.FromArgb(120, 242, 139, 130) : Color.FromArgb(110, 253, 214, 99))
                : (isCritical ? Color.FromArgb(100, 217, 48, 37) : Color.FromArgb(100, 227, 116, 0));

            SolidColorBrush bg = new SolidColorBrush(bgCol);
            bg.Freeze();
            SolidColorBrush bd = new SolidColorBrush(borderCol);
            bd.Freeze();
            AdvisorBannerBorder.Background = bg;
            AdvisorBannerBorder.BorderBrush = bd;

            bool destructive = _currentAlert != null && _currentAlert.RequiresConfirmation;
            AdvisorPrimaryBtn.Background = destructive ? bg : _palette.PillBg;
            AdvisorPrimaryBtn.BorderBrush = destructive ? toneBrush : _palette.BorderBrush;
            AdvisorPrimaryBtn.Foreground = destructive ? toneBrush : _palette.TextPrimary;
        }

        private void RenderAdvisorBanner(bool adjustAnchor)
        {
            if (_palette == null)
            {
                return;
            }

            if (!_settings.EnableBottleneckAdvisor || _currentAlert == null)
            {
                if (AdvisorBannerBorder.Visibility != Visibility.Collapsed)
                {
                    if (adjustAnchor && IsLoaded)
                    {
                        BeginAnchorTransition(false, false);
                    }
                    AdvisorBannerBorder.Visibility = Visibility.Collapsed;
                    _advisorExpanded = false;
                    _advisorConfirmPending = false;
                    _lastAdvisorAlertKey = string.Empty;
                    if (adjustAnchor && IsLoaded)
                    {
                        UpdateLayout();
                        ApplyAnchorAlignment(ActualWidth, ActualHeight);
                        _anchorTrackingActive = false;
                    }
                }
                return;
            }

            string alertKey = _currentAlert.Kind + "|" + (_currentAlert.CulpritProcessKey ?? string.Empty);
            if (!string.Equals(alertKey, _lastAdvisorAlertKey, StringComparison.Ordinal))
            {
                _lastAdvisorAlertKey = alertKey;
                _advisorConfirmPending = false;
            }

            bool heightMightChange = AdvisorBannerBorder.Visibility != Visibility.Visible;
            if (heightMightChange && adjustAnchor && IsLoaded)
            {
                BeginAnchorTransition(false, false);
            }

            AdvisorBannerBorder.Visibility = Visibility.Visible;
            AdvisorPillText.Text = _currentAlert.PillText ?? _currentAlert.Title;
            AdvisorSuggestionText.Text = _currentAlert.Suggestion ?? string.Empty;
            AdvisorDetailsPanel.Visibility = _advisorExpanded ? Visibility.Visible : Visibility.Collapsed;
            AdvisorChevronPath.Data = _advisorExpanded ? ChevronUpGeom : ChevronDownGeom;

            if (_currentAlert.ActionType == BottleneckActionType.None || string.IsNullOrEmpty(_currentAlert.ActionLabel))
            {
                AdvisorPrimaryBtn.Visibility = Visibility.Collapsed;
            }
            else
            {
                AdvisorPrimaryBtn.Visibility = Visibility.Visible;
                AdvisorPrimaryBtn.Content = _currentAlert.ActionLabel;
            }

            AdvisorCopyCmdBtn.Visibility = !string.IsNullOrEmpty(_currentAlert.CommandText) ? Visibility.Visible : Visibility.Collapsed;

            bool showIgnore = !string.IsNullOrEmpty(_currentAlert.CulpritProcessKey) &&
                              !string.Equals(_currentAlert.CulpritProcessKey, "system-drive", StringComparison.OrdinalIgnoreCase) &&
                              !string.Equals(_currentAlert.CulpritProcessKey, "gpu-vram", StringComparison.OrdinalIgnoreCase) &&
                              !string.Equals(_currentAlert.CulpritProcessKey, "gpu-thermal", StringComparison.OrdinalIgnoreCase) &&
                              !_currentAlert.IsProtectedSystem;
            AdvisorIgnoreBtn.Visibility = showIgnore ? Visibility.Visible : Visibility.Collapsed;
            if (showIgnore)
            {
                string shortName = !string.IsNullOrEmpty(_currentAlert.CulpritDisplayName) ? _currentAlert.CulpritDisplayName : "App";
                if (shortName.Length > 12) shortName = shortName.Substring(0, 11) + "…";
                AdvisorIgnoreBtn.Content = "Ignore " + shortName;
            }

            AdvisorActionsRow.Visibility = _advisorConfirmPending ? Visibility.Collapsed : Visibility.Visible;
            AdvisorConfirmRow.Visibility = _advisorConfirmPending ? Visibility.Visible : Visibility.Collapsed;
            if (_advisorConfirmPending)
            {
                AdvisorConfirmPrompt.Text = _currentAlert.ActionType == BottleneckActionType.WslShutdown
                    ? "Shutdown WSL2?"
                    : ("End " + _currentAlert.CulpritDisplayName + "?");
            }

            ApplyAdvisorTone();

            if (heightMightChange && adjustAnchor && IsLoaded)
            {
                UpdateLayout();
                ApplyAnchorAlignment(ActualWidth, ActualHeight);
                _anchorTrackingActive = false;
            }
        }

        private void AdvisorToggleBtn_Click(object sender, RoutedEventArgs e)
        {
            if (IsLoaded) BeginAnchorTransition(false, false);
            _advisorExpanded = !_advisorExpanded;
            _advisorConfirmPending = false;
            RenderAdvisorBanner(false);
            if (IsLoaded)
            {
                UpdateLayout();
                ApplyAnchorAlignment(ActualWidth, ActualHeight);
                _anchorTrackingActive = false;
            }
        }

        private void AdvisorPrimaryBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_currentAlert == null) return;
            if (_currentAlert.RequiresConfirmation)
            {
                _advisorConfirmPending = true;
                RenderAdvisorBanner(false);
                return;
            }
            AdvisorActionResult res = _advisorService.ExecuteAction(_currentAlert, true);
            ShowTransientActionFeedback(res.Message);
        }

        private async void AdvisorConfirmYesBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_currentAlert == null) return;
            BottleneckAlert target = _currentAlert;
            _advisorConfirmPending = false;
            AdvisorActionResult res = _advisorService.ExecuteAction(target, true);
            ShowTransientActionFeedback(res.Message);
            if (res.Success)
            {
                _currentAlert = null;
                _advisorExpanded = false;
                RenderAdvisorBanner(true);
                await SampleFastTelemetryAsync(true);
            }
            else
            {
                RenderAdvisorBanner(false);
            }
        }

        private void AdvisorConfirmNoBtn_Click(object sender, RoutedEventArgs e)
        {
            _advisorConfirmPending = false;
            RenderAdvisorBanner(false);
        }

        private void AdvisorCopyCmdBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_currentAlert == null || string.IsNullOrEmpty(_currentAlert.CommandText)) return;
            try
            {
                Clipboard.SetText(_currentAlert.CommandText);
                ShowTransientActionFeedback("Copied: " + _currentAlert.CommandText);
            }
            catch
            {
            }
        }

        private void AdvisorSnoozeBtn_Click(object sender, RoutedEventArgs e)
        {
            _settings.AdvisorSnoozedUntilUtcTicks = DateTime.UtcNow.AddMinutes(30).Ticks;
            _settingsService.SaveSettings(_settings);
            _advisorService.ResetWindows();
            _currentAlert = null;
            _advisorExpanded = false;
            _advisorConfirmPending = false;
            RenderAdvisorBanner(true);
            ShowTransientActionFeedback("Advisor snoozed 30m");
        }

        private void AdvisorIgnoreBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_currentAlert == null || string.IsNullOrEmpty(_currentAlert.CulpritProcessKey)) return;
            if (_settings.AdvisorIgnoredApps == null)
            {
                _settings.AdvisorIgnoredApps = new List<string>();
            }
            string key = BottleneckAdvisorService.NormalizeKey(_currentAlert.CulpritProcessKey);
            bool exists = false;
            for (int i = 0; i < _settings.AdvisorIgnoredApps.Count; i++)
            {
                if (string.Equals(BottleneckAdvisorService.NormalizeKey(_settings.AdvisorIgnoredApps[i]), key, StringComparison.OrdinalIgnoreCase))
                {
                    exists = true;
                    break;
                }
            }
            if (!exists && !string.IsNullOrEmpty(key))
            {
                _settings.AdvisorIgnoredApps.Add(_currentAlert.CulpritDisplayName ?? key);
            }
            string ignoredName = _currentAlert.CulpritDisplayName ?? key;
            _settingsService.SaveSettings(_settings);
            _advisorService.ResetWindows();
            _currentAlert = null;
            _advisorExpanded = false;
            _advisorConfirmPending = false;
            RenderAdvisorBanner(true);
            ShowTransientActionFeedback("Ignored " + ignoredName);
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
                    : (_lastWeather.IsStale ? "Weather cached · Retry" : "Bandar Abbas offline · Retry");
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
            if (element == null || element.Visibility != Visibility.Visible || !SystemParameters.ClientAreaAnimation)
            {
                return;
            }
            DoubleAnimation pulse = new DoubleAnimation
            {
                From = 0.68,
                To = 1.0,
                Duration = TimeSpan.FromMilliseconds(180),
                EasingFunction = SharedEaseOut
            };
            element.BeginAnimation(UIElement.OpacityProperty, pulse);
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
                    cur is System.Windows.Controls.Primitives.TextBoxBase ||
                    cur is System.Windows.Controls.Primitives.Thumb ||
                    cur is System.Windows.Controls.Primitives.ScrollBar ||
                    cur == VolumeBarHost ||
                    cur == MultiSessionScroll)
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

        private async void MediaPlayPauseBtn_Click(object sender, RoutedEventArgs e)
        {
            await _mediaService.TogglePlayPauseAsync();
            await Task.Delay(150);
            await RefreshMediaAsync();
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
                SetAwakeMode = delegate(AwakeModePreference mode) { SetAwakeMode(mode); },
                SetAwakeDuration = delegate(int mins) { SetAwakeDuration(mins); },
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

        // ====== Pack of 6 Lightweight Modules: Handlers & Helpers ======

        public void ResetAwakeOnExit()
        {
            _awakeService.ResetOnExit();
        }

        public void SetAwakeMode(AwakeModePreference mode)
        {
            _settings.AwakeMode = mode;
            _settingsService.SaveSettings(_settings);
            _awakeService.Apply(mode, _settings.AwakeDurationMinutes, DateTime.UtcNow);
            RenderAwakeBadge();
            ShowTransientActionFeedback(mode == AwakeModePreference.Off ? "Stay Awake Off" : "Stay Awake ON");
            if (WidgetStateChanged != null) WidgetStateChanged();
        }

        public void SetAwakeDuration(int minutes)
        {
            _settings.AwakeDurationMinutes = minutes;
            _settingsService.SaveSettings(_settings);
            if (_settings.AwakeMode != AwakeModePreference.Off)
            {
                _awakeService.Apply(_settings.AwakeMode, minutes, DateTime.UtcNow);
                RenderAwakeBadge();
            }
            if (WidgetStateChanged != null) WidgetStateChanged();
        }

        private void AwakeBadgeBtn_Click(object sender, RoutedEventArgs e)
        {
            AwakeModePreference next = _settings.AwakeMode == AwakeModePreference.Off
                ? AwakeModePreference.KeepDisplayAwake
                : AwakeModePreference.Off;
            SetAwakeMode(next);
        }

        private void RenderAwakeBadge()
        {
            if (_awakeService.CurrentMode == AwakeModePreference.Off)
            {
                AwakeBadgeBtn.Visibility = Visibility.Collapsed;
                return;
            }
            AwakeBadgeBtn.Visibility = Visibility.Visible;
            AwakeBadgeText.Text = _awakeService.FormatRemainingBadge(DateTime.UtcNow);
            AwakeBadgeBtn.ToolTip = _awakeService.CurrentMode == AwakeModePreference.KeepDisplayAwake
                ? "Stay Awake: Display & System kept awake (click to turn off)"
                : "Stay Awake: System kept awake (click to turn off)";
        }

        private void RenderAqiBadge()
        {
            if (_palette == null || !_settings.ShowAirQuality || _lastWeather == null || !_lastWeather.AirQualityAvailable)
            {
                AqiBadgeBorder.Visibility = Visibility.Collapsed;
                return;
            }

            int aqi = _lastWeather.UsAqi;
            Color tierColor = ResolveAqiTierColor(aqi, _palette.IsDark);
            Color bgCol = Color.FromArgb(_palette.IsDark ? (byte)42 : (byte)28, tierColor.R, tierColor.G, tierColor.B);
            SolidColorBrush bg = new SolidColorBrush(bgCol);
            bg.Freeze();
            SolidColorBrush fg = new SolidColorBrush(tierColor);
            fg.Freeze();

            AqiBadgeBorder.Visibility = Visibility.Visible;
            AqiBadgeBorder.Background = bg;
            AqiBadgeText.Foreground = fg;
            AqiBadgeText.Text = string.Format(CultureInfo.InvariantCulture, "AQI {0}", aqi);
            AqiBadgeBorder.ToolTip = string.Format(
                CultureInfo.InvariantCulture,
                "Bandar Abbas US AQI {0} · {1}\nPM2.5: {2:F1} µg/m³{3}",
                aqi,
                _lastWeather.AqiCategory ?? WeatherService.MapUsAqiCategory(aqi),
                _lastWeather.Pm25,
                _lastWeather.AqiStale ? " (cached)" : string.Empty);
        }

        public static Color ResolveAqiTierColor(int usAqi, bool isDark)
        {
            if (usAqi <= 50) return isDark ? Color.FromRgb(129, 201, 149) : Color.FromRgb(30, 142, 62);
            if (usAqi <= 100) return isDark ? Color.FromRgb(253, 214, 99) : Color.FromRgb(176, 96, 0);
            if (usAqi <= 150) return isDark ? Color.FromRgb(242, 153, 0) : Color.FromRgb(197, 90, 17);
            if (usAqi <= 200) return isDark ? Color.FromRgb(242, 139, 130) : Color.FromRgb(217, 48, 37);
            if (usAqi <= 300) return isDark ? Color.FromRgb(197, 138, 249) : Color.FromRgb(132, 48, 206);
            return isDark ? Color.FromRgb(234, 67, 53) : Color.FromRgb(127, 29, 29);
        }

        private void AudioDeviceBtn_Click(object sender, RoutedEventArgs e)
        {
            PebblePalette palette = _palette ?? ThemeManager.ResolvePalette(_settings.Theme, _settings.Opacity);
            List<AudioOutputDeviceItem> devices = _audioService.GetOutputDevices(true);
            ContextMenu menu = WidgetMenuHelper.BuildAudioDeviceMenu(devices, palette, AudioDeviceBtn, delegate(string deviceId)
            {
                bool ok = _audioService.SetDefaultOutputDevice(deviceId);
                _lastAudio = _audioService.GetStatus();
                RenderAudioControls();
                ShowTransientActionFeedback(ok ? "Audio output switched" : "Audio switch unavailable");
            });
            menu.IsOpen = true;
        }

        private async void DevPortsToggleBtn_Click(object sender, RoutedEventArgs e)
        {
            BeginAnchorTransition(true, false);
            _settings.DevPortsCollapsed = !_settings.DevPortsCollapsed;
            _settingsService.SaveSettings(_settings);
            ApplyCollapsibleStates();
            if (!_settings.DevPortsCollapsed)
            {
                _lastPortsRenderKey = string.Empty;
                await SampleFastTelemetryAsync(true);
            }
            UpdateLayout();
            ApplyAnchorAlignment(ActualWidth, ActualHeight);
            _anchorTrackingActive = false;
        }

        private void FocusTimerToggleBtn_Click(object sender, RoutedEventArgs e)
        {
            BeginAnchorTransition(true, false);
            _settings.FocusTimerCollapsed = !_settings.FocusTimerCollapsed;
            _settingsService.SaveSettings(_settings);
            ApplyCollapsibleStates();
            RenderFocusTimer();
            UpdateLayout();
            ApplyAnchorAlignment(ActualWidth, ActualHeight);
            _anchorTrackingActive = false;
        }

        private void FocusStartPauseBtn_Click(object sender, RoutedEventArgs e)
        {
            _focusService.ToggleStartPause(DateTime.UtcNow);
            RenderFocusTimer();
        }

        private void FocusResetBtn_Click(object sender, RoutedEventArgs e)
        {
            _focusService.Reset();
            RenderFocusTimer();
        }

        private void FocusPreset25Btn_Click(object sender, RoutedEventArgs e)
        {
            _focusService.SelectPreset(25, DateTime.UtcNow, true);
            RenderFocusTimer();
        }

        private void FocusPreset50Btn_Click(object sender, RoutedEventArgs e)
        {
            _focusService.SelectPreset(50, DateTime.UtcNow, true);
            RenderFocusTimer();
        }

        private void FocusPreset5Btn_Click(object sender, RoutedEventArgs e)
        {
            _focusService.SelectPreset(5, DateTime.UtcNow, true);
            RenderFocusTimer();
        }

        private void RenderFocusTimer()
        {
            if (_palette == null) return;
            string timeStr = _focusService.FormatRemaining();
            FocusCountdownText.Text = timeStr;
            FocusSummaryText.Text = _focusService.State == FocusTimerState.Running
                ? (timeStr + " · active")
                : (_focusService.State == FocusTimerState.Paused ? (timeStr + " · paused") : timeStr);
            FocusSummaryText.Foreground = _focusService.State == FocusTimerState.Running ? _palette.Accent : _palette.TextSecondary;
            FocusStartPauseBtn.Content = _focusService.State == FocusTimerState.Running ? "Pause" : "Start";

            StyleFocusPresetButton(FocusPreset25Btn, _focusService.ActivePresetMinutes == 25);
            StyleFocusPresetButton(FocusPreset50Btn, _focusService.ActivePresetMinutes == 50);
            StyleFocusPresetButton(FocusPreset5Btn, _focusService.ActivePresetMinutes == 5);

            FocusStartPauseBtn.Background = _palette.SurfaceBrush;
            FocusStartPauseBtn.BorderBrush = _focusService.State == FocusTimerState.Running ? _palette.Accent : _palette.BorderBrush;
            FocusStartPauseBtn.Foreground = _palette.TextPrimary;
            FocusResetBtn.Background = _palette.SurfaceBrush;
            FocusResetBtn.BorderBrush = _palette.BorderBrush;
            FocusResetBtn.Foreground = _palette.TextSecondary;

            if (_settings.EnableFocusTimer && _focusService.State != FocusTimerState.Idle)
            {
                CompactFocusBadgePill.Visibility = Visibility.Visible;
                CompactFocusBadge.Visibility = Visibility.Visible;
                CompactFocusBadge.Text = timeStr;
            }
            else
            {
                CompactFocusBadgePill.Visibility = Visibility.Collapsed;
                CompactFocusBadge.Visibility = Visibility.Collapsed;
            }
        }

        private void StyleFocusPresetButton(Button btn, bool active)
        {
            btn.Background = active ? _palette.SurfaceBrush : Brushes.Transparent;
            btn.BorderBrush = active ? _palette.Accent : _palette.BorderBrush;
            btn.Foreground = active ? _palette.TextPrimary : _palette.TextSecondary;
        }

        private void PulseFocusCompletion()
        {
            try
            {
                DoubleAnimation pulse = new DoubleAnimation
                {
                    From = 0.45,
                    To = 1.0,
                    AutoReverse = true,
                    RepeatBehavior = new RepeatBehavior(2),
                    Duration = TimeSpan.FromMilliseconds(260),
                    EasingFunction = SharedEaseOut
                };
                CardBorder.BeginAnimation(UIElement.OpacityProperty, pulse);
            }
            catch
            {
            }
        }

        // ====== Clipboard Manager, Notes Workspace & Keyboard Shortcuts ======

        private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            ModifierKeys mods = Keyboard.Modifiers;

            if (e.Key == Key.Escape)
            {
                if (ClipboardSearchBox.IsKeyboardFocusWithin && !string.IsNullOrEmpty(ClipboardSearchBox.Text))
                {
                    ClipboardSearchBox.Text = string.Empty;
                    e.Handled = true;
                    return;
                }
                if (NotesSearchBox.IsKeyboardFocusWithin && !string.IsNullOrEmpty(NotesSearchBox.Text))
                {
                    NotesSearchBox.Text = string.Empty;
                    e.Handled = true;
                    return;
                }
                if (_expandedClipIds.Count > 0 && !IsAnyTextInputFocused())
                {
                    _expandedClipIds.Clear();
                    _lastClipboardRenderKey = string.Empty;
                    RenderClipboardHistory();
                    e.Handled = true;
                    return;
                }
                if (IsAnyTextInputFocused())
                {
                    Keyboard.ClearFocus();
                    _inputActivateMode = false;
                    ApplyWindowStyles();
                    e.Handled = true;
                    return;
                }
            }

            if ((mods & ModifierKeys.Control) == ModifierKeys.Control)
            {
                if (e.Key == Key.N && _settings.EnableScratchpad && _settings.IsExpanded)
                {
                    CreateNewNoteAndFocus();
                    e.Handled = true;
                }
                else if (e.Key == Key.S && _settings.EnableScratchpad)
                {
                    bool ok = _notesService.FlushSave();
                    ShowTransientActionFeedback(ok ? "Notes saved" : "Save failed");
                    e.Handled = true;
                }
                else if (e.Key == Key.F && _settings.IsExpanded)
                {
                    if (_settings.EnableClipboardManager && !_settings.ClipboardCollapsed)
                    {
                        _inputActivateMode = true;
                        ApplyWindowStyles();
                        ClipboardSearchBox.Focus();
                        ClipboardSearchBox.SelectAll();
                        e.Handled = true;
                    }
                    else if (_settings.EnableScratchpad && !_settings.ScratchpadCollapsed)
                    {
                        _inputActivateMode = true;
                        ApplyWindowStyles();
                        NotesSearchBox.Focus();
                        NotesSearchBox.SelectAll();
                        e.Handled = true;
                    }
                }
            }
        }

        private void ClipboardToggleBtn_Click(object sender, RoutedEventArgs e)
        {
            BeginAnchorTransition(true, false);
            _settings.ClipboardCollapsed = !_settings.ClipboardCollapsed;
            _settingsService.SaveSettings(_settings);
            ApplyCollapsibleStates();
            if (!_settings.ClipboardCollapsed)
            {
                _lastClipboardRenderKey = string.Empty;
                RenderClipboardHistory();
            }
            UpdateLayout();
            ApplyAnchorAlignment(ActualWidth, ActualHeight);
            _anchorTrackingActive = false;
        }

        private void ClipboardSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            ClipboardSearchPlaceholder.Visibility = string.IsNullOrEmpty(ClipboardSearchBox.Text)
                ? Visibility.Visible
                : Visibility.Collapsed;
            _lastClipboardRenderKey = string.Empty;
            RenderClipboardHistory();
        }

        private void ClipboardSearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                List<ClipboardEntry> matches = _clipboardService.QueryEntries(ClipboardSearchBox.Text, _clipboardFilter);
                if (matches.Count > 0 && _clipboardService.CopyEntryToClipboard(matches[0].Id))
                {
                    ShowTransientActionFeedback("Copied top match");
                    e.Handled = true;
                }
            }
        }

        private void ClipFilterAllBtn_Click(object sender, RoutedEventArgs e) { SetClipboardFilter(ClipboardFilterKind.All); }
        private void ClipFilterPinnedBtn_Click(object sender, RoutedEventArgs e) { SetClipboardFilter(ClipboardFilterKind.Pinned); }
        private void ClipFilterUrlBtn_Click(object sender, RoutedEventArgs e) { SetClipboardFilter(ClipboardFilterKind.Url); }
        private void ClipFilterCodeBtn_Click(object sender, RoutedEventArgs e) { SetClipboardFilter(ClipboardFilterKind.Code); }
        private void ClipFilterTextBtn_Click(object sender, RoutedEventArgs e) { SetClipboardFilter(ClipboardFilterKind.Text); }

        private void SetClipboardFilter(ClipboardFilterKind filter)
        {
            _clipboardFilter = filter;
            UpdateClipboardFilterStyles();
            _lastClipboardRenderKey = string.Empty;
            RenderClipboardHistory();
        }

        private void UpdateClipboardFilterStyles()
        {
            if (_palette == null) return;
            StyleFilterChip(ClipFilterAllBtn, _clipboardFilter == ClipboardFilterKind.All);
            StyleFilterChip(ClipFilterPinnedBtn, _clipboardFilter == ClipboardFilterKind.Pinned);
            StyleFilterChip(ClipFilterUrlBtn, _clipboardFilter == ClipboardFilterKind.Url);
            StyleFilterChip(ClipFilterCodeBtn, _clipboardFilter == ClipboardFilterKind.Code);
            StyleFilterChip(ClipFilterTextBtn, _clipboardFilter == ClipboardFilterKind.Text);
        }

        private void StyleFilterChip(Button btn, bool active)
        {
            btn.Background = active ? _palette.AccentTint : Brushes.Transparent;
            btn.BorderBrush = active ? _palette.Accent : _palette.BorderBrush;
            btn.Foreground = active ? _palette.Accent : _palette.TextSecondary;
        }

        private void ClipboardClearBtn_Click(object sender, RoutedEventArgs e)
        {
            int removed = _clipboardService.ClearUnpinned();
            ShowTransientActionFeedback(removed > 0 ? string.Format("Cleared {0} unpinned", removed) : "No unpinned items");
        }

        private void RenderClipboardHistory()
        {
            if (_palette == null) return;
            int total = _clipboardService.TotalCount;
            int pinned = _clipboardService.PinnedCount;
            ClipboardSummaryText.Text = pinned > 0
                ? string.Format("{0} ({1} pin)", total, pinned)
                : (total == 1 ? "1 item" : string.Format("{0} items", total));

            if (!_settings.IsExpanded || _settings.ClipboardCollapsed)
            {
                return;
            }

            string query = ClipboardSearchBox != null ? ClipboardSearchBox.Text : string.Empty;
            List<ClipboardEntry> items = _clipboardService.QueryEntries(query, _clipboardFilter);

            StringBuilder keySb = new StringBuilder();
            keySb.Append(_palette.IsDark).Append('|').Append((int)_clipboardFilter).Append('|').Append(query ?? string.Empty).Append('|').Append(items.Count);
            for (int i = 0; i < items.Count; i++)
            {
                keySb.Append('|').Append(items[i].Id).Append(':').Append(items[i].IsPinned ? '1' : '0').Append(':').Append(_expandedClipIds.Contains(items[i].Id) ? 'E' : 'C');
            }
            string renderKey = keySb.ToString();
            if (string.Equals(_lastClipboardRenderKey, renderKey, StringComparison.Ordinal))
            {
                return;
            }
            _lastClipboardRenderKey = renderKey;

            ClipboardListPanel.Children.Clear();
            if (items.Count == 0)
            {
                string emptyMsg = total == 0
                    ? "Copy text anywhere to capture locally."
                    : "No items match your search or filter.";
                AddMutedLine(ClipboardListPanel, emptyMsg);
                return;
            }

            DateTime utcNow = DateTime.UtcNow;
            for (int i = 0; i < items.Count; i++)
            {
                ClipboardEntry entry = items[i];
                string idCaptured = entry.Id;
                bool isExpanded = _expandedClipIds.Contains(idCaptured);
                bool canExpand = entry.Content.Length > 86 || entry.LineCount > 2;

                Border card = new Border
                {
                    CornerRadius = new CornerRadius(9),
                    BorderThickness = new Thickness(1),
                    BorderBrush = entry.IsPinned ? _palette.Accent : _palette.DividerBrush,
                    Background = entry.IsPinned ? _palette.AccentTint : _palette.PillBg,
                    Padding = new Thickness(8, 6, 8, 6),
                    Margin = new Thickness(0, 1.5, 0, 2.5)
                };
                if (!entry.IsPinned)
                {
                    Border capturedCard = card;
                    Brush idleBorder = _palette.DividerBrush;
                    Brush hoverBorder = _palette.CardHoverBorder;
                    card.MouseEnter += delegate { capturedCard.BorderBrush = hoverBorder; };
                    card.MouseLeave += delegate { capturedCard.BorderBrush = idleBorder; };
                }

                StackPanel stack = new StackPanel();

                // Meta row: Kind pill + timestamp + actions
                DockPanel meta = new DockPanel { Margin = new Thickness(0, 0, 0, 2.5) };
                StackPanel actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(actions, Dock.Right);

                if (canExpand)
                {
                    actions.Children.Add(MakeMiniClipAction(
                        isExpanded ? "Less" : "More",
                        _palette.TextSecondary,
                        isExpanded ? "Collapse snippet" : "Expand full snippet",
                        delegate
                        {
                            if (_expandedClipIds.Contains(idCaptured)) _expandedClipIds.Remove(idCaptured);
                            else _expandedClipIds.Add(idCaptured);
                            _lastClipboardRenderKey = string.Empty;
                            RenderClipboardHistory();
                        }));
                }

                actions.Children.Add(MakeMiniClipAction(
                    entry.IsPinned ? "Unpin" : "Pin",
                    entry.IsPinned ? _palette.Accent : _palette.TextSecondary,
                    entry.IsPinned ? "Unpin entry" : "Pin entry",
                    delegate
                    {
                        bool nowPinned = _clipboardService.TogglePin(idCaptured);
                        ShowTransientActionFeedback(nowPinned ? "Pinned clip" : "Unpinned clip");
                    }));

                actions.Children.Add(MakeMiniClipAction(
                    "Copy",
                    _palette.Accent,
                    "Copy back to clipboard",
                    delegate
                    {
                        if (_clipboardService.CopyEntryToClipboard(idCaptured))
                        {
                            ShowTransientActionFeedback("Copied to clipboard");
                        }
                    }));

                actions.Children.Add(MakeMiniClipAction(
                    "×",
                    _palette.DotAlert,
                    "Delete entry",
                    delegate
                    {
                        _expandedClipIds.Remove(idCaptured);
                        _clipboardService.DeleteEntry(idCaptured);
                        ShowTransientActionFeedback("Clip deleted");
                    }));

                meta.Children.Add(actions);

                StackPanel leftMeta = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                leftMeta.Children.Add(BuildClipKindBadge(entry.Kind));
                leftMeta.Children.Add(new TextBlock
                {
                    Text = ClipboardHistoryService.FormatRelativeTimestamp(entry.TimestampUtcTicks, utcNow),
                    FontSize = 9.0,
                    Foreground = _palette.TextMuted,
                    Margin = new Thickness(5, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
                if (entry.LineCount > 1)
                {
                    leftMeta.Children.Add(new TextBlock
                    {
                        Text = string.Format(" · {0}L", entry.LineCount),
                        FontSize = 9.0,
                        Foreground = _palette.TextMuted,
                        VerticalAlignment = VerticalAlignment.Center
                    });
                }
                meta.Children.Add(leftMeta);
                stack.Children.Add(meta);

                // Content preview / expanded text
                TextBlock contentTb = new TextBlock
                {
                    Text = isExpanded ? entry.Content : ClipboardHistoryService.BuildPreview(entry.Content, 110),
                    FontSize = entry.Kind == ClipboardContentKind.Code ? 9.8 : 10.4,
                    FontFamily = entry.Kind == ClipboardContentKind.Code
                        ? new FontFamily("Cascadia Mono, Consolas, Courier New")
                        : FontFamily,
                    Foreground = entry.Kind == ClipboardContentKind.Url ? _palette.UrlText : _palette.TextPrimary,
                    TextWrapping = isExpanded ? TextWrapping.Wrap : TextWrapping.NoWrap,
                    TextTrimming = isExpanded ? TextTrimming.None : TextTrimming.CharacterEllipsis,
                    Cursor = Cursors.Hand,
                    ToolTip = "Click to copy"
                };
                if (isExpanded)
                {
                    contentTb.MaxHeight = 140;
                }
                contentTb.MouseLeftButtonUp += delegate
                {
                    if (_clipboardService.CopyEntryToClipboard(idCaptured))
                    {
                        ShowTransientActionFeedback("Copied to clipboard");
                    }
                };
                stack.Children.Add(contentTb);

                card.Child = stack;
                ClipboardListPanel.Children.Add(card);
            }
        }

        private Border BuildClipKindBadge(ClipboardContentKind kind)
        {
            string label;
            Brush bg;
            Brush fg;
            switch (kind)
            {
                case ClipboardContentKind.Url:
                    label = "URL"; bg = _palette.UrlTint; fg = _palette.UrlText; break;
                case ClipboardContentKind.Code:
                    label = "CODE"; bg = _palette.CodeTint; fg = _palette.CodeText; break;
                case ClipboardContentKind.Multiline:
                    label = "MULTI"; bg = _palette.WarnTint; fg = _palette.DotWarn; break;
                default:
                    label = "TEXT"; bg = _palette.TrackBrush; fg = _palette.TextMuted; break;
            }

            return new Border
            {
                CornerRadius = new CornerRadius(4),
                Background = bg,
                Padding = new Thickness(4, 1, 4, 1),
                Child = new TextBlock
                {
                    Text = label,
                    FontSize = 8.4,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = fg
                }
            };
        }

        private static readonly ControlTemplate MiniActionBtnTemplate = CreateMiniActionBtnTemplate();

        private static ControlTemplate CreateMiniActionBtnTemplate()
        {
            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border), "Bg");
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));

            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;

            Trigger hover = new Trigger { Property = Button.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, new System.Windows.Data.Binding("Tag") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent }, "Bg"));
            tpl.Triggers.Add(hover);

            Trigger pressed = new Trigger { Property = Button.IsPressedProperty, Value = true };
            pressed.Setters.Add(new Setter(UIElement.OpacityProperty, 0.68, "Bg"));
            tpl.Triggers.Add(pressed);

            return tpl;
        }

        private Button MakeMiniClipAction(string label, Brush fg, string tooltip, Action onClick)
        {
            Button btn = new Button
            {
                Content = label,
                FontSize = 9.2,
                FontWeight = FontWeights.Medium,
                Foreground = fg,
                Background = Brushes.Transparent,
                Tag = _palette.HoverBrush,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(5, 1.5, 5, 1.5),
                Margin = new Thickness(1, 0, 0, 0),
                Cursor = Cursors.Hand,
                Focusable = false,
                Template = MiniActionBtnTemplate,
                ToolTip = tooltip
            };
            btn.Click += delegate { onClick(); };
            return btn;
        }

        // ====== Notes Workspace ======

        private void ScratchpadToggleBtn_Click(object sender, RoutedEventArgs e)
        {
            BeginAnchorTransition(true, false);
            _settings.ScratchpadCollapsed = !_settings.ScratchpadCollapsed;
            _settingsService.SaveSettings(_settings);
            ApplyCollapsibleStates();
            if (!_settings.ScratchpadCollapsed)
            {
                _lastNotesListRenderKey = string.Empty;
                RenderNotesList();
                LoadActiveNoteIntoEditor();
            }
            UpdateLayout();
            ApplyAnchorAlignment(ActualWidth, ActualHeight);
            _anchorTrackingActive = false;
        }

        private void NoteNewBtn_Click(object sender, RoutedEventArgs e)
        {
            CreateNewNoteAndFocus();
        }

        private void CreateNewNoteAndFocus()
        {
            _notesService.CreateNote("Untitled Note", string.Empty);
            _notePreviewMode = false;
            ApplyNoteEditorMode();
            LoadActiveNoteIntoEditor();
            _inputActivateMode = true;
            ApplyWindowStyles();
            ActiveNoteTitleBox.Focus();
            ActiveNoteTitleBox.SelectAll();
            ShowTransientActionFeedback("New note created");
        }

        private void NoteUndoDeleteBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_notesService.UndoDelete())
            {
                _undoDeleteTimer.Stop();
                NoteUndoDeleteBtn.Visibility = Visibility.Collapsed;
                LoadActiveNoteIntoEditor();
                ShowTransientActionFeedback("Note restored");
            }
        }

        private void NotesSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            NotesSearchPlaceholder.Visibility = string.IsNullOrEmpty(NotesSearchBox.Text)
                ? Visibility.Visible
                : Visibility.Collapsed;
            _lastNotesListRenderKey = string.Empty;
            RenderNotesList();
        }

        private void NotesSearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                List<NoteItem> matches = _notesService.GetSortedNotes(NotesSearchBox.Text);
                if (matches.Count > 0)
                {
                    _notesService.SetActiveNote(matches[0].Id);
                    LoadActiveNoteIntoEditor();
                    e.Handled = true;
                }
            }
        }

        private void ActiveNoteTitleBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressNoteUiEvents) return;
            NoteItem active = _notesService.GetActiveNote();
            _notesService.RenameNote(active.Id, ActiveNoteTitleBox.Text);
        }

        private void ActiveNoteTitleBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                ScratchpadBox.Focus();
                e.Handled = true;
            }
        }

        private void ScratchpadBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressNoteUiEvents) return;
            _notesService.UpdateActiveContent(ScratchpadBox.Text);
            UpdateNoteMetaBar();
        }

        private void ScratchpadBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.S && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                bool ok = _notesService.FlushSave();
                ShowTransientActionFeedback(ok ? "Note saved" : "Save error");
                e.Handled = true;
            }
        }

        private void NoteModeToggleBtn_Click(object sender, RoutedEventArgs e)
        {
            _notePreviewMode = !_notePreviewMode;
            ApplyNoteEditorMode();
            if (_notePreviewMode)
            {
                RenderActiveNotePreview();
            }
        }

        private void ApplyNoteEditorMode()
        {
            ScratchpadBox.Visibility = _notePreviewMode ? Visibility.Collapsed : Visibility.Visible;
            NotePreviewScroll.Visibility = _notePreviewMode ? Visibility.Visible : Visibility.Collapsed;
            NoteModeToggleText.Text = _notePreviewMode ? "Edit" : "Preview";
        }

        private void RenderActiveNotePreview()
        {
            NoteItem active = _notesService.GetActiveNote();
            string noteId = active.Id;
            MarkdownNoteRenderer.Render(NotePreviewPanel, active.Content, _palette, delegate(int lineIndex)
            {
                if (_notesService.ToggleChecklistLine(noteId, lineIndex))
                {
                    LoadActiveNoteIntoEditor();
                    RenderActiveNotePreview();
                }
            });
        }

        private void NotePinBtn_Click(object sender, RoutedEventArgs e)
        {
            NoteItem active = _notesService.GetActiveNote();
            bool pinned = _notesService.TogglePin(active.Id);
            NotePinText.Text = pinned ? "Unpin" : "Pin";
            ShowTransientActionFeedback(pinned ? "Note pinned" : "Note unpinned");
        }

        private void NoteCopyAllBtn_Click(object sender, RoutedEventArgs e)
        {
            NoteItem active = _notesService.GetActiveNote();
            if (_clipboardService.SetSystemClipboardSafe(active.Content ?? string.Empty))
            {
                ShowTransientActionFeedback("Note copied");
            }
        }

        private void NoteDeleteBtn_Click(object sender, RoutedEventArgs e)
        {
            NoteItem active = _notesService.GetActiveNote();
            if (_notesService.DeleteNote(active.Id))
            {
                NoteUndoDeleteBtn.Visibility = Visibility.Visible;
                _undoDeleteTimer.Stop();
                _undoDeleteTimer.Start();
                LoadActiveNoteIntoEditor();
                ShowTransientActionFeedback("Note deleted — Undo available");
            }
        }

        private void LoadActiveNoteIntoEditor()
        {
            NoteItem active = _notesService.GetActiveNote();
            _suppressNoteUiEvents = true;
            ActiveNoteTitleBox.Text = active.Title;
            ScratchpadBox.Text = active.Content;
            NotePinText.Text = active.IsPinned ? "Unpin" : "Pin";
            _suppressNoteUiEvents = false;
            UpdateNoteMetaBar();
            if (_notePreviewMode)
            {
                RenderActiveNotePreview();
            }
        }

        private void UpdateNoteMetaBar()
        {
            NoteItem active = _notesService.GetActiveNote();
            DateTime utcNow = DateTime.UtcNow;
            string modStr = ClipboardHistoryService.FormatRelativeTimestamp(active.ModifiedAtUtcTicks, utcNow);
            string createdStr = new DateTime(active.CreatedAtUtcTicks, DateTimeKind.Utc).ToLocalTime().ToString("MMM d");
            NoteTimestampsText.Text = string.Format("Updated {0} · Created {1}", modStr, createdStr);
        }

        private void UpdateNotesSaveStateVisual(NoteSaveState state)
        {
            if (_palette == null) return;
            switch (state)
            {
                case NoteSaveState.Saving:
                    NotesSaveStateText.Text = "Saving…";
                    NotesSaveStateText.Foreground = _palette.DotWarn;
                    break;
                case NoteSaveState.Error:
                    NotesSaveStateText.Text = "Save error";
                    NotesSaveStateText.Foreground = _palette.DotAlert;
                    break;
                default:
                    NotesSaveStateText.Text = "Saved";
                    NotesSaveStateText.Foreground = _palette.DotGood;
                    break;
            }
        }

        private void RenderNotesList()
        {
            if (_palette == null) return;
            List<NoteItem> all = _notesService.GetSortedNotes(string.Empty);
            ScratchpadSummaryText.Text = all.Count == 1 ? "1 note" : string.Format("{0} notes", all.Count);

            if (!_settings.IsExpanded || _settings.ScratchpadCollapsed)
            {
                return;
            }

            string query = NotesSearchBox != null ? NotesSearchBox.Text : string.Empty;
            List<NoteItem> visible = _notesService.GetSortedNotes(query);
            string activeId = _notesService.ActiveNoteId;

            StringBuilder keySb = new StringBuilder();
            keySb.Append(_palette.IsDark).Append('|').Append(activeId).Append('|').Append(visible.Count);
            for (int i = 0; i < visible.Count; i++)
            {
                keySb.Append('|').Append(visible[i].Id).Append(':').Append(visible[i].Title).Append(':').Append(visible[i].IsPinned ? '1' : '0');
            }
            string renderKey = keySb.ToString();
            if (string.Equals(_lastNotesListRenderKey, renderKey, StringComparison.Ordinal))
            {
                return;
            }
            _lastNotesListRenderKey = renderKey;

            NotesListPanel.Children.Clear();
            if (visible.Count == 0)
            {
                AddMutedLine(NotesListPanel, "No notes match your filter.");
                return;
            }

            for (int i = 0; i < visible.Count; i++)
            {
                NoteItem n = visible[i];
                string noteId = n.Id;
                bool isActive = string.Equals(noteId, activeId, StringComparison.Ordinal);

                Border row = new Border
                {
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(7, 4, 7, 4),
                    Margin = new Thickness(0, 1, 0, 1.5),
                    Background = isActive ? _palette.AccentTint : Brushes.Transparent,
                    BorderThickness = new Thickness(1),
                    BorderBrush = isActive ? _palette.Accent : Brushes.Transparent,
                    Cursor = Cursors.Hand
                };
                if (!isActive)
                {
                    Border capturedRow = row;
                    Brush hoverBg = _palette.HoverBrush;
                    row.MouseEnter += delegate { capturedRow.Background = hoverBg; };
                    row.MouseLeave += delegate { capturedRow.Background = Brushes.Transparent; };
                }
                DockPanel dp = new DockPanel();
                TextBlock ts = new TextBlock
                {
                    Text = ClipboardHistoryService.FormatRelativeTimestamp(n.ModifiedAtUtcTicks, DateTime.UtcNow),
                    FontSize = 8.9,
                    Foreground = _palette.TextMuted,
                    Margin = new Thickness(6, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                DockPanel.SetDock(ts, Dock.Right);
                dp.Children.Add(ts);

                StackPanel left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                if (n.IsPinned)
                {
                    left.Children.Add(new TextBlock
                    {
                        Text = "● ",
                        FontSize = 8,
                        Foreground = _palette.Accent,
                        VerticalAlignment = VerticalAlignment.Center
                    });
                }
                left.Children.Add(new TextBlock
                {
                    Text = n.Title,
                    FontSize = 10.2,
                    FontWeight = isActive ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = isActive ? _palette.TextPrimary : _palette.TextSecondary,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxWidth = 210
                });
                dp.Children.Add(left);
                row.Child = dp;

                row.MouseLeftButtonUp += delegate
                {
                    _notesService.SetActiveNote(noteId);
                    LoadActiveNoteIntoEditor();
                };
                NotesListPanel.Children.Add(row);
            }
        }

        private bool IsCursorOverElement(FrameworkElement element)
        {
            try
            {
                if (element == null || element.Visibility != Visibility.Visible || PresentationSource.FromVisual(element) == null)
                {
                    return false;
                }
                NativeMethods.POINT ptPx;
                if (!NativeMethods.GetCursorPos(out ptPx)) return false;
                Point ptLocal = element.PointFromScreen(new Point(ptPx.X, ptPx.Y));
                return ptLocal.X >= 0 && ptLocal.Y >= 0 && ptLocal.X <= element.ActualWidth && ptLocal.Y <= element.ActualHeight;
            }
            catch
            {
                return false;
            }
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
                double expectedDeltaW = Math.Max(0.0, (372 - 288) * CardScaleTransform.ScaleX);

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
