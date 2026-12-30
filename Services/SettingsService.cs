using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Microsoft.Win32;
using Pebble.Models;

namespace Pebble.Services
{
    public class SettingsService
    {
        private const string RunRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string StartupApprovedRunPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        private const string RunValueName = "PebbleDesktopCompanion";

        public string AppDataFolder { get; private set; }
        public string SettingsFilePath { get; private set; }

        public SettingsService()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            AppDataFolder = Path.Combine(localAppData, "Pebble");
            SettingsFilePath = Path.Combine(AppDataFolder, "settings.json");
            AppLogger.Initialize(AppDataFolder);
        }

        public SettingsService(string customAppDataFolder)
        {
            AppDataFolder = customAppDataFolder;
            SettingsFilePath = Path.Combine(AppDataFolder, "settings.json");
        }

        public AppSettings LoadSettings()
        {
            bool settingsExist = File.Exists(SettingsFilePath) || File.Exists(SettingsFilePath + ".bak");
            if (settingsExist)
            {
                bool recovered;
                string json = AtomicFileHelper.ReadAllTextWithBackup(SettingsFilePath, out recovered);
                if (!string.IsNullOrWhiteSpace(json))
                {
                    try
                    {
                        AppSettings loaded = JsonHelper.Deserialize<AppSettings>(json);
                        if (loaded != null)
                        {
                            NormalizeSettings(loaded);
                            loaded.AutoStartWithWindows = IsAutoStartEnabled();
                            if (recovered)
                            {
                                AppLogger.Warn("Settings", "Recovered settings.json from backup.");
                                SaveSettings(loaded);
                            }
                            return loaded;
                        }
                    }
                    catch (Exception ex)
                    {
                        AppLogger.Error("Settings", "Failed to parse settings.json; attempting backup.", ex);
                        string bakPath = SettingsFilePath + ".bak";
                        if (!recovered && File.Exists(bakPath))
                        {
                            try
                            {
                                string bakJson = File.ReadAllText(bakPath);
                                AppSettings fromBak = JsonHelper.Deserialize<AppSettings>(bakJson);
                                if (fromBak != null)
                                {
                                    NormalizeSettings(fromBak);
                                    fromBak.AutoStartWithWindows = IsAutoStartEnabled();
                                    SaveSettings(fromBak);
                                    return fromBak;
                                }
                            }
                            catch (Exception bakEx)
                            {
                                AppLogger.Error("Settings", "Backup settings parse also failed.", bakEx);
                            }
                        }
                    }
                }
            }

            // First launch (or unparseable file): default Start with Windows = ON unless user disabled in Task Manager
            AppSettings defaults = new AppSettings();
            if (!settingsExist && !IsDisabledInTaskManagerStartup())
            {
                SetAutoStart(true);
            }
            defaults.AutoStartWithWindows = IsAutoStartEnabled();
            if (!settingsExist)
            {
                SaveSettings(defaults);
            }
            return defaults;
        }

        private static void NormalizeSettings(AppSettings s)
        {
            if (s.Modules == null)
            {
                s.Modules = new ModuleVisibilitySettings();
            }
            if (s.Opacity < 0.45 || s.Opacity > 1.0)
            {
                s.Opacity = 0.94;
            }
            if (s.WidgetScale < 0.85 || s.WidgetScale > 1.35)
            {
                s.WidgetScale = 1.0;
            }
            if (s.TelemetryIntervalSeconds != 1 && s.TelemetryIntervalSeconds != 2 && s.TelemetryIntervalSeconds != 4)
            {
                s.TelemetryIntervalSeconds = 2;
            }
            if (s.ProcessCount < 2 || s.ProcessCount > 10)
            {
                s.ProcessCount = 4;
            }
            if (s.CpuMonitorCount < 3 || s.CpuMonitorCount > 15)
            {
                s.CpuMonitorCount = 6;
            }
            if (s.CpuMonitorIntervalSeconds < 1 || s.CpuMonitorIntervalSeconds > 10)
            {
                s.CpuMonitorIntervalSeconds = 3;
            }
            if (s.ClipboardMaxItems < 10 || s.ClipboardMaxItems > 200)
            {
                s.ClipboardMaxItems = 50;
            }
            if (s.AdvisorRamThresholdPercent < 65 || s.AdvisorRamThresholdPercent > 95)
            {
                s.AdvisorRamThresholdPercent = 85;
            }
            if (s.AdvisorCpuThresholdPercent < 65 || s.AdvisorCpuThresholdPercent > 95)
            {
                s.AdvisorCpuThresholdPercent = 85;
            }
            if (s.AdvisorSingleProcessCpuPercent < 20 || s.AdvisorSingleProcessCpuPercent > 90)
            {
                s.AdvisorSingleProcessCpuPercent = 40;
            }
            if (s.AdvisorGpuVramThresholdPercent < 70 || s.AdvisorGpuVramThresholdPercent > 98)
            {
                s.AdvisorGpuVramThresholdPercent = 90;
            }
            if (s.AdvisorGpuTempThresholdC < 70 || s.AdvisorGpuTempThresholdC > 98)
            {
                s.AdvisorGpuTempThresholdC = 85;
            }
            if (s.AdvisorDiskFreeThresholdGb < 2.0 || s.AdvisorDiskFreeThresholdGb > 50.0)
            {
                s.AdvisorDiskFreeThresholdGb = 10.0;
            }
            if (s.AdvisorSustainedSeconds < 5 || s.AdvisorSustainedSeconds > 60)
            {
                s.AdvisorSustainedSeconds = 15;
            }
            if (s.AdvisorIgnoredApps == null)
            {
                s.AdvisorIgnoredApps = new List<string>();
            }
            if (s.AwakeDurationMinutes != 0 &&
                s.AwakeDurationMinutes != 30 &&
                s.AwakeDurationMinutes != 60 &&
                s.AwakeDurationMinutes != 120)
            {
                s.AwakeDurationMinutes = 60;
            }
        }

        public void SaveSettings(AppSettings settings)
        {
            if (settings == null)
            {
                return;
            }
            try
            {
                string json = JsonHelper.Serialize(settings);
                AtomicFileHelper.WriteAllTextAtomic(SettingsFilePath, json, true);
            }
            catch (Exception ex)
            {
                AppLogger.Error("Settings", "Failed to save settings.json", ex);
            }
        }

        public bool IsRunKeyPresent()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, false))
                {
                    if (key == null) return false;
                    object val = key.GetValue(RunValueName);
                    return val != null && !string.IsNullOrWhiteSpace(val.ToString());
                }
            }
            catch
            {
                return false;
            }
        }

        public bool IsDisabledInTaskManagerStartup()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(StartupApprovedRunPath, false))
                {
                    if (key == null) return false;
                    byte[] data = key.GetValue(RunValueName) as byte[];
                    if (data != null && data.Length >= 1)
                    {
                        return data[0] != 0x02 && data[0] != 0x06;
                    }
                }
            }
            catch
            {
            }
            return false;
        }

        public bool IsAutoStartEnabled()
        {
            return IsRunKeyPresent() && !IsDisabledInTaskManagerStartup();
        }

        public void SetAutoStart(bool enabled)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, true))
                {
                    if (key != null)
                    {
                        if (enabled)
                        {
                            string exePath = Assembly.GetExecutingAssembly().Location;
                            if (!string.IsNullOrEmpty(exePath) && exePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                            {
                                key.SetValue(RunValueName, "\"" + exePath + "\" --startup");
                            }
                        }
                        else
                        {
                            if (key.GetValue(RunValueName) != null)
                            {
                                key.DeleteValue(RunValueName, false);
                            }
                        }
                    }
                }

                using (RegistryKey approved = Registry.CurrentUser.OpenSubKey(StartupApprovedRunPath, true))
                {
                    if (approved != null)
                    {
                        if (enabled)
                        {
                            if (approved.GetValue(RunValueName) != null)
                            {
                                approved.SetValue(RunValueName, new byte[] { 0x02, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary);
                            }
                        }
                        else
                        {
                            if (approved.GetValue(RunValueName) != null)
                            {
                                approved.DeleteValue(RunValueName, false);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                AppLogger.Warn("Settings", "Could not update auto-start registry key: " + ex.Message);
            }
        }
    }
}
