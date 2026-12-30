using System;
using System.IO;
using System.Text;

namespace Pebble.Services
{
    public static class AppLogger
    {
        private const long MaxLogBytes = 256 * 1024;
        private static readonly object Sync = new object();
        private static string _logPath;

        public static void Initialize(string appDataFolder)
        {
            try
            {
                if (!string.IsNullOrEmpty(appDataFolder))
                {
                    Directory.CreateDirectory(appDataFolder);
                    _logPath = Path.Combine(appDataFolder, "pebble.log");
                }
            }
            catch
            {
            }
        }

        public static void Warn(string scope, string message)
        {
            Write("WARN", scope, message, null);
        }

        public static void Error(string scope, string message, Exception ex)
        {
            Write("ERROR", scope, message, ex);
        }

        private static void Write(string level, string scope, string message, Exception ex)
        {
            string path = _logPath;
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            try
            {
                lock (Sync)
                {
                    try
                    {
                        FileInfo fi = new FileInfo(path);
                        if (fi.Exists && fi.Length > MaxLogBytes)
                        {
                            string oldPath = path + ".old";
                            if (File.Exists(oldPath))
                            {
                                File.Delete(oldPath);
                            }
                            File.Move(path, oldPath);
                        }
                    }
                    catch
                    {
                    }

                    StringBuilder sb = new StringBuilder();
                    sb.Append(DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"))
                      .Append(" [").Append(level).Append("] ")
                      .Append('[').Append(scope ?? "App").Append("] ")
                      .Append(message ?? string.Empty);

                    if (ex != null)
                    {
                        sb.Append(" | ").Append(ex.GetType().Name).Append(": ").Append(ex.Message);
                    }
                    sb.AppendLine();

                    File.AppendAllText(path, sb.ToString(), Encoding.UTF8);
                }
            }
            catch
            {
            }
        }
    }
}
