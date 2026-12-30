using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Threading;
using Pebble.Models;

namespace Pebble.Services
{
    public enum NoteSaveState
    {
        Saved = 0,
        Saving = 1,
        Error = 2
    }

    public class NotesWorkspaceService : IDisposable
    {
        private readonly string _storePath;
        private readonly string _legacyScratchpadPath;
        private readonly List<NoteItem> _notes = new List<NoteItem>();
        private readonly DispatcherTimer _saveDebounce;

        private string _activeNoteId = string.Empty;
        private bool _hasPendingSave;
        private bool _disposed;

        private NoteItem _lastDeletedNote;
        private int _lastDeletedIndex = -1;

        public NoteSaveState SaveState { get; private set; }
        public DateTime LastSavedUtc { get; private set; }

        public event Action NotesChanged;
        public event Action<NoteSaveState> SaveStateChanged;

        public string StorePath
        {
            get { return _storePath; }
        }

        public string ActiveNoteId
        {
            get { return _activeNoteId; }
        }

        public bool CanUndoDelete
        {
            get { return _lastDeletedNote != null; }
        }

        public NotesWorkspaceService(string appDataFolder)
        {
            _storePath = Path.Combine(appDataFolder, "notes.json");
            _legacyScratchpadPath = Path.Combine(appDataFolder, "scratchpad.md");
            SaveState = NoteSaveState.Saved;

            _saveDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            _saveDebounce.Tick += delegate
            {
                _saveDebounce.Stop();
                FlushSave();
            };

            LoadOrMigrate();
        }

        private void LoadOrMigrate()
        {
            bool hasStore = File.Exists(_storePath) || File.Exists(_storePath + ".bak");
            if (hasStore)
            {
                bool recovered;
                string json = AtomicFileHelper.ReadAllTextWithBackup(_storePath, out recovered);
                bool parsed = !string.IsNullOrWhiteSpace(json) && TryDeserializeNotes(json);

                if (!parsed && !recovered)
                {
                    string bakPath = _storePath + ".bak";
                    if (File.Exists(bakPath))
                    {
                        try
                        {
                            string bakJson = File.ReadAllText(bakPath, Encoding.UTF8);
                            if (TryDeserializeNotes(bakJson))
                            {
                                parsed = true;
                                recovered = true;
                            }
                        }
                        catch (Exception bakEx)
                        {
                            AppLogger.Error("Notes", "Backup notes.json.bak read failed.", bakEx);
                        }
                    }
                }

                if (parsed && recovered)
                {
                    AppLogger.Warn("Notes", "Recovered notes.json from backup.");
                    _hasPendingSave = true;
                    FlushSave();
                }
                else if (!parsed)
                {
                    SaveState = NoteSaveState.Error;
                }
            }
            else if (File.Exists(_legacyScratchpadPath))
            {
                // Non-destructive migration from legacy scratchpad.md (original file kept untouched)
                try
                {
                    string legacyText = File.ReadAllText(_legacyScratchpadPath, Encoding.UTF8);
                    if (!string.IsNullOrWhiteSpace(legacyText))
                    {
                        long now = DateTime.UtcNow.Ticks;
                        NoteItem migrated = new NoteItem
                        {
                            Id = Guid.NewGuid().ToString("N"),
                            Title = DeriveTitle(legacyText, "Imported Scratchpad"),
                            Content = legacyText,
                            IsPinned = true,
                            CreatedAtUtcTicks = now,
                            ModifiedAtUtcTicks = now
                        };
                        _notes.Add(migrated);
                        _activeNoteId = migrated.Id;
                        _hasPendingSave = true;
                        FlushSave();
                    }
                }
                catch (Exception ex)
                {
                    AppLogger.Warn("Notes", "Legacy scratchpad migration failed: " + ex.Message);
                }
            }

            if (_notes.Count == 0)
            {
                NoteItem starter = CreateDefaultNote();
                _notes.Add(starter);
                _activeNoteId = starter.Id;
            }
            else if (FindById(_activeNoteId) == null)
            {
                _activeNoteId = GetSortedNotes(string.Empty)[0].Id;
            }
        }

        private bool TryDeserializeNotes(string json)
        {
            try
            {
                NotesStoreData data = JsonHelper.Deserialize<NotesStoreData>(json);
                if (data != null && data.Notes != null)
                {
                    _notes.Clear();
                    for (int i = 0; i < data.Notes.Count; i++)
                    {
                        NoteItem n = data.Notes[i];
                        if (n == null) continue;
                        if (string.IsNullOrEmpty(n.Id)) n.Id = Guid.NewGuid().ToString("N");
                        if (n.Title == null) n.Title = "Untitled Note";
                        if (n.Content == null) n.Content = string.Empty;
                        _notes.Add(n);
                    }
                    _activeNoteId = data.ActiveNoteId ?? string.Empty;
                    return true;
                }
            }
            catch (Exception ex)
            {
                AppLogger.Error("Notes", "Corrupt notes.json.", ex);
            }
            return false;
        }

        private static NoteItem CreateDefaultNote()
        {
            long now = DateTime.UtcNow.Ticks;
            return new NoteItem
            {
                Id = Guid.NewGuid().ToString("N"),
                Title = "Quick Note",
                Content = string.Empty,
                IsPinned = false,
                CreatedAtUtcTicks = now,
                ModifiedAtUtcTicks = now
            };
        }

        public NoteItem GetActiveNote()
        {
            NoteItem active = FindById(_activeNoteId);
            if (active != null) return active;
            if (_notes.Count == 0)
            {
                NoteItem n = CreateDefaultNote();
                _notes.Add(n);
            }
            _activeNoteId = _notes[0].Id;
            return _notes[0];
        }

        public void SetActiveNote(string id)
        {
            if (string.Equals(_activeNoteId, id, StringComparison.Ordinal)) return;
            if (FindById(id) == null) return;
            FlushSave();
            _activeNoteId = id;
            ScheduleSave();
            NotifyChanged();
        }

        public NoteItem CreateNote(string title, string content)
        {
            FlushSave();
            long now = DateTime.UtcNow.Ticks;
            string finalTitle = string.IsNullOrWhiteSpace(title)
                ? "Untitled Note"
                : title.Trim();

            NoteItem note = new NoteItem
            {
                Id = Guid.NewGuid().ToString("N"),
                Title = finalTitle,
                Content = content ?? string.Empty,
                IsPinned = false,
                CreatedAtUtcTicks = now,
                ModifiedAtUtcTicks = now
            };

            _notes.Insert(0, note);
            _activeNoteId = note.Id;
            ScheduleSave();
            NotifyChanged();
            return note;
        }

        public void UpdateActiveContent(string content)
        {
            NoteItem active = GetActiveNote();
            string next = content ?? string.Empty;
            if (string.Equals(active.Content, next, StringComparison.Ordinal))
            {
                return;
            }
            active.Content = next;
            active.ModifiedAtUtcTicks = DateTime.UtcNow.Ticks;
            ScheduleSave();
        }

        public bool RenameNote(string id, string newTitle)
        {
            NoteItem note = FindById(id);
            if (note == null) return false;
            string cleaned = (newTitle ?? string.Empty).Trim();
            if (cleaned.Length == 0) cleaned = "Untitled Note";
            if (string.Equals(note.Title, cleaned, StringComparison.Ordinal)) return false;
            note.Title = cleaned;
            note.ModifiedAtUtcTicks = DateTime.UtcNow.Ticks;
            ScheduleSave();
            NotifyChanged();
            return true;
        }

        public bool TogglePin(string id)
        {
            NoteItem note = FindById(id);
            if (note == null) return false;
            note.IsPinned = !note.IsPinned;
            ScheduleSave();
            NotifyChanged();
            return note.IsPinned;
        }

        public bool DeleteNote(string id)
        {
            for (int i = 0; i < _notes.Count; i++)
            {
                if (string.Equals(_notes[i].Id, id, StringComparison.Ordinal))
                {
                    _lastDeletedNote = _notes[i];
                    _lastDeletedIndex = i;
                    _notes.RemoveAt(i);

                    if (_notes.Count == 0)
                    {
                        NoteItem fresh = CreateDefaultNote();
                        _notes.Add(fresh);
                        _activeNoteId = fresh.Id;
                    }
                    else if (string.Equals(_activeNoteId, id, StringComparison.Ordinal))
                    {
                        _activeNoteId = GetSortedNotes(string.Empty)[0].Id;
                    }

                    ScheduleSave();
                    NotifyChanged();
                    return true;
                }
            }
            return false;
        }

        public bool UndoDelete()
        {
            if (_lastDeletedNote == null) return false;
            int idx = _lastDeletedIndex;
            if (idx < 0 || idx > _notes.Count) idx = 0;
            _notes.Insert(idx, _lastDeletedNote);
            _activeNoteId = _lastDeletedNote.Id;
            _lastDeletedNote = null;
            _lastDeletedIndex = -1;
            ScheduleSave();
            NotifyChanged();
            return true;
        }

        public bool ToggleChecklistLine(string noteId, int lineIndex)
        {
            NoteItem note = FindById(noteId);
            if (note == null || string.IsNullOrEmpty(note.Content)) return false;

            string[] lines = note.Content.Replace("\r\n", "\n").Split('\n');
            if (lineIndex < 0 || lineIndex >= lines.Length) return false;

            string line = lines[lineIndex];
            string trimmed = line.TrimStart();
            int indentLen = line.Length - trimmed.Length;
            string indent = indentLen > 0 ? line.Substring(0, indentLen) : string.Empty;

            if (trimmed.StartsWith("- [ ] ") || trimmed.StartsWith("* [ ] "))
            {
                lines[lineIndex] = indent + trimmed.Substring(0, 1) + " [x] " + trimmed.Substring(6);
            }
            else if (trimmed.StartsWith("- [x] ", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("* [x] ", StringComparison.OrdinalIgnoreCase))
            {
                lines[lineIndex] = indent + trimmed.Substring(0, 1) + " [ ] " + trimmed.Substring(6);
            }
            else
            {
                return false;
            }

            note.Content = string.Join("\r\n", lines);
            note.ModifiedAtUtcTicks = DateTime.UtcNow.Ticks;
            ScheduleSave();
            NotifyChanged();
            return true;
        }

        public List<NoteItem> GetSortedNotes(string searchQuery)
        {
            string q = (searchQuery ?? string.Empty).Trim();
            bool hasQuery = q.Length > 0;
            List<NoteItem> result = new List<NoteItem>(_notes.Count);

            for (int i = 0; i < _notes.Count; i++)
            {
                NoteItem n = _notes[i];
                if (hasQuery &&
                    n.Title.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
                    n.Content.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }
                result.Add(n);
            }

            result.Sort(CompareNotes);
            return result;
        }

        private static int CompareNotes(NoteItem a, NoteItem b)
        {
            if (a.IsPinned != b.IsPinned)
            {
                return a.IsPinned ? -1 : 1;
            }
            return b.ModifiedAtUtcTicks.CompareTo(a.ModifiedAtUtcTicks);
        }

        private NoteItem FindById(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            for (int i = 0; i < _notes.Count; i++)
            {
                if (string.Equals(_notes[i].Id, id, StringComparison.Ordinal))
                {
                    return _notes[i];
                }
            }
            return null;
        }

        private static string DeriveTitle(string text, string fallback)
        {
            if (string.IsNullOrWhiteSpace(text)) return fallback;
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim().TrimStart('#', ' ', '-', '*');
                if (line.Length > 0)
                {
                    return line.Length > 36 ? line.Substring(0, 35) + "…" : line;
                }
            }
            return fallback;
        }

        private void ScheduleSave()
        {
            if (_disposed) return;
            _hasPendingSave = true;
            SetSaveState(NoteSaveState.Saving);
            _saveDebounce.Stop();
            _saveDebounce.Start();
        }

        public bool FlushSave()
        {
            if (!_hasPendingSave)
            {
                return SaveState != NoteSaveState.Error;
            }
            NotesStoreData data = new NotesStoreData
            {
                Version = 1,
                ActiveNoteId = _activeNoteId,
                Notes = new List<NoteItem>(_notes)
            };

            string json = JsonHelper.Serialize(data);
            bool ok = AtomicFileHelper.WriteAllTextAtomic(_storePath, json, true);
            if (ok)
            {
                _hasPendingSave = false;
                LastSavedUtc = DateTime.UtcNow;
                SetSaveState(NoteSaveState.Saved);
            }
            else
            {
                // Retain pending flag so subsequent Ctrl+S, note switch, or shutdown retries
                _hasPendingSave = true;
                SetSaveState(NoteSaveState.Error);
            }
            return ok;
        }

        private void SetSaveState(NoteSaveState state)
        {
            if (SaveState != state)
            {
                SaveState = state;
                if (SaveStateChanged != null)
                {
                    SaveStateChanged(state);
                }
            }
        }

        private void NotifyChanged()
        {
            if (NotesChanged != null)
            {
                NotesChanged();
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _saveDebounce.Stop();
            FlushSave();
        }
    }
}
