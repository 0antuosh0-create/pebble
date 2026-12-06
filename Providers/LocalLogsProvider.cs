using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Pebble.Models;

namespace Pebble.Providers
{
    public class LocalLogsProvider : IAiUsageProvider
    {
        private static readonly Regex InputTokensRegex = new Regex("\"input_tokens\"\\s*:\\s*(\\d+)", RegexOptions.Compiled);
        private static readonly Regex OutputTokensRegex = new Regex("\"output_tokens\"\\s*:\\s*(\\d+)", RegexOptions.Compiled);

        public string Name
        {
            get { return "Local CLI Logs"; }
        }

        public Task<AiProviderUsage> FetchUsageAsync(LocalAiSecrets secrets, AppSettings settings)
        {
            return Task.Run(delegate
            {
                if (settings == null || !settings.EnableLocalSessionLogScan)
                {
                    return new AiProviderUsage
                    {
                        ProviderName = "Local CLI",
                        State = AiProviderState.NotConfigured,
                        PrimaryMetric = "Disabled",
                        SecondaryMetric = "Log scan off"
                    };
                }

                string userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string claudeDir = Path.Combine(userHome, ".claude", "projects");
                string codexDir = Path.Combine(userHome, ".codex", "sessions");

                long totalTokens = 0;
                int messagesCount = 0;
                int filesScanned = 0;
                DateTime todayLocal = DateTime.Now.Date;

                ScanJsonlFolder(claudeDir, todayLocal, ref totalTokens, ref messagesCount, ref filesScanned);
                ScanJsonlFolder(codexDir, todayLocal, ref totalTokens, ref messagesCount, ref filesScanned);

                if (filesScanned == 0)
                {
                    return new AiProviderUsage
                    {
                        ProviderName = "Local CLI",
                        State = AiProviderState.Offline,
                        PrimaryMetric = "No activity",
                        SecondaryMetric = "No logs today"
                    };
                }

                string tokText = totalTokens >= 1000000
                    ? string.Format(CultureInfo.InvariantCulture, "{0:F2}M tok", totalTokens / 1000000.0)
                    : (totalTokens >= 1000
                        ? string.Format(CultureInfo.InvariantCulture, "{0:F1}k tok", totalTokens / 1000.0)
                        : string.Format("{0} tok", totalTokens));

                return new AiProviderUsage
                {
                    ProviderName = "Local CLI",
                    State = AiProviderState.Connected,
                    PrimaryMetric = tokText + " today",
                    SecondaryMetric = string.Format("{0} turns", messagesCount)
                };
            });
        }

        private static void ScanJsonlFolder(string rootDir, DateTime todayLocal, ref long totalTokens, ref int messagesCount, ref int filesScanned)
        {
            try
            {
                if (!Directory.Exists(rootDir))
                {
                    return;
                }

                IEnumerable<FileInfo> files = new DirectoryInfo(rootDir)
                    .EnumerateFiles("*.jsonl", SearchOption.AllDirectories)
                    .Where(delegate(FileInfo f) { return f.LastWriteTime.Date == todayLocal && f.Length < 10 * 1024 * 1024; })
                    .OrderByDescending(delegate(FileInfo f) { return f.LastWriteTimeUtc; })
                    .Take(10);

                foreach (FileInfo file in files)
                {
                    filesScanned++;
                    using (StreamReader sr = new StreamReader(new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)))
                    {
                        string line;
                        while ((line = sr.ReadLine()) != null)
                        {
                            if (line.IndexOf("\"input_tokens\"", StringComparison.Ordinal) < 0)
                            {
                                continue;
                            }
                            long inp = ExtractInt(InputTokensRegex, line);
                            long outp = ExtractInt(OutputTokensRegex, line);
                            if (inp > 0 || outp > 0)
                            {
                                totalTokens += inp + outp;
                                messagesCount++;
                            }
                        }
                    }
                }
            }
            catch
            {
            }
        }

        private static long ExtractInt(Regex rx, string line)
        {
            Match m = rx.Match(line);
            if (m.Success && m.Groups.Count > 1)
            {
                long v;
                if (long.TryParse(m.Groups[1].Value, out v))
                {
                    return v;
                }
            }
            return 0;
        }
    }
}
