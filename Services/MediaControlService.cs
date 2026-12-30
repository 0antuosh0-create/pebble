using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Pebble.Models;
using Windows.Media;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace Pebble.Services
{
    public class MediaControlService : IDisposable
    {
        private const int MaxThumbCacheEntries = 16;

        private sealed class TrackedSession
        {
            public string SessionKey;
            public IntPtr IdentityPtr;
            public string SourceAppId;
            public string DisplayName;
            public int DiscoveryOrder;
            public int Generation;
            public GlobalSystemMediaTransportControlsSession Session;
            public bool EventsAttached;
            public MediaSessionCardItem LastCard;
            public DateTime LastCommandUtc;
            public string LastThumbKey;
            public byte[] LastThumbBytes;
        }

        private GlobalSystemMediaTransportControlsSessionManager _manager;
        private readonly List<TrackedSession> _tracked = new List<TrackedSession>();
        private readonly Dictionary<string, byte[]> _thumbCache = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        private readonly List<string> _thumbCacheOrder = new List<string>();
        private readonly object _lockObj = new object();

        private bool _initAttempted;
        private bool _disposed;
        private int _nextDiscoveryOrder = 1;
        private int _refreshGeneration;
        private MediaSourcePreference _preferredSource = MediaSourcePreference.Auto;
        private string _primarySessionKey = string.Empty;

        public event Action MediaChanged;
        public event Action TimelineChanged;

        public void SetPreferredSource(MediaSourcePreference pref)
        {
            if (_preferredSource != pref)
            {
                _preferredSource = pref;
                RaiseMediaChanged();
            }
        }

        public void SelectPrimarySession(string sessionKey)
        {
            lock (_lockObj)
            {
                _primarySessionKey = sessionKey ?? string.Empty;
            }
            RaiseMediaChanged();
        }

        public void ClearCache()
        {
            lock (_lockObj)
            {
                _thumbCache.Clear();
                _thumbCacheOrder.Clear();
                for (int i = 0; i < _tracked.Count; i++)
                {
                    _tracked[i].LastThumbKey = string.Empty;
                    _tracked[i].LastThumbBytes = null;
                }
            }
        }

        public async Task InitializeAsync()
        {
            if (_initAttempted || _disposed)
            {
                return;
            }
            _initAttempted = true;

            try
            {
                _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask();
                if (_manager != null && !_disposed)
                {
                    _manager.CurrentSessionChanged += Manager_CurrentSessionChanged;
                    _manager.SessionsChanged += Manager_SessionsChanged;
                    SyncTrackedSessions();
                }
            }
            catch (Exception ex)
            {
                AppLogger.Warn("Media", "SMTC initialization failed: " + ex.Message);
                _manager = null;
            }
        }

        public async Task<MediaSnapshot> GetCurrentMediaAsync()
        {
            if (!_initAttempted)
            {
                await InitializeAsync();
            }

            if (_manager == null || _disposed)
            {
                return new MediaSnapshot { HasSession = false };
            }

            int gen;
            List<TrackedSession> snapshotList;
            GlobalSystemMediaTransportControlsSession currentSession = null;
            IntPtr currentPtr = IntPtr.Zero;

            try
            {
                currentSession = _manager.GetCurrentSession();
                if (currentSession != null)
                {
                    currentPtr = GetComIdentityPointer(currentSession);
                }
            }
            catch
            {
            }

            SyncTrackedSessions();

            lock (_lockObj)
            {
                gen = ++_refreshGeneration;
                snapshotList = new List<TrackedSession>(_tracked);
            }

            // Pass 1: Read playback/timeline and start ALL TryGetMediaPropertiesAsync calls on the calling thread
            // BEFORE any await to prevent WinRT RPC_E_WRONG_THREAD (0x8001010E) across multiple sessions.
            List<PendingSessionRead> pending = new List<PendingSessionRead>(snapshotList.Count);
            Dictionary<string, int> orderMap = new Dictionary<string, int>(StringComparer.Ordinal);

            for (int i = 0; i < snapshotList.Count; i++)
            {
                TrackedSession ts = snapshotList[i];
                orderMap[ts.SessionKey] = ts.DiscoveryOrder;

                bool isCurrent = false;
                if (currentPtr != IntPtr.Zero && ts.IdentityPtr != IntPtr.Zero)
                {
                    isCurrent = ts.IdentityPtr == currentPtr;
                }
                else if (currentSession != null && object.ReferenceEquals(ts.Session, currentSession))
                {
                    isCurrent = true;
                }

                GlobalSystemMediaTransportControlsSessionPlaybackInfo playback = null;
                try { playback = ts.Session.GetPlaybackInfo(); } catch { }

                GlobalSystemMediaTransportControlsSessionTimelineProperties timeline = null;
                try { timeline = ts.Session.GetTimelineProperties(); } catch { }

                Task<GlobalSystemMediaTransportControlsSessionMediaProperties> propsTask = null;
                try
                {
                    propsTask = ts.Session.TryGetMediaPropertiesAsync().AsTask();
                }
                catch (Exception ex)
                {
                    AppLogger.Warn("Media", "TryGetMediaPropertiesAsync start failed for " + ts.DisplayName + ": " + ex.Message);
                    continue;
                }

                pending.Add(new PendingSessionRead
                {
                    Tracked = ts,
                    IsCurrent = isCurrent,
                    Playback = playback,
                    Timeline = timeline,
                    PropsTask = propsTask
                });
            }

            // Pass 2: Await all started metadata operations and finalize cards
            List<MediaSessionCardItem> cards = new List<MediaSessionCardItem>(pending.Count);
            for (int i = 0; i < pending.Count; i++)
            {
                MediaSessionCardItem card = await FinalizeSessionCardAsync(pending[i], gen);
                if (card == null)
                {
                    continue;
                }

                // Discard stale results if session was removed during async metadata fetch
                bool stillAlive;
                lock (_lockObj)
                {
                    stillAlive = _tracked.Contains(pending[i].Tracked);
                }
                if (!stillAlive)
                {
                    continue;
                }

                if (ShouldIncludeSession(card.PlaybackState, card.Title, card.Artist, card.IsLoading))
                {
                    pending[i].Tracked.LastCard = card;
                    cards.Add(card);
                }
            }

            SortSessionCards(cards, orderMap);

            MediaSnapshot result = new MediaSnapshot();
            result.ActiveSessionCards = cards;

            if (cards.Count == 0)
            {
                result.HasSession = false;
                return result;
            }

            MediaSessionCardItem primary = PickPrimaryCard(cards);
            result.HasSession = true;
            result.PrimarySessionKey = primary.SessionKey;
            result.IsPlaying = primary.IsPlaying;
            result.Title = primary.Title;
            result.Artist = primary.Artist;
            result.Album = primary.Album;
            result.SourceApp = primary.DisplayName;
            result.SourceAppId = primary.SourceAppId;
            result.ThumbnailBytes = primary.ThumbnailBytes;
            result.CanPlayPause = primary.CanPlayPause;
            result.CanSkipNext = primary.CanSkipNext;
            result.CanSkipPrevious = primary.CanSkipPrevious;
            result.CanSeek = primary.CanSeek;
            result.CanShuffle = primary.CanShuffle;
            result.CanRepeat = primary.CanRepeat;
            result.IsShuffleActive = primary.IsShuffleActive;
            result.RepeatMode = primary.RepeatMode;
            result.HasTimeline = primary.HasTimeline;
            result.StartTime = primary.StartTime;
            result.EndTime = primary.EndTime;
            result.Position = primary.Position;
            result.TimelineLastUpdatedUtc = primary.TimelineLastUpdatedUtc;

            for (int i = 0; i < cards.Count; i++)
            {
                MediaSessionCardItem c = cards[i];
                result.Sessions.Add(new MediaSessionSummary
                {
                    SessionKey = c.SessionKey,
                    AppId = c.SourceAppId,
                    DisplayName = c.DisplayName,
                    IsPlaying = c.IsPlaying,
                    IsSelected = string.Equals(c.SessionKey, primary.SessionKey, StringComparison.Ordinal)
                });
            }

            return result;
        }

        /// <summary>
        /// Refreshes only timeline properties across tracked sessions without re-opening metadata or artwork streams.
        /// </summary>
        public void RefreshTimelinesInPlace(MediaSnapshot snapshot)
        {
            if (snapshot == null || snapshot.ActiveSessionCards == null || _disposed)
            {
                return;
            }

            for (int i = 0; i < snapshot.ActiveSessionCards.Count; i++)
            {
                MediaSessionCardItem card = snapshot.ActiveSessionCards[i];
                TrackedSession ts = FindTrackedByKey(card.SessionKey);
                if (ts == null) continue;

                try
                {
                    GlobalSystemMediaTransportControlsSessionTimelineProperties tl = ts.Session.GetTimelineProperties();
                    if (tl != null && tl.EndTime > tl.StartTime && tl.EndTime.TotalSeconds >= 1.0)
                    {
                        card.HasTimeline = true;
                        card.StartTime = tl.StartTime;
                        card.EndTime = tl.EndTime;
                        card.Position = tl.Position;
                        card.TimelineLastUpdatedUtc = tl.LastUpdatedTime.UtcDateTime;

                        if (string.Equals(snapshot.PrimarySessionKey, card.SessionKey, StringComparison.Ordinal))
                        {
                            snapshot.HasTimeline = true;
                            snapshot.StartTime = tl.StartTime;
                            snapshot.EndTime = tl.EndTime;
                            snapshot.Position = tl.Position;
                            snapshot.TimelineLastUpdatedUtc = tl.LastUpdatedTime.UtcDateTime;
                        }
                    }
                }
                catch
                {
                }
            }
        }

        public static bool ShouldIncludeSession(MediaSessionState state, string title, string artist, bool isLoading)
        {
            if (state == MediaSessionState.Closed)
            {
                return false;
            }

            bool hasTitle = !string.IsNullOrWhiteSpace(title);
            bool hasArtist = !string.IsNullOrWhiteSpace(artist);

            if (state == MediaSessionState.Playing || state == MediaSessionState.Paused)
            {
                // Keep legitimate playing & paused sessions even when artist is missing
                return hasTitle || hasArtist || isLoading;
            }

            if (state == MediaSessionState.Stopped)
            {
                // Keep stopped session only if it still carries real metadata
                return hasTitle;
            }

            return hasTitle || hasArtist;
        }

        public static void SortSessionCards(List<MediaSessionCardItem> cards, Dictionary<string, int> discoveryOrder)
        {
            if (cards == null || cards.Count <= 1)
            {
                return;
            }
            cards.Sort(delegate(MediaSessionCardItem a, MediaSessionCardItem b)
            {
                // 1. Playing before Paused before Stopped/Unknown
                int rankA = StateSortRank(a.PlaybackState);
                int rankB = StateSortRank(b.PlaybackState);
                if (rankA != rankB) return rankA.CompareTo(rankB);

                // 2. Windows current session first within same state
                if (a.IsCurrent != b.IsCurrent) return a.IsCurrent ? -1 : 1;

                // 3. Stable discovery order prevents card jumping
                int ordA = 0, ordB = 0;
                if (discoveryOrder != null)
                {
                    discoveryOrder.TryGetValue(a.SessionKey ?? string.Empty, out ordA);
                    discoveryOrder.TryGetValue(b.SessionKey ?? string.Empty, out ordB);
                }
                return ordA.CompareTo(ordB);
            });
        }

        private static int StateSortRank(MediaSessionState state)
        {
            switch (state)
            {
                case MediaSessionState.Playing: return 0;
                case MediaSessionState.Paused: return 1;
                case MediaSessionState.Unknown: return 2;
                case MediaSessionState.Stopped: return 3;
                default: return 4;
            }
        }

        public List<MediaSessionSummary> GetActiveSessionSummaries()
        {
            List<MediaSessionSummary> list = new List<MediaSessionSummary>();
            lock (_lockObj)
            {
                for (int i = 0; i < _tracked.Count; i++)
                {
                    TrackedSession ts = _tracked[i];
                    bool playing = ts.LastCard != null && ts.LastCard.IsPlaying;
                    list.Add(new MediaSessionSummary
                    {
                        SessionKey = ts.SessionKey,
                        AppId = ts.SourceAppId,
                        DisplayName = ts.DisplayName,
                        IsPlaying = playing,
                        IsSelected = string.Equals(ts.SessionKey, _primarySessionKey, StringComparison.Ordinal)
                    });
                }
            }
            return list;
        }

        public static TimeSpan ComputeLivePosition(MediaSnapshot snap)
        {
            if (snap == null || !snap.HasTimeline)
            {
                return TimeSpan.Zero;
            }
            return ComputeLivePosition(snap.Position, snap.StartTime, snap.EndTime, snap.IsPlaying, snap.TimelineLastUpdatedUtc);
        }

        public static TimeSpan ComputeLivePosition(MediaSessionCardItem card)
        {
            if (card == null || !card.HasTimeline)
            {
                return TimeSpan.Zero;
            }
            return ComputeLivePosition(card.Position, card.StartTime, card.EndTime, card.IsPlaying, card.TimelineLastUpdatedUtc);
        }

        private static TimeSpan ComputeLivePosition(TimeSpan position, TimeSpan start, TimeSpan end, bool isPlaying, DateTime lastUpdatedUtc)
        {
            TimeSpan pos = position;
            if (isPlaying && lastUpdatedUtc > DateTime.MinValue)
            {
                TimeSpan delta = DateTime.UtcNow - lastUpdatedUtc;
                if (delta.TotalSeconds > 0 && delta.TotalHours < 12)
                {
                    pos = pos + delta;
                }
            }
            if (pos < start) pos = start;
            if (pos > end) pos = end;
            return pos;
        }

        // ====== Independent Session-Bound Playback Controls ======
        // Every control strictly targets the specified sessionKey and NEVER falls back to GetCurrentSession().

        public async Task<bool> TogglePlayPauseSessionAsync(string sessionKey)
        {
            TrackedSession ts = FindTrackedByKey(sessionKey);
            if (ts == null || !AllowCommand(ts)) return false;

            try
            {
                GlobalSystemMediaTransportControlsSessionPlaybackInfo pb = ts.Session.GetPlaybackInfo();
                if (pb != null && pb.Controls != null)
                {
                    if (pb.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing && pb.Controls.IsPauseEnabled)
                    {
                        return await ts.Session.TryPauseAsync().AsTask();
                    }
                    if (pb.PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing && pb.Controls.IsPlayEnabled)
                    {
                        return await ts.Session.TryPlayAsync().AsTask();
                    }
                }
                return await ts.Session.TryTogglePlayPauseAsync().AsTask();
            }
            catch (Exception ex)
            {
                AppLogger.Warn("Media", "TogglePlayPause failed for " + ts.DisplayName + ": " + ex.Message);
                return false;
            }
        }

        public async Task<bool> SkipNextSessionAsync(string sessionKey)
        {
            TrackedSession ts = FindTrackedByKey(sessionKey);
            if (ts == null || !AllowCommand(ts)) return false;
            try
            {
                return await ts.Session.TrySkipNextAsync().AsTask();
            }
            catch (Exception ex)
            {
                AppLogger.Warn("Media", "SkipNext failed for " + ts.DisplayName + ": " + ex.Message);
                return false;
            }
        }

        public async Task<bool> SkipPreviousSessionAsync(string sessionKey)
        {
            TrackedSession ts = FindTrackedByKey(sessionKey);
            if (ts == null || !AllowCommand(ts)) return false;
            try
            {
                return await ts.Session.TrySkipPreviousAsync().AsTask();
            }
            catch (Exception ex)
            {
                AppLogger.Warn("Media", "SkipPrevious failed for " + ts.DisplayName + ": " + ex.Message);
                return false;
            }
        }

        public async Task<bool> SeekSessionAsync(string sessionKey, TimeSpan position)
        {
            TrackedSession ts = FindTrackedByKey(sessionKey);
            if (ts == null) return false;
            try
            {
                GlobalSystemMediaTransportControlsSessionTimelineProperties tl = ts.Session.GetTimelineProperties();
                if (tl == null) return false;

                TimeSpan target = position;
                if (target < tl.MinSeekTime) target = tl.MinSeekTime;
                if (tl.MaxSeekTime > tl.MinSeekTime && target > tl.MaxSeekTime) target = tl.MaxSeekTime;
                else if (tl.EndTime > tl.StartTime && target > tl.EndTime) target = tl.EndTime;

                return await ts.Session.TryChangePlaybackPositionAsync(target.Ticks).AsTask();
            }
            catch
            {
                return false;
            }
        }

        public async Task<bool> ToggleShuffleSessionAsync(string sessionKey)
        {
            TrackedSession ts = FindTrackedByKey(sessionKey);
            if (ts == null || !AllowCommand(ts)) return false;
            try
            {
                GlobalSystemMediaTransportControlsSessionPlaybackInfo info = ts.Session.GetPlaybackInfo();
                if (info == null || info.Controls == null || !info.Controls.IsShuffleEnabled) return false;
                bool current = info.IsShuffleActive.HasValue && info.IsShuffleActive.Value;
                return await ts.Session.TryChangeShuffleActiveAsync(!current).AsTask();
            }
            catch
            {
                return false;
            }
        }

        public async Task<bool> CycleRepeatSessionAsync(string sessionKey)
        {
            TrackedSession ts = FindTrackedByKey(sessionKey);
            if (ts == null || !AllowCommand(ts)) return false;
            try
            {
                GlobalSystemMediaTransportControlsSessionPlaybackInfo info = ts.Session.GetPlaybackInfo();
                if (info == null || info.Controls == null || !info.Controls.IsRepeatEnabled) return false;
                MediaPlaybackAutoRepeatMode current = info.AutoRepeatMode.HasValue ? info.AutoRepeatMode.Value : MediaPlaybackAutoRepeatMode.None;
                MediaPlaybackAutoRepeatMode next;
                switch (current)
                {
                    case MediaPlaybackAutoRepeatMode.None: next = MediaPlaybackAutoRepeatMode.List; break;
                    case MediaPlaybackAutoRepeatMode.List: next = MediaPlaybackAutoRepeatMode.Track; break;
                    default: next = MediaPlaybackAutoRepeatMode.None; break;
                }
                return await ts.Session.TryChangeAutoRepeatModeAsync(next).AsTask();
            }
            catch
            {
                return false;
            }
        }

        // Convenience wrappers for global hotkey / Compact mode (target primary session key only)
        public Task<bool> TogglePlayPauseAsync()
        {
            string key = ResolvePrimaryOrFirstKey();
            return string.IsNullOrEmpty(key) ? Task.FromResult(false) : TogglePlayPauseSessionAsync(key);
        }

        public Task<bool> SkipNextAsync()
        {
            string key = ResolvePrimaryOrFirstKey();
            return string.IsNullOrEmpty(key) ? Task.FromResult(false) : SkipNextSessionAsync(key);
        }

        public Task<bool> SkipPreviousAsync()
        {
            string key = ResolvePrimaryOrFirstKey();
            return string.IsNullOrEmpty(key) ? Task.FromResult(false) : SkipPreviousSessionAsync(key);
        }

        public async Task<bool> PauseIfPlayingAsync()
        {
            List<TrackedSession> copy;
            lock (_lockObj) { copy = new List<TrackedSession>(_tracked); }

            bool anyPaused = false;
            for (int i = 0; i < copy.Count; i++)
            {
                try
                {
                    GlobalSystemMediaTransportControlsSessionPlaybackInfo pb = copy[i].Session.GetPlaybackInfo();
                    if (pb != null && pb.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                    {
                        if (await copy[i].Session.TryPauseAsync().AsTask())
                        {
                            anyPaused = true;
                        }
                    }
                }
                catch
                {
                }
            }
            return anyPaused;
        }

        private bool AllowCommand(TrackedSession ts)
        {
            lock (_lockObj)
            {
                DateTime now = DateTime.UtcNow;
                if ((now - ts.LastCommandUtc).TotalMilliseconds < 120.0)
                {
                    return false; // Prevent double-click race on same session
                }
                ts.LastCommandUtc = now;
                return true;
            }
        }

        private string ResolvePrimaryOrFirstKey()
        {
            lock (_lockObj)
            {
                if (!string.IsNullOrEmpty(_primarySessionKey))
                {
                    for (int i = 0; i < _tracked.Count; i++)
                    {
                        if (string.Equals(_tracked[i].SessionKey, _primarySessionKey, StringComparison.Ordinal))
                        {
                            return _primarySessionKey;
                        }
                    }
                }
                for (int i = 0; i < _tracked.Count; i++)
                {
                    if (_tracked[i].LastCard != null && _tracked[i].LastCard.IsPlaying)
                    {
                        return _tracked[i].SessionKey;
                    }
                }
                return _tracked.Count > 0 ? _tracked[0].SessionKey : string.Empty;
            }
        }

        private TrackedSession FindTrackedByKey(string sessionKey)
        {
            if (string.IsNullOrEmpty(sessionKey)) return null;
            lock (_lockObj)
            {
                for (int i = 0; i < _tracked.Count; i++)
                {
                    if (string.Equals(_tracked[i].SessionKey, sessionKey, StringComparison.Ordinal))
                    {
                        return _tracked[i];
                    }
                }
            }
            return null;
        }

        private MediaSessionCardItem PickPrimaryCard(List<MediaSessionCardItem> cards)
        {
            string manualKey;
            lock (_lockObj) { manualKey = _primarySessionKey; }

            if (!string.IsNullOrEmpty(manualKey))
            {
                for (int i = 0; i < cards.Count; i++)
                {
                    if (string.Equals(cards[i].SessionKey, manualKey, StringComparison.Ordinal))
                    {
                        return cards[i];
                    }
                }
            }

            if (_preferredSource != MediaSourcePreference.Auto)
            {
                for (int i = 0; i < cards.Count; i++)
                {
                    if (MatchesPreference(cards[i].SourceAppId, _preferredSource))
                    {
                        return cards[i];
                    }
                }
            }

            // Already sorted: Playing first, then Current, then Paused
            return cards[0];
        }

        private sealed class PendingSessionRead
        {
            public TrackedSession Tracked;
            public bool IsCurrent;
            public GlobalSystemMediaTransportControlsSessionPlaybackInfo Playback;
            public GlobalSystemMediaTransportControlsSessionTimelineProperties Timeline;
            public Task<GlobalSystemMediaTransportControlsSessionMediaProperties> PropsTask;
        }

        private async Task<MediaSessionCardItem> FinalizeSessionCardAsync(PendingSessionRead p, int gen)
        {
            TrackedSession ts = p.Tracked;
            try
            {
                GlobalSystemMediaTransportControlsSessionPlaybackInfo playback = p.Playback;
                GlobalSystemMediaTransportControlsSessionTimelineProperties timeline = p.Timeline;
                GlobalSystemMediaTransportControlsSessionMediaProperties props = null;
                try
                {
                    Task completed = await Task.WhenAny(p.PropsTask, Task.Delay(2500));
                    if (completed != p.PropsTask)
                    {
                        AppLogger.Warn("Media", "TryGetMediaPropertiesAsync timed out for " + ts.DisplayName);
                        return ts.LastCard;
                    }
                    props = await p.PropsTask;
                }
                catch (Exception ex)
                {
                    AppLogger.Warn("Media", "TryGetMediaPropertiesAsync await failed for " + ts.DisplayName + ": " + ex.Message);
                    return null;
                }

                bool isCurrent = p.IsCurrent;

                // Abort if session was refreshed by a newer generation while awaiting
                lock (_lockObj)
                {
                    if (gen < ts.Generation) return ts.LastCard;
                    ts.Generation = gen;
                }

                MediaSessionState state = MapPlaybackState(playback);
                string title = props != null ? (props.Title ?? string.Empty).Trim() : string.Empty;
                string artist = props != null ? (props.Artist ?? string.Empty).Trim() : string.Empty;
                string album = props != null ? (props.AlbumTitle ?? string.Empty).Trim() : string.Empty;

                MediaSessionCardItem card = new MediaSessionCardItem
                {
                    SessionKey = ts.SessionKey,
                    SourceAppId = ts.SourceAppId,
                    DisplayName = ts.DisplayName,
                    Title = title,
                    Artist = artist,
                    Album = album,
                    PlaybackState = state,
                    IsPlaying = state == MediaSessionState.Playing,
                    IsCurrent = isCurrent,
                    IsLoading = (state == MediaSessionState.Playing || state == MediaSessionState.Paused) && title.Length == 0 && artist.Length == 0 && ts.LastCard == null,
                    LastUpdatedUtc = DateTime.UtcNow
                };

                if (playback != null)
                {
                    card.IsShuffleActive = playback.IsShuffleActive;
                    if (playback.AutoRepeatMode.HasValue)
                    {
                        switch (playback.AutoRepeatMode.Value)
                        {
                            case MediaPlaybackAutoRepeatMode.Track: card.RepeatMode = MediaRepeatState.Track; break;
                            case MediaPlaybackAutoRepeatMode.List: card.RepeatMode = MediaRepeatState.List; break;
                            default: card.RepeatMode = MediaRepeatState.None; break;
                        }
                    }

                    GlobalSystemMediaTransportControlsSessionPlaybackControls controls = playback.Controls;
                    if (controls != null)
                    {
                        card.CanPlay = controls.IsPlayEnabled;
                        card.CanPause = controls.IsPauseEnabled;
                        card.CanPlayPause = controls.IsPlayEnabled || controls.IsPauseEnabled || controls.IsPlayPauseToggleEnabled;
                        card.CanSkipPrevious = controls.IsPreviousEnabled;
                        card.CanSkipNext = controls.IsNextEnabled;
                        card.CanSeek = controls.IsPlaybackPositionEnabled;
                        card.CanShuffle = controls.IsShuffleEnabled;
                        card.CanRepeat = controls.IsRepeatEnabled;
                    }
                }

                if (timeline != null && timeline.EndTime > timeline.StartTime && timeline.EndTime.TotalSeconds >= 1.0)
                {
                    card.HasTimeline = true;
                    card.StartTime = timeline.StartTime;
                    card.EndTime = timeline.EndTime;
                    card.Position = timeline.Position;
                    card.TimelineLastUpdatedUtc = timeline.LastUpdatedTime.UtcDateTime;
                }

                string thumbKey = string.Concat(ts.SessionKey, "|", title, "|", artist, "|", album);
                byte[] cached = null;
                lock (_lockObj)
                {
                    if (string.Equals(ts.LastThumbKey, thumbKey, StringComparison.Ordinal))
                    {
                        cached = ts.LastThumbBytes;
                    }
                    else if (_thumbCache.TryGetValue(thumbKey, out cached))
                    {
                        ts.LastThumbKey = thumbKey;
                        ts.LastThumbBytes = cached;
                    }
                }

                if (cached != null)
                {
                    card.ThumbnailBytes = cached;
                }
                else if (props != null && props.Thumbnail != null)
                {
                    byte[] bytes = await ReadThumbnailBytesAsync(props.Thumbnail);
                    card.ThumbnailBytes = bytes;
                    lock (_lockObj)
                    {
                        ts.LastThumbKey = thumbKey;
                        ts.LastThumbBytes = bytes;
                        if (bytes != null && bytes.Length > 0)
                        {
                            PutThumbCache(thumbKey, bytes);
                        }
                    }
                }
                else
                {
                    lock (_lockObj)
                    {
                        ts.LastThumbKey = thumbKey;
                        ts.LastThumbBytes = null;
                    }
                }

                return card;
            }
            catch (Exception ex)
            {
                AppLogger.Warn("Media", "ReadSessionCardAsync failed for " + ts.DisplayName + ": " + ex.Message);
                return null;
            }
        }

        private void PutThumbCache(string key, byte[] bytes)
        {
            if (_thumbCache.ContainsKey(key))
            {
                _thumbCache[key] = bytes;
                return;
            }
            if (_thumbCacheOrder.Count >= MaxThumbCacheEntries)
            {
                string oldest = _thumbCacheOrder[0];
                _thumbCacheOrder.RemoveAt(0);
                _thumbCache.Remove(oldest);
            }
            _thumbCache[key] = bytes;
            _thumbCacheOrder.Add(key);
        }

        private static MediaSessionState MapPlaybackState(GlobalSystemMediaTransportControlsSessionPlaybackInfo playback)
        {
            if (playback == null) return MediaSessionState.Unknown;
            switch (playback.PlaybackStatus)
            {
                case GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing: return MediaSessionState.Playing;
                case GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused: return MediaSessionState.Paused;
                case GlobalSystemMediaTransportControlsSessionPlaybackStatus.Stopped: return MediaSessionState.Stopped;
                case GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed: return MediaSessionState.Closed;
                default: return MediaSessionState.Unknown;
            }
        }

        private void SyncTrackedSessions()
        {
            if (_manager == null || _disposed) return;

            List<GlobalSystemMediaTransportControlsSession> live = new List<GlobalSystemMediaTransportControlsSession>();
            try
            {
                var sessions = _manager.GetSessions();
                if (sessions != null)
                {
                    foreach (GlobalSystemMediaTransportControlsSession s in sessions)
                    {
                        if (s != null) live.Add(s);
                    }
                }
            }
            catch
            {
                return;
            }

            List<IntPtr> livePtrs = new List<IntPtr>(live.Count);
            for (int i = 0; i < live.Count; i++)
            {
                livePtrs.Add(GetComIdentityPointer(live[i]));
            }

            lock (_lockObj)
            {
                // 1. Detach & remove sessions that disappeared
                for (int i = _tracked.Count - 1; i >= 0; i--)
                {
                    TrackedSession existing = _tracked[i];
                    bool stillPresent = false;
                    for (int j = 0; j < live.Count; j++)
                    {
                        if (existing.IdentityPtr != IntPtr.Zero && livePtrs[j] != IntPtr.Zero)
                        {
                            if (existing.IdentityPtr == livePtrs[j]) { stillPresent = true; break; }
                        }
                        else if (object.ReferenceEquals(existing.Session, live[j]))
                        {
                            stillPresent = true;
                            break;
                        }
                    }

                    if (!stillPresent)
                    {
                        DetachSessionEvents(existing);
                        _tracked.RemoveAt(i);
                    }
                }

                // 2. Track & subscribe newly appeared sessions (never duplicate)
                for (int j = 0; j < live.Count; j++)
                {
                    GlobalSystemMediaTransportControlsSession s = live[j];
                    IntPtr ptr = livePtrs[j];

                    bool alreadyTracked = false;
                    for (int i = 0; i < _tracked.Count; i++)
                    {
                        TrackedSession existing = _tracked[i];
                        if (existing.IdentityPtr != IntPtr.Zero && ptr != IntPtr.Zero)
                        {
                            if (existing.IdentityPtr == ptr) { alreadyTracked = true; break; }
                        }
                        else if (object.ReferenceEquals(existing.Session, s))
                        {
                            alreadyTracked = true;
                            break;
                        }
                    }

                    if (alreadyTracked) continue;

                    string appId = string.Empty;
                    try { appId = s.SourceAppUserModelId ?? string.Empty; } catch { }
                    string label = FormatSourceApp(appId);
                    if (string.IsNullOrEmpty(label))
                    {
                        label = ShortenFallbackAumid(appId);
                    }

                    TrackedSession ts = new TrackedSession
                    {
                        SessionKey = Guid.NewGuid().ToString("N"),
                        IdentityPtr = ptr,
                        SourceAppId = appId,
                        DisplayName = string.IsNullOrEmpty(label) ? "Media" : label,
                        DiscoveryOrder = _nextDiscoveryOrder++,
                        Session = s
                    };

                    AttachSessionEvents(ts);
                    _tracked.Add(ts);
                }
            }
        }

        private void AttachSessionEvents(TrackedSession ts)
        {
            if (ts == null || ts.EventsAttached || ts.Session == null) return;
            try
            {
                ts.Session.MediaPropertiesChanged += Session_MetadataOrPlaybackChanged;
                ts.Session.PlaybackInfoChanged += Session_MetadataOrPlaybackChanged;
                ts.Session.TimelinePropertiesChanged += Session_TimelineChanged;
                ts.EventsAttached = true;
            }
            catch
            {
            }
        }

        private void DetachSessionEvents(TrackedSession ts)
        {
            if (ts == null || !ts.EventsAttached || ts.Session == null) return;
            try
            {
                ts.Session.MediaPropertiesChanged -= Session_MetadataOrPlaybackChanged;
                ts.Session.PlaybackInfoChanged -= Session_MetadataOrPlaybackChanged;
                ts.Session.TimelinePropertiesChanged -= Session_TimelineChanged;
            }
            catch
            {
            }
            ts.EventsAttached = false;
        }

        private static IntPtr GetComIdentityPointer(object obj)
        {
            if (obj == null) return IntPtr.Zero;
            IntPtr pUnk = IntPtr.Zero;
            try
            {
                pUnk = Marshal.GetIUnknownForObject(obj);
                return pUnk;
            }
            catch
            {
                return IntPtr.Zero;
            }
            finally
            {
                if (pUnk != IntPtr.Zero)
                {
                    Marshal.Release(pUnk);
                }
            }
        }

        private void Manager_CurrentSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args)
        {
            if (_disposed) return;
            SyncTrackedSessions();
            RaiseMediaChanged();
        }

        private void Manager_SessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, SessionsChangedEventArgs args)
        {
            if (_disposed) return;
            SyncTrackedSessions();
            RaiseMediaChanged();
        }

        private void Session_MetadataOrPlaybackChanged(GlobalSystemMediaTransportControlsSession sender, object args)
        {
            if (_disposed) return;
            RaiseMediaChanged();
        }

        private void Session_TimelineChanged(GlobalSystemMediaTransportControlsSession sender, TimelinePropertiesChangedEventArgs args)
        {
            if (_disposed) return;
            if (TimelineChanged != null)
            {
                TimelineChanged();
            }
        }

        private void RaiseMediaChanged()
        {
            if (MediaChanged != null)
            {
                MediaChanged();
            }
        }

        private static bool MatchesPreference(string aumid, MediaSourcePreference pref)
        {
            if (string.IsNullOrWhiteSpace(aumid)) return false;
            string lower = aumid.ToLowerInvariant();
            switch (pref)
            {
                case MediaSourcePreference.Spotify: return lower.Contains("spotify");
                case MediaSourcePreference.Edge: return lower.Contains("msedge");
                case MediaSourcePreference.Chrome: return lower.Contains("chrome");
                case MediaSourcePreference.Vlc: return lower.Contains("vlc");
                case MediaSourcePreference.MediaPlayer: return lower.Contains("zunemusic") || lower.Contains("mediaplayer");
                default: return false;
            }
        }

        private static async Task<byte[]> ReadThumbnailBytesAsync(IRandomAccessStreamReference thumbRef)
        {
            try
            {
                Task<IRandomAccessStreamWithContentType> openTask = thumbRef.OpenReadAsync().AsTask();
                Task done = await Task.WhenAny(openTask, Task.Delay(2000));
                if (done != openTask)
                {
                    return null;
                }
                using (IRandomAccessStreamWithContentType stream = await openTask)
                {
                    if (stream == null || stream.Size == 0 || stream.Size > 1024 * 1024)
                    {
                        return null;
                    }

                    using (Stream netStream = stream.AsStreamForRead())
                    using (MemoryStream ms = new MemoryStream((int)Math.Min(stream.Size, 262144)))
                    {
                        await netStream.CopyToAsync(ms);
                        return ms.ToArray();
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        public static string FormatSourceApp(string aumid)
        {
            if (string.IsNullOrWhiteSpace(aumid))
            {
                return string.Empty;
            }
            string lower = aumid.ToLowerInvariant();
            if (lower.Contains("spotify")) return "Spotify";
            if (lower.Contains("msedge")) return "Edge";
            if (lower.Contains("chrome")) return "Chrome";
            if (lower.Contains("firefox")) return "Firefox";
            if (lower.Contains("brave")) return "Brave";
            if (lower.Contains("opera")) return "Opera";
            if (lower.Contains("vlc")) return "VLC";
            if (lower.Contains("zunemusic") || lower.Contains("mediaplayer")) return "Media Player";
            if (lower.Contains("foobar")) return "foobar2000";
            if (lower.Contains("applemusic")) return "Apple Music";
            return string.Empty;
        }

        private static string ShortenFallbackAumid(string aumid)
        {
            if (string.IsNullOrWhiteSpace(aumid)) return string.Empty;
            string cleaned = aumid.Replace(".exe", "");
            int bang = cleaned.IndexOf('!');
            if (bang > 0) cleaned = cleaned.Substring(0, bang);
            int dot = cleaned.LastIndexOf('.');
            if (dot >= 0 && dot < cleaned.Length - 1) cleaned = cleaned.Substring(dot + 1);
            return cleaned.Length > 14 ? cleaned.Substring(0, 14) : cleaned;
        }

        public void Dispose()
        {
            lock (_lockObj)
            {
                if (_disposed) return;
                _disposed = true;

                for (int i = 0; i < _tracked.Count; i++)
                {
                    DetachSessionEvents(_tracked[i]);
                }
                _tracked.Clear();
                _thumbCache.Clear();
                _thumbCacheOrder.Clear();

                if (_manager != null)
                {
                    try
                    {
                        _manager.CurrentSessionChanged -= Manager_CurrentSessionChanged;
                        _manager.SessionsChanged -= Manager_SessionsChanged;
                    }
                    catch
                    {
                    }
                    _manager = null;
                }
            }
        }
    }
}
