using System;
using System.Collections.Generic;

namespace Pebble.Models
{
    public enum ClipboardContentKind
    {
        Text = 0,
        Url = 1,
        Code = 2,
        Multiline = 3
    }

    public class ClipboardEntry
    {
        public string Id { get; set; }
        public string Content { get; set; }
        public ClipboardContentKind Kind { get; set; }
        public long TimestampUtcTicks { get; set; }
        public bool IsPinned { get; set; }
        public int CharCount { get; set; }
        public int LineCount { get; set; }

        public ClipboardEntry()
        {
            Id = Guid.NewGuid().ToString("N");
            Content = string.Empty;
            TimestampUtcTicks = DateTime.UtcNow.Ticks;
        }
    }

    public class ClipboardStoreData
    {
        public int Version { get; set; }
        public List<ClipboardEntry> Entries { get; set; }

        public ClipboardStoreData()
        {
            Version = 1;
            Entries = new List<ClipboardEntry>();
        }
    }

    public class NoteItem
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Content { get; set; }
        public bool IsPinned { get; set; }
        public long CreatedAtUtcTicks { get; set; }
        public long ModifiedAtUtcTicks { get; set; }

        public NoteItem()
        {
            Id = Guid.NewGuid().ToString("N");
            Title = "Untitled Note";
            Content = string.Empty;
            long now = DateTime.UtcNow.Ticks;
            CreatedAtUtcTicks = now;
            ModifiedAtUtcTicks = now;
        }
    }

    public class NotesStoreData
    {
        public int Version { get; set; }
        public string ActiveNoteId { get; set; }
        public List<NoteItem> Notes { get; set; }

        public NotesStoreData()
        {
            Version = 1;
            ActiveNoteId = string.Empty;
            Notes = new List<NoteItem>();
        }
    }
}
