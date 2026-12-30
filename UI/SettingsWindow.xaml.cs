using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Pebble.Interop;
using Pebble.Models;
using Pebble.Services;

namespace Pebble.UI
{
    public partial class SettingsWindow : Window
    {
        private readonly SettingsService _settingsService;
        private readonly MainWindow _mainWindow;

        private AppSettings _settings;
        private PebblePalette _palette;
        private int _activeTabIndex;
        private System.Collections.Generic.List<string> _workingIgnoredApps = new System.Collections.Generic.List<string>();
        private bool _clearSnoozePending;

        public SettingsWindow(SettingsService settingsService, MainWindow mainWindow)
        {
            InitializeComponent();
            _settingsService = settingsService;
            _mainWindow = mainWindow;

            _settings = _settingsService.LoadSettings();

            double maxH = Math.Max(380, SystemParameters.WorkArea.Height - 24);
            MaxHeight = maxH;
            if (Height > maxH) Height = maxH;

            SourceInitialized += delegate { ApplyTitleBarTheme(); };
            ApplyDialogTheme();
            PopulateControls();
            SelectTab(0);
        }

        public void SelectTab(int index)
        {
            _activeTabIndex = index;
            TabAppearance.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
            TabBehavior.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
            TabModules.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
            TabAdvanced.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;

            UpdateTabButtonStyle(NavAppearanceBtn, index == 0);
            UpdateTabButtonStyle(NavBehaviorBtn, index == 1);
            UpdateTabButtonStyle(NavModulesBtn, index == 2);
            UpdateTabButtonStyle(NavAdvancedBtn, index == 3);

            BodyScroll.ScrollToTop();
        }

        private void UpdateTabButtonStyle(Button btn, bool active)
        {
            if (_palette == null) return;
            SolidColorBrush surfaceBrush = new SolidColorBrush(_palette.SurfaceBase);
            surfaceBrush.Freeze();

            btn.Background = active ? surfaceBrush : Brushes.Transparent;
            btn.Foreground = active ? _palette.TextPrimary : _palette.TextSecondary;
            btn.FontWeight = active ? FontWeights.SemiBold : FontWeights.Medium;
        }

        private void ApplyTitleBarTheme()
        {
            try
            {
                PebblePalette p = ThemeManager.ResolvePalette(_settings.Theme, 1.0);
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    int useDark = p.IsDark ? 1 : 0;
                    NativeMethods.DwmSetWindowAttribute(hwnd, 20, ref useDark, sizeof(int));
                }
            }
            catch
            {
            }
        }

        private void ApplyDialogTheme()
        {
            PebblePalette p = ThemeManager.ResolvePalette(_settings.Theme, 1.0);
            _palette = p;

            SolidColorBrush accentFg = new SolidColorBrush(p.IsDark ? Color.FromRgb(18, 22, 30) : Colors.White);
            accentFg.Freeze();

            SolidColorBrush borderBrush = new SolidColorBrush(p.IsDark ? Color.FromRgb(62, 66, 76) : Color.FromRgb(210, 214, 222));
            borderBrush.Freeze();

            SolidColorBrush surfaceBrush = new SolidColorBrush(p.SurfaceBase);
            surfaceBrush.Freeze();

            Resources["DlgSurface"] = surfaceBrush;
            Resources["DlgPill"] = p.PillBg;
            Resources["DlgInputBg"] = p.InputBg;
            Resources["DlgHover"] = p.HoverBrush;
            Resources["DlgBorder"] = borderBrush;
            Resources["DlgTextPrimary"] = p.TextPrimary;
            Resources["DlgTextSecondary"] = p.TextSecondary;
            Resources["DlgAccent"] = p.Accent;
            Resources["DlgAccentFg"] = accentFg;

            RootGrid.Background = surfaceBrush;
            Foreground = p.TextPrimary;
            TitleText.Foreground = p.TextPrimary;
            SubtitleText.Foreground = p.TextSecondary;
            HeaderBorder.BorderBrush = p.DividerBrush;
            FooterBorder.BorderBrush = p.DividerBrush;
            TabRailBorder.Background = p.PillBg;
            TabRailBorder.BorderBrush = p.DividerBrush;
            DiagCardBorder.Background = p.PillBg;
            DiagCardBorder.BorderBrush = p.DividerBrush;
            DiagCardBorder.BorderThickness = new Thickness(1);
            ShortcutSummaryCard.Background = p.PillBg;
            ShortcutSummaryCard.BorderBrush = p.DividerBrush;
            ShortcutSummaryCard.BorderThickness = new Thickness(1);
            AdvisorIgnoredCard.Background = p.PillBg;
            AdvisorIgnoredCard.BorderBrush = p.DividerBrush;
            AdvisorIgnoredCard.BorderThickness = new Thickness(1);

            SecAppearance.Foreground = p.Accent;
            SecPosition.Foreground = p.Accent;
            SecWindow.Foreground = p.Accent;
            SecHotkeys.Foreground = p.Accent;
            SecMusic.Foreground = p.Accent;
            SecModules.Foreground = p.Accent;
            SecWeather.Foreground = p.Accent;
            SecAdvisor.Foreground = p.Accent;
            SecCpuMonitor.Foreground = p.Accent;
            SecDiag.Foreground = p.Accent;

            TehranWeatherNote.Foreground = p.TextSecondary;
            AdvisorIgnoredHdr.Foreground = p.TextPrimary;
            AdvisorIgnoredEmptyText.Foreground = p.TextMuted;
            AdvisorRamPctText.Foreground = p.TextSecondary;
            AdvisorCpuPctText.Foreground = p.TextSecondary;
            CpuMonitorNoteText.Foreground = p.TextSecondary;
            StartupNoteText.Foreground = p.DotWarn;
            ExpandShortcutLbl.Foreground = p.TextSecondary;
            ExpandShortcutVal.Foreground = p.TextPrimary;
            ResetShortcutLbl.Foreground = p.TextSecondary;
            ResetShortcutVal.Foreground = p.TextPrimary;
            ClickThroughHintText.Foreground = p.TextSecondary;
            ClickThroughShortcutVal.Foreground = p.TextPrimary;
            ConfigPathHint.Foreground = p.TextMuted;
            HotkeyStatusText.Foreground = p.DotWarn;
            CacheFeedbackText.Foreground = p.DotGood;

            DiagGpuLbl.Foreground = p.TextSecondary;
            DiagMediaLbl.Foreground = p.TextSecondary;
            DiagNetLbl.Foreground = p.TextSecondary;
            DiagHotkeyLbl.Foreground = p.TextSecondary;
            DiagExpandHotkeyLbl.Foreground = p.TextSecondary;
            DiagResetHotkeyLbl.Foreground = p.TextSecondary;

            SepAppearance.Fill = p.DividerBrush;
            SepBehavior.Fill = p.DividerBrush;
            SepMusic.Fill = p.DividerBrush;
            SepWeather.Fill = p.DividerBrush;
            SepAdvisor.Fill = p.DividerBrush;
            SepAdv.Fill = p.DividerBrush;

            UpdateTabButtonStyle(NavAppearanceBtn, _activeTabIndex == 0);
            UpdateTabButtonStyle(NavBehaviorBtn, _activeTabIndex == 1);
            UpdateTabButtonStyle(NavModulesBtn, _activeTabIndex == 2);
            UpdateTabButtonStyle(NavAdvancedBtn, _activeTabIndex == 3);
        }

        private void PopulateControls()
        {
            ModeCombo.SelectedIndex = _settings.IsExpanded ? 1 : 0;
            ThemeCombo.SelectedIndex = (int)_settings.Theme;
            ScaleCombo.SelectedIndex = ScaleToIndex(_settings.WidgetScale);
            CalendarModeCombo.SelectedIndex = (int)_settings.CalendarMode;
            OpacitySlider.Value = _settings.Opacity;
            OpacityPctText.Text = string.Format("{0:F0}%", _settings.Opacity * 100.0);
            PersonalityCheck.IsChecked = _settings.Modules.ShowPersonality;

            LayerCombo.SelectedIndex = (int)_settings.LayerMode;
            CadenceCombo.SelectedIndex = CadenceToIndex(_settings.TelemetryIntervalSeconds);
            ShowHideHotkeyCombo.SelectedIndex = (int)_settings.ShowHideHotkey;
            ExpandHotkeyCombo.SelectedIndex = (int)_settings.ExpandHotkey;
            MediaHotkeyCheck.IsChecked = _settings.EnableMediaHotkey;
            AutoHideFullscreenCheck.IsChecked = _settings.AutoHideFullscreen;
            ClickThroughCheck.IsChecked = _settings.ClickThrough;
            AutoStartCheck.IsChecked = _settings.AutoStartWithWindows;

            MediaSourceCombo.SelectedIndex = (int)_settings.PreferredMediaSource;
            MediaControlsCheck.IsChecked = _settings.ShowMediaControls;
            MediaTimelineCheck.IsChecked = _settings.ShowMediaTimeline;
            MediaExtraCheck.IsChecked = _settings.ShowMediaExtraControls;
            MasterVolCheck.IsChecked = _settings.ShowMasterVolumeInMedia;
            AudioSwitcherCheck.IsChecked = _settings.ShowAudioDeviceSwitcher;
            AlbumArtCheck.IsChecked = _settings.ShowAlbumArt;
            MediaInCompactCheck.IsChecked = _settings.ShowMediaInCompact;
            HideMediaIdleCheck.IsChecked = _settings.HideMediaWhenIdle;

            ModWeatherCheck.IsChecked = _settings.Modules.ShowWeather;
            ModMediaCheck.IsChecked = _settings.Modules.ShowNowPlaying;
            ModQuickActionsCheck.IsChecked = _settings.Modules.ShowQuickActions;
            ModCalendarCheck.IsChecked = _settings.Modules.ShowCalendar;
            ModSystemCheck.IsChecked = _settings.Modules.ShowSystem;
            ModProcessesCheck.IsChecked = _settings.Modules.ShowProcesses;
            ModCpuMonitorCheck.IsChecked = _settings.Modules.ShowCpuMonitor;
            ModDevCheck.IsChecked = _settings.Modules.ShowDevActivity;
            ModDevPortsCheck.IsChecked = _settings.EnableDevPorts;
            ModInternetCheck.IsChecked = _settings.Modules.ShowInternet;
            ModFocusTimerCheck.IsChecked = _settings.EnableFocusTimer;
            ModClipboardCheck.IsChecked = _settings.EnableClipboardManager;
            ModScratchpadCheck.IsChecked = _settings.EnableScratchpad;

            FahrenheitCheck.IsChecked = _settings.UseFahrenheit;
            AirQualityCheck.IsChecked = _settings.ShowAirQuality;
            PauseMediaFocusCheck.IsChecked = _settings.PauseMediaOnFocusEnd;
            AwakeDurationCombo.SelectedIndex = AwakeDurationToIndex(_settings.AwakeDurationMinutes);
            ShowPublicIpCheck.IsChecked = _settings.ShowPublicIp;
            NetworkInspectorCheck.IsChecked = _settings.EnableNetworkInspector;
            ReverseDnsCheck.IsChecked = _settings.EnableReverseDnsLookup;
            ShowAllDisksCheck.IsChecked = _settings.ShowAllDisks;
            ShowThermalsCheck.IsChecked = _settings.ShowThermals;

            AdvisorEnableCheck.IsChecked = _settings.EnableBottleneckAdvisor;
            AdvisorRamSlider.Value = _settings.AdvisorRamThresholdPercent;
            AdvisorRamPctText.Text = string.Format("{0}%", _settings.AdvisorRamThresholdPercent);
            AdvisorCpuSlider.Value = _settings.AdvisorCpuThresholdPercent;
            AdvisorCpuPctText.Text = string.Format("{0}%", _settings.AdvisorCpuThresholdPercent);
            _workingIgnoredApps = _settings.AdvisorIgnoredApps != null
                ? new System.Collections.Generic.List<string>(_settings.AdvisorIgnoredApps)
                : new System.Collections.Generic.List<string>();
            _clearSnoozePending = false;
            bool isSnoozed = _settings.AdvisorSnoozedUntilUtcTicks > DateTime.UtcNow.Ticks;
            AdvisorResumeSnoozeBtn.Visibility = isSnoozed ? Visibility.Visible : Visibility.Collapsed;
            RenderIgnoredAppsList();

            CpuCountCombo.SelectedIndex = CpuCountToIndex(_settings.CpuMonitorCount);
            CpuIntervalCombo.SelectedIndex = CpuIntervalToIndex(_settings.CpuMonitorIntervalSeconds);
            ClipboardLimitCombo.SelectedIndex = ClipboardLimitToIndex(_settings.ClipboardMaxItems);
            PersistClipboardCheck.IsChecked = _settings.PersistClipboardHistory;

            string expandHotkeyLabel = Pebble.UI.MainWindow.FormatExpandHotkeyLabel(_settings.ExpandHotkey);
            ExpandShortcutVal.Text = expandHotkeyLabel;
            ConfigPathHint.Text = string.Format("{0} · {1} · Ctrl+Alt+R",
                Pebble.UI.MainWindow.FormatHotkeyLabel(_settings.ShowHideHotkey), expandHotkeyLabel);
            if (_settingsService.IsDisabledInTaskManagerStartup())
            {
                StartupNoteText.Text = "Startup is currently disabled in Windows Task Manager (Startup tab). Saving ON re-enables it.";
                StartupNoteText.Visibility = Visibility.Visible;
            }
            else
            {
                StartupNoteText.Visibility = Visibility.Collapsed;
            }

            if (!_mainWindow.ShowHideHotkeyRegistered || !_mainWindow.ExpandHotkeyRegistered || !_mainWindow.ResetHotkeyRegistered)
            {
                System.Collections.Generic.List<string> issues = new System.Collections.Generic.List<string>();
                if (!_mainWindow.ShowHideHotkeyRegistered)
                {
                    issues.Add("Show/Hide hotkey is claimed by another app — pick another preset.");
                }
                if (!_mainWindow.ExpandHotkeyRegistered)
                {
                    issues.Add("Expand/Collapse hotkey is claimed by another app — pick another preset.");
                }
                if (!_mainWindow.ResetHotkeyRegistered)
                {
                    issues.Add("Ctrl + Alt + R is claimed by another app; you can still reset from the tray menu.");
                }
                HotkeyStatusText.Text = string.Join(" ", issues);
                HotkeyStatusText.Visibility = Visibility.Visible;
            }
            else
            {
                HotkeyStatusText.Visibility = Visibility.Collapsed;
            }

            RefreshDiagnosticsDisplay();
        }

        private void RefreshDiagnosticsDisplay()
        {
            DiagGpuVal.Text = _mainWindow.ActiveGpuBackend;
            DiagMediaVal.Text = _mainWindow.ActiveSessionsDiagnostic;
            DiagNetVal.Text = _mainWindow.LastNetProbeMethod;
            DiagHotkeyVal.Text = _mainWindow.ShowHideHotkeyRegistered ? "Active" : "Conflict";
            DiagHotkeyVal.Foreground = _mainWindow.ShowHideHotkeyRegistered ? _palette.DotGood : _palette.DotWarn;
            DiagExpandHotkeyVal.Text = _mainWindow.ExpandHotkeyRegistered
                ? string.Format("Active ({0})", Pebble.UI.MainWindow.FormatExpandHotkeyLabel(_settings.ExpandHotkey))
                : "Conflict";
            DiagExpandHotkeyVal.Foreground = _mainWindow.ExpandHotkeyRegistered ? _palette.DotGood : _palette.DotWarn;
            DiagResetHotkeyVal.Text = _mainWindow.ResetHotkeyRegistered ? "Active (Ctrl+Alt+R)" : "Conflict";
            DiagResetHotkeyVal.Foreground = _mainWindow.ResetHotkeyRegistered ? _palette.DotGood : _palette.DotWarn;
        }

        private static int ScaleToIndex(double scale)
        {
            if (scale < 0.95) return 0;
            if (scale > 1.20) return 3;
            if (scale > 1.07) return 2;
            return 1;
        }

        private static double IndexToScale(int index)
        {
            switch (index)
            {
                case 0: return 0.90;
                case 2: return 1.15;
                case 3: return 1.25;
                default: return 1.0;
            }
        }

        private static int CadenceToIndex(int secs)
        {
            if (secs <= 1) return 0;
            if (secs >= 4) return 2;
            return 1;
        }

        private static int IndexToCadence(int index)
        {
            switch (index)
            {
                case 0: return 1;
                case 2: return 4;
                default: return 2;
            }
        }

        private void NavAppearanceBtn_Click(object sender, RoutedEventArgs e) { SelectTab(0); }
        private void NavBehaviorBtn_Click(object sender, RoutedEventArgs e) { SelectTab(1); }
        private void NavModulesBtn_Click(object sender, RoutedEventArgs e) { SelectTab(2); }
        private void NavAdvancedBtn_Click(object sender, RoutedEventArgs e) { RefreshDiagnosticsDisplay(); SelectTab(3); }

        private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (OpacityPctText != null)
            {
                OpacityPctText.Text = string.Format("{0:F0}%", e.NewValue * 100.0);
            }
        }

        private void AdvisorRamSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (AdvisorRamPctText != null)
            {
                AdvisorRamPctText.Text = string.Format("{0:F0}%", e.NewValue);
            }
        }

        private void AdvisorCpuSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (AdvisorCpuPctText != null)
            {
                AdvisorCpuPctText.Text = string.Format("{0:F0}%", e.NewValue);
            }
        }

        private void RenderIgnoredAppsList()
        {
            if (AdvisorIgnoredWrap == null) return;
            AdvisorIgnoredWrap.Children.Clear();
            bool hasAny = _workingIgnoredApps != null && _workingIgnoredApps.Count > 0;
            AdvisorIgnoredEmptyText.Visibility = hasAny ? Visibility.Collapsed : Visibility.Visible;
            AdvisorClearIgnoredBtn.IsEnabled = hasAny;

            if (!hasAny) return;

            for (int i = 0; i < _workingIgnoredApps.Count; i++)
            {
                string appName = _workingIgnoredApps[i];
                int capturedIdx = i;

                Button chip = new Button
                {
                    Content = appName + "  ×",
                    Padding = new Thickness(9, 3, 9, 3),
                    Margin = new Thickness(0, 0, 6, 6),
                    FontSize = 11,
                    ToolTip = "Remove " + appName + " from ignore list"
                };
                chip.Click += delegate
                {
                    if (capturedIdx >= 0 && capturedIdx < _workingIgnoredApps.Count)
                    {
                        _workingIgnoredApps.RemoveAt(capturedIdx);
                        RenderIgnoredAppsList();
                    }
                };
                AdvisorIgnoredWrap.Children.Add(chip);
            }
        }

        private void AdvisorClearIgnoredBtn_Click(object sender, RoutedEventArgs e)
        {
            _workingIgnoredApps.Clear();
            RenderIgnoredAppsList();
        }

        private void AdvisorResumeSnoozeBtn_Click(object sender, RoutedEventArgs e)
        {
            _clearSnoozePending = true;
            AdvisorResumeSnoozeBtn.Visibility = Visibility.Collapsed;
        }

        private static int AwakeDurationToIndex(int minutes)
        {
            if (minutes == 30) return 0;
            if (minutes == 120) return 2;
            if (minutes == 0) return 3;
            return 1;
        }

        private static int IndexToAwakeDuration(int index)
        {
            switch (index)
            {
                case 0: return 30;
                case 2: return 120;
                case 3: return 0;
                default: return 60;
            }
        }

        private static int CpuCountToIndex(int count)
        {
            if (count <= 4) return 0;
            if (count <= 6) return 1;
            if (count <= 10) return 2;
            return 3;
        }

        private static int IndexToCpuCount(int idx)
        {
            switch (idx)
            {
                case 0: return 4;
                case 2: return 10;
                case 3: return 15;
                default: return 6;
            }
        }

        private static int CpuIntervalToIndex(int secs)
        {
            if (secs <= 2) return 0;
            if (secs >= 5) return 2;
            return 1;
        }

        private static int IndexToCpuInterval(int idx)
        {
            switch (idx)
            {
                case 0: return 2;
                case 2: return 5;
                default: return 3;
            }
        }

        private static int ClipboardLimitToIndex(int limit)
        {
            if (limit <= 25) return 0;
            if (limit <= 50) return 1;
            if (limit <= 100) return 2;
            return 3;
        }

        private static int IndexToClipboardLimit(int idx)
        {
            switch (idx)
            {
                case 0: return 25;
                case 2: return 100;
                case 3: return 200;
                default: return 50;
            }
        }

        private void SnapTopRightBtn_Click(object sender, RoutedEventArgs e)
        {
            _mainWindow.SnapToCorner(true);
        }

        private void SnapBottomRightBtn_Click(object sender, RoutedEventArgs e)
        {
            _mainWindow.SnapToCorner(false);
        }

        private void PrimaryMonitorBtn_Click(object sender, RoutedEventArgs e)
        {
            _mainWindow.ResetPosition();
        }

        private async void ClearCacheBtn_Click(object sender, RoutedEventArgs e)
        {
            _mainWindow.ClearCaches();
            await _mainWindow.ForceRefreshAllAsync();
            RefreshDiagnosticsDisplay();
            CacheFeedbackText.Text = "Weather and artwork caches cleared and refreshed.";
            CacheFeedbackText.Visibility = Visibility.Visible;
        }

        private void OpenConfigBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                System.IO.Directory.CreateDirectory(_settingsService.AppDataFolder);
                Process.Start(new ProcessStartInfo { FileName = _settingsService.AppDataFolder, UseShellExecute = true });
            }
            catch
            {
            }
        }

        private void CancelBtn_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void SaveBtn_Click(object sender, RoutedEventArgs e)
        {
            _settings.Left = _mainWindow.Left;
            _settings.Top = _mainWindow.Top;
            _settings.HasSavedPosition = _mainWindow.CurrentSettings.HasSavedPosition;

            _settings.IsExpanded = ModeCombo.SelectedIndex == 1;
            _settings.Theme = (ThemePreference)Math.Max(0, ThemeCombo.SelectedIndex);
            _settings.WidgetScale = IndexToScale(ScaleCombo.SelectedIndex);
            _settings.CalendarMode = (CalendarDisplayMode)Math.Max(0, CalendarModeCombo.SelectedIndex);
            _settings.Opacity = OpacitySlider.Value;

            _settings.LayerMode = (WindowLayerMode)Math.Max(0, LayerCombo.SelectedIndex);
            _settings.TelemetryIntervalSeconds = IndexToCadence(CadenceCombo.SelectedIndex);
            _settings.ShowHideHotkey = (ShowHideHotkeyPreset)Math.Max(0, ShowHideHotkeyCombo.SelectedIndex);
            _settings.ExpandHotkey = (ExpandHotkeyPreset)Math.Max(0, ExpandHotkeyCombo.SelectedIndex);
            _settings.EnableMediaHotkey = MediaHotkeyCheck.IsChecked == true;
            _settings.AutoHideFullscreen = AutoHideFullscreenCheck.IsChecked == true;
            _settings.ClickThrough = ClickThroughCheck.IsChecked == true;
            _settings.AutoStartWithWindows = AutoStartCheck.IsChecked == true;

            _settings.PreferredMediaSource = (MediaSourcePreference)Math.Max(0, MediaSourceCombo.SelectedIndex);
            _settings.ShowMediaControls = MediaControlsCheck.IsChecked == true;
            _settings.ShowMediaTimeline = MediaTimelineCheck.IsChecked == true;
            _settings.ShowMediaExtraControls = MediaExtraCheck.IsChecked == true;
            _settings.ShowMasterVolumeInMedia = MasterVolCheck.IsChecked == true;
            _settings.ShowAudioDeviceSwitcher = AudioSwitcherCheck.IsChecked == true;
            _settings.ShowAlbumArt = AlbumArtCheck.IsChecked == true;
            _settings.ShowMediaInCompact = MediaInCompactCheck.IsChecked == true;
            _settings.HideMediaWhenIdle = HideMediaIdleCheck.IsChecked == true;

            _settings.Modules.ShowPersonality = PersonalityCheck.IsChecked == true;
            _settings.Modules.ShowWeather = ModWeatherCheck.IsChecked == true;
            _settings.Modules.ShowNowPlaying = ModMediaCheck.IsChecked == true;
            _settings.Modules.ShowQuickActions = ModQuickActionsCheck.IsChecked == true;
            _settings.Modules.ShowCalendar = ModCalendarCheck.IsChecked == true;
            _settings.Modules.ShowSystem = ModSystemCheck.IsChecked == true;
            _settings.Modules.ShowProcesses = ModProcessesCheck.IsChecked == true;
            _settings.Modules.ShowCpuMonitor = ModCpuMonitorCheck.IsChecked == true;
            _settings.Modules.ShowDevActivity = ModDevCheck.IsChecked == true;
            _settings.EnableDevPorts = ModDevPortsCheck.IsChecked == true;
            _settings.Modules.ShowInternet = ModInternetCheck.IsChecked == true;
            _settings.EnableFocusTimer = ModFocusTimerCheck.IsChecked == true;
            _settings.EnableClipboardManager = ModClipboardCheck.IsChecked == true;
            _settings.EnableScratchpad = ModScratchpadCheck.IsChecked == true;

            _settings.UseFahrenheit = FahrenheitCheck.IsChecked == true;
            _settings.ShowAirQuality = AirQualityCheck.IsChecked == true;
            _settings.PauseMediaOnFocusEnd = PauseMediaFocusCheck.IsChecked == true;
            _settings.AwakeDurationMinutes = IndexToAwakeDuration(AwakeDurationCombo.SelectedIndex);
            _settings.ShowPublicIp = ShowPublicIpCheck.IsChecked == true;
            _settings.EnableNetworkInspector = NetworkInspectorCheck.IsChecked == true;
            _settings.EnableReverseDnsLookup = ReverseDnsCheck.IsChecked == true;
            _settings.ShowAllDisks = ShowAllDisksCheck.IsChecked == true;
            _settings.ShowThermals = ShowThermalsCheck.IsChecked == true;
            _settings.EnableBottleneckAdvisor = AdvisorEnableCheck.IsChecked == true;
            _settings.AdvisorRamThresholdPercent = (int)Math.Round(AdvisorRamSlider.Value);
            _settings.AdvisorCpuThresholdPercent = (int)Math.Round(AdvisorCpuSlider.Value);
            _settings.AdvisorIgnoredApps = new System.Collections.Generic.List<string>(_workingIgnoredApps);
            if (_clearSnoozePending)
            {
                _settings.AdvisorSnoozedUntilUtcTicks = 0;
            }
            _settings.CpuMonitorCount = IndexToCpuCount(CpuCountCombo.SelectedIndex);
            _settings.CpuMonitorIntervalSeconds = IndexToCpuInterval(CpuIntervalCombo.SelectedIndex);
            _settings.ClipboardMaxItems = IndexToClipboardLimit(ClipboardLimitCombo.SelectedIndex);
            _settings.PersistClipboardHistory = PersistClipboardCheck.IsChecked == true;

            _settingsService.SetAutoStart(_settings.AutoStartWithWindows);
            _settingsService.SaveSettings(_settings);

            _mainWindow.ApplySettings(_settings, true);
            Close();
        }
    }
}
