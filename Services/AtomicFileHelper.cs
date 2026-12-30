using System;
using System.IO;
using System.Text;

namespace Pebble.Services
{
    public static class AtomicFileHelper
    {
        public static bool WriteAllTextAtomic(string path, string content, bool keepBackup)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }

            string dir = Path.GetDirectoryName(path);
            string tmpPath = path + ".tmp";
            string bakPath = path + ".bak";

            try
            {
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                byte[] bytes = new UTF8Encoding(false).GetBytes(content ?? string.Empty);
                using (FileStream fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                {
                    fs.Write(bytes, 0, bytes.Length);
                    fs.Flush(true);
                }

                if (File.Exists(path))
                {
                    if (keepBackup)
                    {
                        File.Replace(tmpPath, path, bakPath, true);
                    }
                    else
                    {
                        File.Replace(tmpPath, path, null, true);
                    }
                }
                else
                {
                    File.Move(tmpPath, path);
                }

                return true;
            }
            catch (Exception ex)
            {
                AppLogger.Error("AtomicFile", "Failed atomic write for " + Path.GetFileName(path), ex);
                try
                {
                    if (File.Exists(tmpPath))
                    {
                        File.Delete(tmpPath);
                    }
                }
                catch
                {
                }
                return false;
            }
        }

        public static string ReadAllTextWithBackup(string path, out bool recoveredFromBackup)
        {
            recoveredFromBackup = false;
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }

            if (File.Exists(path))
            {
                try
                {
                    return File.ReadAllText(path, Encoding.UTF8);
                }
                catch (Exception ex)
                {
                    AppLogger.Warn("AtomicFile", "Primary read failed for " + Path.GetFileName(path) + ": " + ex.Message);
                }
            }

            string bakPath = path + ".bak";
            if (File.Exists(bakPath))
            {
                try
                {
                    recoveredFromBackup = true;
                    return File.ReadAllText(bakPath, Encoding.UTF8);
                }
                catch (Exception ex)
                {
                    AppLogger.Warn("AtomicFile", "Backup read failed for " + Path.GetFileName(bakPath) + ": " + ex.Message);
                }
            }

            return null;
        }
    }
}
