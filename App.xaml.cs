using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Net;
using System.Threading;
using System.Windows;
using Pebble.Interop;
using Pebble.Models;
using Pebble.Services;
using Pebble.UI;
using Forms = System.Windows.Forms;

namespace Pebble
{
    public partial class App : Application
    {
        static App()
        {
            // Keep SoftwareOnly: measured against RenderMode.Default on this Optimus laptop with
            // AllowsTransparency="True" (WS_EX_LAYERED), hardware rendering was slower and heavier:
            //   Startup: 495ms -> 1368ms (+176%) | CPU (1-core): 6.86% -> 18.83% (+175%)
            //   Private Bytes: 117MB -> 213MB (+82%) | Threads: 34 -> 50 (+47%)
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        }

        private Mutex _instanceMutex;
        private Forms.NotifyIcon _trayIcon;
        private Icon _trayIconHandle;
        private SettingsService _settingsService;
        private MainWindow _mainWindow;
        private SettingsWindow _settingsWindow;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            ServicePointManager.SecurityProtocol =
                SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;

            DispatcherUnhandledException += delegate(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs args)
            {
                AppLogger.Error("Dispatcher", "Unhandled UI exception", args.Exception);
                args.Handled = true;
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs args)
            {
                Exception ex = args.ExceptionObject as Exception;
                AppLogger.Error("AppDomain", "Unhandled domain exception (terminating=" + args.IsTerminating + ")", ex);
            };

            bool quietStartup = false;
            if (e != null && e.Args != null)
            {
                for (int i = 0; i < e.Args.Length; i++)
                {
                    if (string.Equals(e.Args[i], "--startup", StringComparison.OrdinalIgnoreCase))
                    {
                        quietStartup = true;
                        break;
                    }
                }
            }

            bool createdNew;
            _instanceMutex = new Mutex(true, "PebbleDesktopCompanion_SingleInstance_Mutex", out createdNew);
            if (!createdNew)
            {
                if (!quietStartup)
                {
                    MessageBox.Show("Pebble is already running in your system tray.", "Pebble", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                Shutdown();
                return;
            }

            _settingsService = new SettingsService();
            AppSettings settings = _settingsService.LoadSettings();

            _mainWindow = new MainWindow(_settingsService, settings);
            _mainWindow.SettingsRequested += OpenSettings;
            _mainWindow.WidgetStateChanged += RebuildTrayMenu;

            CreateTrayIcon();
            _mainWindow.Show();
        }

        private void CreateTrayIcon()
        {
            _trayIcon = new Forms.NotifyIcon();
            _trayIconHandle = CreatePebbleTrayIcon();
            _trayIcon.Icon = _trayIconHandle;
            _trayIcon.Visible = true;
            _trayIcon.DoubleClick += delegate { _mainWindow.ToggleWidgetVisibility(); };
            RebuildTrayMenu();
        }

        private void RebuildTrayMenu()
        {
            if (_trayIcon == null || _mainWindow == null)
            {
                return;
            }

            AppSettings s = _mainWindow.CurrentSettings;
            string hotkeyLabel = Pebble.UI.MainWindow.FormatHotkeyLabel(s.ShowHideHotkey);
            _trayIcon.Text = s.ClickThrough
                ? "Pebble (Click-Through ON · Ctrl+Shift+P)"
                : ("Pebble · " + hotkeyLabel);

            Forms.ContextMenuStrip oldMenu = _trayIcon.ContextMenuStrip;
            Forms.ContextMenuStrip menu = new Forms.ContextMenuStrip();

            Forms.ToolStripMenuItem showHideItem = new Forms.ToolStripMenuItem(_mainWindow.IsVisible ? "Hide Pebble" : "Show Pebble");
            showHideItem.ShortcutKeyDisplayString = hotkeyLabel;
            showHideItem.Click += delegate { _mainWindow.ToggleWidgetVisibility(); };
            menu.Items.Add(showHideItem);

            Forms.ToolStripMenuItem toggleExpand = new Forms.ToolStripMenuItem(s.IsExpanded ? "Compact View" : "Expand Widget");
            toggleExpand.ShortcutKeyDisplayString = Pebble.UI.MainWindow.FormatExpandHotkeyLabel(s.ExpandHotkey);
            toggleExpand.Click += delegate { _mainWindow.ToggleExpanded(); };
            menu.Items.Add(toggleExpand);

            Forms.ToolStripMenuItem clickThrough = new Forms.ToolStripMenuItem("Click-Through");
            clickThrough.ShortcutKeyDisplayString = "Ctrl+Shift+P";
            clickThrough.Checked = s.ClickThrough;
            clickThrough.Click += delegate { _mainWindow.ToggleClickThrough(); };
            menu.Items.Add(clickThrough);

            Forms.ToolStripMenuItem layerMenu = new Forms.ToolStripMenuItem("Placement");
            AddTrayLayer(layerMenu, "Always on Desktop", WindowLayerMode.Desktop, s.LayerMode);
            AddTrayLayer(layerMenu, "Floating (Standard)", WindowLayerMode.Floating, s.LayerMode);
            AddTrayLayer(layerMenu, "Always on Top", WindowLayerMode.AlwaysOnTop, s.LayerMode);
            menu.Items.Add(layerMenu);

            Forms.ToolStripMenuItem themeMenu = new Forms.ToolStripMenuItem("Theme");
            AddTrayTheme(themeMenu, "Match Windows", ThemePreference.System, s.Theme);
            AddTrayTheme(themeMenu, "Light (Paper)", ThemePreference.Light, s.Theme);
            AddTrayTheme(themeMenu, "Dark (Slate)", ThemePreference.Dark, s.Theme);
            menu.Items.Add(themeMenu);

            Forms.ToolStripMenuItem awakeMenu = new Forms.ToolStripMenuItem("Stay Awake");
            AddTrayAwakeMode(awakeMenu, "Off", AwakeModePreference.Off, s.AwakeMode);
            AddTrayAwakeMode(awakeMenu, "Keep Display Awake", AwakeModePreference.KeepDisplayAwake, s.AwakeMode);
            AddTrayAwakeMode(awakeMenu, "Keep System Awake", AwakeModePreference.KeepSystemAwake, s.AwakeMode);
            awakeMenu.DropDownItems.Add(new Forms.ToolStripSeparator());
            AddTrayAwakeDuration(awakeMenu, "30 minutes", 30, s.AwakeDurationMinutes);
            AddTrayAwakeDuration(awakeMenu, "1 hour", 60, s.AwakeDurationMinutes);
            AddTrayAwakeDuration(awakeMenu, "2 hours", 120, s.AwakeDurationMinutes);
            AddTrayAwakeDuration(awakeMenu, "Indefinite", 0, s.AwakeDurationMinutes);
            menu.Items.Add(awakeMenu);

            Forms.ToolStripMenuItem movePrimary = new Forms.ToolStripMenuItem("Reset Position");
            movePrimary.ShortcutKeyDisplayString = "Ctrl+Alt+R";
            movePrimary.Click += delegate { _mainWindow.ResetPosition(); };
            menu.Items.Add(movePrimary);

            menu.Items.Add(new Forms.ToolStripSeparator());

            Forms.ToolStripMenuItem settingsItem = new Forms.ToolStripMenuItem("Settings…");
            settingsItem.Click += delegate { OpenSettings(); };
            menu.Items.Add(settingsItem);

            menu.Items.Add(new Forms.ToolStripSeparator());

            Forms.ToolStripMenuItem exitItem = new Forms.ToolStripMenuItem("Exit Pebble");
            exitItem.Click += delegate { Shutdown(); };
            menu.Items.Add(exitItem);

            WidgetMenuHelper.ApplyTrayMenuTheme(menu, ThemeManager.ResolvePalette(s.Theme, s.Opacity));

            _trayIcon.ContextMenuStrip = menu;
            if (oldMenu != null)
            {
                oldMenu.Dispose();
            }
        }

        private void AddTrayLayer(Forms.ToolStripMenuItem parent, string text, WindowLayerMode mode, WindowLayerMode current)
        {
            Forms.ToolStripMenuItem item = new Forms.ToolStripMenuItem(text);
            item.Checked = current == mode;
            item.Click += delegate { _mainWindow.SetLayerMode(mode); };
            parent.DropDownItems.Add(item);
        }

        private void AddTrayTheme(Forms.ToolStripMenuItem parent, string text, ThemePreference pref, ThemePreference current)
        {
            Forms.ToolStripMenuItem item = new Forms.ToolStripMenuItem(text);
            item.Checked = current == pref;
            item.Click += delegate { _mainWindow.SetTheme(pref); };
            parent.DropDownItems.Add(item);
        }

        private void AddTrayAwakeMode(Forms.ToolStripMenuItem parent, string text, AwakeModePreference mode, AwakeModePreference current)
        {
            Forms.ToolStripMenuItem item = new Forms.ToolStripMenuItem(text);
            item.Checked = current == mode;
            item.Click += delegate { _mainWindow.SetAwakeMode(mode); };
            parent.DropDownItems.Add(item);
        }

        private void AddTrayAwakeDuration(Forms.ToolStripMenuItem parent, string text, int minutes, int current)
        {
            Forms.ToolStripMenuItem item = new Forms.ToolStripMenuItem(text);
            item.Checked = current == minutes;
            item.Click += delegate { _mainWindow.SetAwakeDuration(minutes); };
            parent.DropDownItems.Add(item);
        }

        private void OpenSettings()
        {
            if (_settingsWindow != null && _settingsWindow.IsLoaded)
            {
                _settingsWindow.Activate();
                return;
            }

            _settingsWindow = new SettingsWindow(_settingsService, _mainWindow);
            _settingsWindow.Closed += delegate { _settingsWindow = null; };
            _settingsWindow.Show();
        }

        private static Icon CreatePebbleTrayIcon()
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                using (SolidBrush bg = new SolidBrush(Color.FromArgb(26, 115, 232)))
                {
                    g.FillEllipse(bg, 3, 5, 26, 22);
                }
                using (SolidBrush dot = new SolidBrush(Color.FromArgb(252, 252, 250)))
                {
                    g.FillEllipse(dot, 10, 12, 5, 5);
                    g.FillEllipse(dot, 18, 12, 4, 4);
                }
                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (Icon temp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)temp.Clone();
                    }
                }
                finally
                {
                    NativeMethods.DestroyIcon(hIcon);
                }
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try
            {
                if (_mainWindow != null) _mainWindow.ResetAwakeOnExit();
                Pebble.Interop.NativeMethods.SetThreadExecutionState(Pebble.Interop.NativeMethods.ES_CONTINUOUS);
            }
            catch
            {
            }
            if (_trayIcon != null)
            {
                if (_trayIcon.ContextMenuStrip != null)
                {
                    _trayIcon.ContextMenuStrip.Dispose();
                }
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
                _trayIcon = null;
            }
            if (_trayIconHandle != null)
            {
                _trayIconHandle.Dispose();
                _trayIconHandle = null;
            }
            if (_instanceMutex != null)
            {
                try { _instanceMutex.ReleaseMutex(); } catch { }
                _instanceMutex.Dispose();
                _instanceMutex = null;
            }
            base.OnExit(e);
        }
    }
}
