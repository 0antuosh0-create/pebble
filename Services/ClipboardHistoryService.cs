using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Pebble.Interop;
using Pebble.Models;

namespace Pebble.Services
{
    public enum ClipboardFilterKind
    {
        All = 0,
        Pinned = 1,
        Text = 2,
        Url = 3,
        Code = 4,
        Multiline = 5
    }

    public class ClipboardHistoryService : IDisposable
    {
        public const int MaxEntryChars = 65536;
        private const int DefaultMaxItems = 50;
        private const int SelfCaptureWindowMs = 800;

        private readonly string _storePath;
        private readonly List<ClipboardEntry> _entries = new List<ClipboardEntry>();
        private readonly DispatcherTimer _saveDebounce;

        private bool _persistEnabled = true;
        private int _maxItems = DefaultMaxItems;
        private bool _hasPendingSave;
        private bool _disposed;
        private IntPtr _hookedHwnd = IntPtr.Zero;

        private string _lastSelfCopiedContent;
        private DateTime _lastSelfCopyUtc = DateTime.MinValue;
        private bool _captureInFlight;
        private bool _capturePending;

        public event Action HistoryChanged;

        public int TotalCount
        {
            get { return _entries.Count; }
        }

        public int PinnedCount
        {
            get
            {
                int c = 0;
                for (int i = 0; i < _entries.Count; i++)
                {
                    if (_entries[i].IsPinned) c++;
                }
                return c;
            }
        }

        public string StorePath
        {
            get { return _storePath; }
        }

        public ClipboardHistoryService(string appDataFolder, int maxItems, bool persistEnabled)
        {
            _storePath = Path.Combine(appDataFolder, "clipboard_history.json");
            _maxItems = ClampMaxItems(maxItems);
            _persistEnabled = persistEnabled;

            _saveDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            _saveDebounce.Tick += delegate
            {
                _saveDebounce.Stop();
                FlushSave();
            };

            if (_persistEnabled)
            {
                LoadFromDisk();
            }
        }

        private static int ClampMaxItems(int value)
        {
            if (value < 10) return 10;
            if (value > 200) return 200;
            return value;
        }

        public void Configure(int maxItems, bool persistEnabled)
        {
            bool trimNeeded = false;
            int clamped = ClampMaxItems(maxItems);
            if (clamped != _maxItems)
            {
                _maxItems = clamped;
                trimNeeded = true;
            }

            bool wasPersist = _persistEnabled;
            _persistEnabled = persistEnabled;

            if (trimNeeded)
            {
                TrimUnpinnedToLimit();
                NotifyChanged();
            }

            if (_persistEnabled && !wasPersist)
            {
                ScheduleSave();
            }
            else if (!_persistEnabled)
            {
                _hasPendingSave = false;
                _saveDebounce.Stop();
            }
        }

        public void AttachListener(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || _hookedHwnd == hwnd) return;
            DetachListener();
            try
            {
                if (NativeMethods.AddClipboardFormatListener(hwnd))
                {
                    _hookedHwnd = hwnd;
                }
            }
            catch (Exception ex)
            {
                AppLogger.Warn("Clipboard", "AddClipboardFormatListener failed: " + ex.Message);
            }
        }

        public void DetachListener()
        {
            if (_hookedHwnd == IntPtr.Zero) return;
            try
            {
                NativeMethods.RemoveClipboardFormatListener(_hookedHwnd);
            }
            catch
            {
            }
            _hookedHwnd = IntPtr.Zero;
        }

        public async Task OnClipboardUpdateAsync()
        {
            if (_disposed)
            {
                return;
            }
            if (_captureInFlight)
            {
                _capturePending = true;
                return;
            }

            _captureInFlight = true;
            try
            {
                do
                {
                    _capturePending = false;
                    string text = await ReadClipboardTextWithRetryAsync();
                    if (!string.IsNullOrEmpty(text))
                    {
                        RecordText(text, DateTime.UtcNow);
                    }
                }
                while (_capturePending && !_disposed);
            }
            finally
            {
                _captureInFlight = false;
                _capturePending = false;
            }
        }

        private static async Task<string> ReadClipboardTextWithRetryAsync()
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                bool locked = false;
                try
                {
                    if (!Clipboard.ContainsText())
                    {
                        return null;
                    }
                    return Clipboard.GetText();
                }
                catch (COMException)
                {
                    locked = true;
                }
                catch (Exception)
                {
                    return null;
                }

                if (locked && attempt < 2)
                {
                    await Task.Delay(30);
                }
            }
            return null;
        }

        public bool RecordText(string rawText, DateTime utcNow)
        {
            if (string.IsNullOrWhiteSpace(rawText))
            {
                return false;
            }

            string normalized = rawText.Length > MaxEntryChars
                ? rawText.Substring(0, MaxEntryChars)
                : rawText;

            // Ignore self-initiated copy within brief window to avoid duplicate churn
            if (_lastSelfCopiedContent != null &&
                (utcNow - _lastSelfCopyUtc).TotalMilliseconds <= SelfCaptureWindowMs &&
                string.Equals(normalized, _lastSelfCopiedContent, StringComparison.Ordinal))
            {
                _lastSelfCopiedContent = null;
                return false;
            }

            // Deduplicate consecutive identical entries (update timestamp only)
            if (_entries.Count > 0 && string.Equals(_entries[0].Content, normalized, StringComparison.Ordinal))
            {
                _entries[0].TimestampUtcTicks = utcNow.Ticks;
                ScheduleSave();
                NotifyChanged();
                return false;
            }

            ClipboardEntry entry = new ClipboardEntry
            {
                Id = Guid.NewGuid().ToString("N"),
                Content = normalized,
                Kind = ClassifyContent(normalized),
                TimestampUtcTicks = utcNow.Ticks,
                IsPinned = false,
                CharCount = rawText.Length,
                LineCount = CountLines(normalized)
            };

            _entries.Insert(0, entry);
            TrimUnpinnedToLimit();
            ScheduleSave();
            NotifyChanged();
            return true;
        }

        private void TrimUnpinnedToLimit()
        {
            while (_entries.Count > _maxItems)
            {
                int removeIdx = -1;
                for (int i = _entries.Count - 1; i >= 0; i--)
                {
                    if (!_entries[i].IsPinned)
                    {
                        removeIdx = i;
                        break;
                    }
                }
                if (removeIdx < 0)
                {
                    // All entries are pinned; respect hard ceiling of 2x limit only to avoid unbounded memory
                    if (_entries.Count > _maxItems * 2)
                    {
                        _entries.RemoveAt(_entries.Count - 1);
                    }
                    else
                    {
                        break;
                    }
                }
                else
                {
                    _entries.RemoveAt(removeIdx);
                }
            }
        }

        public List<ClipboardEntry> QueryEntries(string searchQuery, ClipboardFilterKind filter)
        {
            string q = (searchQuery ?? string.Empty).Trim();
            bool hasQuery = q.Length > 0;
            List<ClipboardEntry> pinned = new List<ClipboardEntry>();
            List<ClipboardEntry> unpinned = new List<ClipboardEntry>();

            for (int i = 0; i < _entries.Count; i++)
            {
                ClipboardEntry e = _entries[i];
                if (!MatchesFilter(e, filter))
                {
                    continue;
                }
                if (hasQuery && e.Content.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                if (e.IsPinned)
                {
                    pinned.Add(e);
                }
                else
                {
                    unpinned.Add(e);
                }
            }

            pinned.AddRange(unpinned);
            return pinned;
        }

        private static bool MatchesFilter(ClipboardEntry e, ClipboardFilterKind filter)
        {
            switch (filter)
            {
                case ClipboardFilterKind.Pinned: return e.IsPinned;
                case ClipboardFilterKind.Text: return e.Kind == ClipboardContentKind.Text;
                case ClipboardFilterKind.Url: return e.Kind == ClipboardContentKind.Url;
                case ClipboardFilterKind.Code: return e.Kind == ClipboardContentKind.Code;
                case ClipboardFilterKind.Multiline: return e.Kind == ClipboardContentKind.Multiline;
                default: return true;
            }
        }

        public bool TogglePin(string id)
        {
            ClipboardEntry entry = FindById(id);
            if (entry == null) return false;
            entry.IsPinned = !entry.IsPinned;
            ScheduleSave();
            NotifyChanged();
            return entry.IsPinned;
        }

        public bool DeleteEntry(string id)
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                if (string.Equals(_entries[i].Id, id, StringComparison.Ordinal))
                {
                    _entries.RemoveAt(i);
                    ScheduleSave();
                    NotifyChanged();
                    return true;
                }
            }
            return false;
        }

        public int ClearUnpinned()
        {
            int removed = 0;
            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                if (!_entries[i].IsPinned)
                {
                    _entries.RemoveAt(i);
                    removed++;
                }
            }
            if (removed > 0)
            {
                ScheduleSave();
                NotifyChanged();
            }
            return removed;
        }

        public bool CopyEntryToClipboard(string id)
        {
            ClipboardEntry entry = FindById(id);
            if (entry == null) return false;
            return SetSystemClipboardSafe(entry.Content);
        }

        public bool SetSystemClipboardSafe(string text)
        {
            if (text == null) return false;
            _lastSelfCopiedContent = text.Length > MaxEntryChars ? text.Substring(0, MaxEntryChars) : text;
            _lastSelfCopyUtc = DateTime.UtcNow;

            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    Clipboard.SetText(text);
                    return true;
                }
                catch (COMException)
                {
                    if (attempt < 2)
                    {
                        System.Threading.Thread.Sleep(20);
                    }
                }
                catch
                {
                    break;
                }
            }

            _lastSelfCopiedContent = null;
            return false;
        }

        private ClipboardEntry FindById(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            for (int i = 0; i < _entries.Count; i++)
            {
                if (string.Equals(_entries[i].Id, id, StringComparison.Ordinal))
                {
                    return _entries[i];
                }
            }
            return null;
        }

        public static ClipboardContentKind ClassifyContent(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return ClipboardContentKind.Text;
            }

            string trimmed = text.Trim();
            bool hasNewline = trimmed.IndexOf('\n') >= 0 || trimmed.IndexOf('\r') >= 0;

            if (!hasNewline && LooksLikeUrl(trimmed))
            {
                return ClipboardContentKind.Url;
            }

            if (LooksLikeCode(trimmed, hasNewline))
            {
                return ClipboardContentKind.Code;
            }

            if (hasNewline)
            {
                return ClipboardContentKind.Multiline;
            }

            return ClipboardContentKind.Text;
        }

        private static bool LooksLikeUrl(string trimmed)
        {
            if (trimmed.Length < 8 || trimmed.Length > 2048 || trimmed.IndexOf(' ') >= 0)
            {
                return false;
            }
            if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase))
            {
                Uri uri;
                return Uri.TryCreate(trimmed, UriKind.Absolute, out uri);
            }
            if (trimmed.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
            {
                Uri uri;
                return Uri.TryCreate("https://" + trimmed, UriKind.Absolute, out uri) && uri.Host.IndexOf('.') > 0;
            }
            return false;
        }

        private static bool LooksLikeCode(string trimmed, bool hasNewline)
        {
            int score = 0;

            if (trimmed.Contains("=>") || trimmed.Contains("===") || trimmed.Contains("!==") ||
                trimmed.Contains("::") || trimmed.Contains("->") || trimmed.Contains("&&") || trimmed.Contains("||"))
            {
                score += 2;
            }
            if (trimmed.Contains("function ") || trimmed.Contains("const ") || trimmed.Contains("let ") ||
                trimmed.Contains("import ") || trimmed.Contains("export ") || trimmed.Contains("return ") ||
                trimmed.Contains("public class ") || trimmed.Contains("private ") || trimmed.Contains("def ") ||
                trimmed.Contains("SELECT ") || trimmed.Contains("async ") || trimmed.Contains("await ") ||
                trimmed.Contains("npm ") || trimmed.Contains("git ") || trimmed.Contains("dotnet ") ||
                trimmed.Contains("pip ") || trimmed.Contains("curl ") || trimmed.Contains("powershell "))
            {
                score += 2;
            }
            if (trimmed.StartsWith("{") && trimmed.EndsWith("}")) score += 2;
            if (trimmed.StartsWith("<") && trimmed.EndsWith(">") && trimmed.Contains("</")) score += 2;
            if (trimmed.StartsWith("```")) score += 3;

            if (hasNewline)
            {
                if (trimmed.Contains("{\n") || trimmed.Contains("{\r") || trimmed.Contains(";\n") || trimmed.Contains(";\r"))
                {
                    score += 2;
                }
                if (trimmed.Contains("\n    ") || trimmed.Contains("\n\t"))
                {
                    score += 1;
                }
            }
            else if (trimmed.EndsWith(";") && (trimmed.Contains("(") || trimmed.Contains("=")))
            {
                score += 2;
            }

            return score >= 2;
        }

        private static int CountLines(string text)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            int count = 1;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n') count++;
            }
            return count;
        }

        public static string BuildPreview(string content, int maxChars)
        {
            if (string.IsNullOrEmpty(content)) return string.Empty;
            string compact = content.Replace("\r\n", " ↵ ").Replace("\n", " ↵ ").Replace("\r", " ↵ ").Replace("\t", "  ").Trim();
            if (compact.Length <= maxChars) return compact;
            return compact.Substring(0, Math.Max(1, maxChars - 1)) + "…";
        }

        public static string FormatRelativeTimestamp(long utcTicks, DateTime utcNow)
        {
            if (utcTicks <= 0) return string.Empty;
            DateTime dt = new DateTime(utcTicks, DateTimeKind.Utc);
            TimeSpan age = utcNow - dt;
            if (age.TotalSeconds < 45) return "just now";
            if (age.TotalMinutes < 60) return ((int)Math.Floor(age.TotalMinutes)).ToString() + "m ago";
            if (age.TotalHours < 24 && dt.ToLocalTime().Date == utcNow.ToLocalTime().Date)
            {
                return dt.ToLocalTime().ToString("HH:mm");
            }
            return dt.ToLocalTime().ToString("MMM d");
        }

        private void ScheduleSave()
        {
            if (!_persistEnabled || _disposed) return;
            _hasPendingSave = true;
            _saveDebounce.Stop();
            _saveDebounce.Start();
        }

        public void FlushSave()
        {
            if (!_persistEnabled || !_hasPendingSave)
            {
                return;
            }
            _hasPendingSave = false;
            try
            {
                ClipboardStoreData data = new ClipboardStoreData
                {
                    Version = 1,
                    Entries = new List<ClipboardEntry>(_entries)
                };
                string json = JsonHelper.Serialize(data);
                AtomicFileHelper.WriteAllTextAtomic(_storePath, json, true);
            }
            catch (Exception ex)
            {
                AppLogger.Error("Clipboard", "Failed to persist clipboard history", ex);
            }
        }

        private void LoadFromDisk()
        {
            bool recovered;
            string json = AtomicFileHelper.ReadAllTextWithBackup(_storePath, out recovered);
            if (!string.IsNullOrWhiteSpace(json) && TryDeserializeEntries(json))
            {
                if (recovered)
                {
                    AppLogger.Warn("Clipboard", "Recovered clipboard history from backup.");
                    ScheduleSave();
                }
                return;
            }

            string bakPath = _storePath + ".bak";
            if (!recovered && File.Exists(bakPath))
            {
                try
                {
                    string bakJson = File.ReadAllText(bakPath);
                    if (TryDeserializeEntries(bakJson))
                    {
                        AppLogger.Warn("Clipboard", "Recovered clipboard history from .bak after corrupt primary file.");
                        ScheduleSave();
                    }
                }
                catch (Exception ex)
                {
                    AppLogger.Error("Clipboard", "Backup clipboard_history.json.bak read failed.", ex);
                }
            }
        }

        private bool TryDeserializeEntries(string json)
        {
            try
            {
                ClipboardStoreData data = JsonHelper.Deserialize<ClipboardStoreData>(json);
                if (data != null && data.Entries != null)
                {
                    _entries.Clear();
                    for (int i = 0; i < data.Entries.Count; i++)
                    {
                        ClipboardEntry e = data.Entries[i];
                        if (e == null || string.IsNullOrWhiteSpace(e.Content)) continue;
                        if (string.IsNullOrEmpty(e.Id)) e.Id = Guid.NewGuid().ToString("N");
                        if (e.CharCount <= 0) e.CharCount = e.Content.Length;
                        if (e.LineCount <= 0) e.LineCount = CountLines(e.Content);
                        _entries.Add(e);
                    }
                    TrimUnpinnedToLimit();
                    return true;
                }
            }
            catch (Exception ex)
            {
                AppLogger.Error("Clipboard", "Failed to parse clipboard_history.json.", ex);
            }
            return false;
        }

        private void NotifyChanged()
        {
            if (HistoryChanged != null)
            {
                HistoryChanged();
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _saveDebounce.Stop();
            FlushSave();
            DetachListener();
        }
    }
}
