using System;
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
        public string SecretsFilePath { get; private set; }

        public SettingsService()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            AppDataFolder = Path.Combine(localAppData, "Pebble");
            SettingsFilePath = Path.Combine(AppDataFolder, "settings.json");
            SecretsFilePath = Path.Combine(AppDataFolder, "secrets.local.json");
        }

        public AppSettings LoadSettings()
        {
            bool settingsExist = File.Exists(SettingsFilePath);
            if (settingsExist)
            {
                try
                {
                    string json = File.ReadAllText(SettingsFilePath);
                    AppSettings loaded = JsonHelper.Deserialize<AppSettings>(json);
                    if (loaded != null)
                    {
                        if (loaded.Modules == null)
                        {
                            loaded.Modules = new ModuleVisibilitySettings();
                        }
                        if (loaded.Opacity < 0.45 || loaded.Opacity > 1.0)
                        {
                            loaded.Opacity = 0.94;
                        }
                        if (loaded.WidgetScale < 0.85 || loaded.WidgetScale > 1.35)
                        {
                            loaded.WidgetScale = 1.0;
                        }
                        if (loaded.TelemetryIntervalSeconds != 1 && loaded.TelemetryIntervalSeconds != 2 && loaded.TelemetryIntervalSeconds != 4)
                        {
                            loaded.TelemetryIntervalSeconds = 2;
                        }
                        if (loaded.ProcessCount < 2 || loaded.ProcessCount > 10)
                        {
                            loaded.ProcessCount = 4;
                        }
                        loaded.AutoStartWithWindows = IsAutoStartEnabled();
                        return loaded;
                    }
                }
                catch
                {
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

        public void SaveSettings(AppSettings settings)
        {
            try
            {
                Directory.CreateDirectory(AppDataFolder);
                string json = JsonHelper.Serialize(settings);
                File.WriteAllText(SettingsFilePath, json);
            }
            catch
            {
            }
        }

        public LocalAiSecrets LoadSecrets()
        {
            LocalAiSecrets secrets = new LocalAiSecrets();
            try
            {
                if (File.Exists(SecretsFilePath))
                {
                    string json = File.ReadAllText(SecretsFilePath);
                    LocalAiSecrets parsed = JsonHelper.Deserialize<LocalAiSecrets>(json);
                    if (parsed != null)
                    {
                        secrets = parsed;
                    }
                }
            }
            catch
            {
            }

            if (string.IsNullOrWhiteSpace(secrets.OllamaBaseUrl))
            {
                string envHost = Environment.GetEnvironmentVariable("OLLAMA_HOST");
                secrets.OllamaBaseUrl = string.IsNullOrWhiteSpace(envHost) ? "http://127.0.0.1:11434" : envHost.Trim();
            }

            return secrets;
        }

        public void SaveSecrets(LocalAiSecrets secrets)
        {
            try
            {
                Directory.CreateDirectory(AppDataFolder);
                string json = JsonHelper.Serialize(secrets);
                File.WriteAllText(SecretsFilePath, json);
            }
            catch
            {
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
                        // Windows StartupApproved: 0x02 or 0x06 = Enabled; 0x03 or odd values = Disabled by user/Task Manager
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

                // Keep Windows Task Manager StartupApproved state consistent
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
            catch
            {
            }
        }
    }
}
