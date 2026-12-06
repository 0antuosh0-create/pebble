using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Pebble.Models;
using Windows.Media;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace Pebble.Services
{
    public class MediaControlService : IDisposable
    {
        private GlobalSystemMediaTransportControlsSessionManager _manager;
        private GlobalSystemMediaTransportControlsSession _hookedSession;
        private bool _initAttempted;
        private MediaSourcePreference _preferredSource = MediaSourcePreference.Auto;
        private string _manualSessionAppId = string.Empty;
        private readonly object _lockObj = new object();

        // Thumbnail cache keyed by track identity so repeated status/timeline events avoid WinRT stream reads
        private string _cachedThumbKey = string.Empty;
        private byte[] _cachedThumbBytes;

        public event Action MediaChanged;

        public void SetPreferredSource(MediaSourcePreference pref)
        {
            if (_preferredSource != pref)
            {
                _preferredSource = pref;
                _manualSessionAppId = string.Empty;
                HookCurrentSession();
            }
        }

        public void SelectSessionAppId(string appId)
        {
            _manualSessionAppId = appId ?? string.Empty;
            HookCurrentSession();
            if (MediaChanged != null)
            {
                MediaChanged();
            }
        }

        public void ClearCache()
        {
            lock (_lockObj)
            {
                _cachedThumbKey = string.Empty;
                _cachedThumbBytes = null;
            }
        }

        public async Task InitializeAsync()
        {
            if (_initAttempted)
            {
                return;
            }
            _initAttempted = true;

            try
            {
                _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask();
                if (_manager != null)
                {
                    _manager.CurrentSessionChanged += Manager_CurrentSessionChanged;
                    _manager.SessionsChanged += Manager_SessionsChanged;
                    HookCurrentSession();
                }
            }
            catch
            {
                _manager = null;
            }
        }

        public async Task<MediaSnapshot> GetCurrentMediaAsync()
        {
            if (!_initAttempted)
            {
                await InitializeAsync();
            }

            if (_manager == null)
            {
                return new MediaSnapshot { HasSession = false };
            }

            try
            {
                List<GlobalSystemMediaTransportControlsSession> allSessions = GetSafeSessions();
                GlobalSystemMediaTransportControlsSession session = PickBestSession(allSessions);
                if (session == null)
                {
                    return new MediaSnapshot { HasSession = false };
                }

                // Ensure events stay attached to the active selected session
                if (_hookedSession == null || !string.Equals(_hookedSession.SourceAppUserModelId, session.SourceAppUserModelId, StringComparison.OrdinalIgnoreCase))
                {
                    HookSpecificSession(session);
                }

                GlobalSystemMediaTransportControlsSessionPlaybackInfo playback = session.GetPlaybackInfo();
                GlobalSystemMediaTransportControlsSessionTimelineProperties timeline = null;
                try { timeline = session.GetTimelineProperties(); } catch { }

                GlobalSystemMediaTransportControlsSessionMediaProperties props =
                    await session.TryGetMediaPropertiesAsync().AsTask();

                List<MediaSessionSummary> summaries = BuildSessionSummaries(allSessions, session.SourceAppUserModelId);

                if (props == null || (string.IsNullOrWhiteSpace(props.Title) && string.IsNullOrWhiteSpace(props.Artist)))
                {
                    return new MediaSnapshot
                    {
                        HasSession = false,
                        Sessions = summaries
                    };
                }

                MediaSnapshot snap = new MediaSnapshot();
                snap.HasSession = true;
                snap.IsPlaying = playback != null &&
                    playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                snap.Title = (props.Title ?? string.Empty).Trim();
                snap.Artist = (props.Artist ?? string.Empty).Trim();
                snap.Album = (props.AlbumTitle ?? string.Empty).Trim();
                snap.SourceAppId = session.SourceAppUserModelId ?? string.Empty;
                snap.SourceApp = FormatSourceApp(snap.SourceAppId);
                snap.Sessions = summaries;

                if (playback != null)
                {
                    snap.IsShuffleActive = playback.IsShuffleActive;
                    if (playback.AutoRepeatMode.HasValue)
                    {
                        switch (playback.AutoRepeatMode.Value)
                        {
                            case MediaPlaybackAutoRepeatMode.Track:
                                snap.RepeatMode = MediaRepeatState.Track;
                                break;
                            case MediaPlaybackAutoRepeatMode.List:
                                snap.RepeatMode = MediaRepeatState.List;
                                break;
                            default:
                                snap.RepeatMode = MediaRepeatState.None;
                                break;
                        }
                    }

                    GlobalSystemMediaTransportControlsSessionPlaybackControls controls = playback.Controls;
                    if (controls != null)
                    {
                        snap.CanPlayPause = controls.IsPlayEnabled || controls.IsPauseEnabled || controls.IsPlayPauseToggleEnabled;
                        snap.CanSkipPrevious = controls.IsPreviousEnabled;
                        snap.CanSkipNext = controls.IsNextEnabled;
                        snap.CanSeek = controls.IsPlaybackPositionEnabled;
                        snap.CanShuffle = controls.IsShuffleEnabled;
                        snap.CanRepeat = controls.IsRepeatEnabled;
                    }
                }

                if (timeline != null && timeline.EndTime > timeline.StartTime && timeline.EndTime.TotalSeconds >= 1.0)
                {
                    snap.HasTimeline = true;
                    snap.StartTime = timeline.StartTime;
                    snap.EndTime = timeline.EndTime;
                    snap.Position = timeline.Position;
                    snap.TimelineLastUpdatedUtc = timeline.LastUpdatedTime.UtcDateTime;
                }

                string thumbKey = string.Format("{0}|{1}|{2}|{3}", snap.SourceAppId, snap.Title, snap.Artist, snap.Album);
                byte[] cached = null;
                lock (_lockObj)
                {
                    if (string.Equals(_cachedThumbKey, thumbKey, StringComparison.Ordinal))
                    {
                        cached = _cachedThumbBytes;
                    }
                }

                if (cached != null)
                {
                    snap.ThumbnailBytes = cached;
                }
                else if (props.Thumbnail != null)
                {
                    byte[] bytes = await ReadThumbnailBytesAsync(props.Thumbnail);
                    snap.ThumbnailBytes = bytes;
                    lock (_lockObj)
                    {
                        _cachedThumbKey = thumbKey;
                        _cachedThumbBytes = bytes;
                    }
                }
                else
                {
                    lock (_lockObj)
                    {
                        _cachedThumbKey = thumbKey;
                        _cachedThumbBytes = null;
                    }
                }

                return snap;
            }
            catch
            {
                return new MediaSnapshot { HasSession = false };
            }
        }

        public List<MediaSessionSummary> GetActiveSessionSummaries()
        {
            List<GlobalSystemMediaTransportControlsSession> all = GetSafeSessions();
            GlobalSystemMediaTransportControlsSession best = PickBestSession(all);
            string selectedId = best != null ? best.SourceAppUserModelId : string.Empty;
            return BuildSessionSummaries(all, selectedId);
        }

        public static TimeSpan ComputeLivePosition(MediaSnapshot snap)
        {
            if (snap == null || !snap.HasTimeline)
            {
                return TimeSpan.Zero;
            }
            TimeSpan pos = snap.Position;
            if (snap.IsPlaying && snap.TimelineLastUpdatedUtc > DateTime.MinValue)
            {
                TimeSpan delta = DateTime.UtcNow - snap.TimelineLastUpdatedUtc;
                if (delta.TotalSeconds > 0 && delta.TotalHours < 12)
                {
                    pos = pos + delta;
                }
            }
            if (pos < snap.StartTime) pos = snap.StartTime;
            if (pos > snap.EndTime) pos = snap.EndTime;
            return pos;
        }

        public async Task<bool> TogglePlayPauseAsync()
        {
            try
            {
                GlobalSystemMediaTransportControlsSession session = PickBestSession(GetSafeSessions());
                if (session != null)
                {
                    return await session.TryTogglePlayPauseAsync().AsTask();
                }
            }
            catch
            {
            }
            return false;
        }

        public async Task<bool> SkipNextAsync()
        {
            try
            {
                GlobalSystemMediaTransportControlsSession session = PickBestSession(GetSafeSessions());
                if (session != null)
                {
                    return await session.TrySkipNextAsync().AsTask();
                }
            }
            catch
            {
            }
            return false;
        }

        public async Task<bool> SkipPreviousAsync()
        {
            try
            {
                GlobalSystemMediaTransportControlsSession session = PickBestSession(GetSafeSessions());
                if (session != null)
                {
                    return await session.TrySkipPreviousAsync().AsTask();
                }
            }
            catch
            {
            }
            return false;
        }

        public async Task<bool> SeekToPositionAsync(TimeSpan position)
        {
            try
            {
                GlobalSystemMediaTransportControlsSession session = PickBestSession(GetSafeSessions());
                if (session == null) return false;

                GlobalSystemMediaTransportControlsSessionTimelineProperties tl = session.GetTimelineProperties();
                if (tl == null) return false;

                TimeSpan target = position;
                if (target < tl.MinSeekTime) target = tl.MinSeekTime;
                if (tl.MaxSeekTime > tl.MinSeekTime && target > tl.MaxSeekTime) target = tl.MaxSeekTime;
                else if (tl.EndTime > tl.StartTime && target > tl.EndTime) target = tl.EndTime;

                return await session.TryChangePlaybackPositionAsync(target.Ticks).AsTask();
            }
            catch
            {
                return false;
            }
        }

        public async Task<bool> SeekByDeltaAsync(MediaSnapshot currentSnap, TimeSpan delta)
        {
            if (currentSnap == null || !currentSnap.HasTimeline)
            {
                return false;
            }
            TimeSpan live = ComputeLivePosition(currentSnap);
            return await SeekToPositionAsync(live + delta);
        }

        public async Task<bool> ToggleShuffleAsync()
        {
            try
            {
                GlobalSystemMediaTransportControlsSession session = PickBestSession(GetSafeSessions());
                if (session == null) return false;
                GlobalSystemMediaTransportControlsSessionPlaybackInfo info = session.GetPlaybackInfo();
                if (info == null || info.Controls == null || !info.Controls.IsShuffleEnabled) return false;

                bool current = info.IsShuffleActive.HasValue && info.IsShuffleActive.Value;
                return await session.TryChangeShuffleActiveAsync(!current).AsTask();
            }
            catch
            {
                return false;
            }
        }

        public async Task<bool> CycleRepeatAsync()
        {
            try
            {
                GlobalSystemMediaTransportControlsSession session = PickBestSession(GetSafeSessions());
                if (session == null) return false;
                GlobalSystemMediaTransportControlsSessionPlaybackInfo info = session.GetPlaybackInfo();
                if (info == null || info.Controls == null || !info.Controls.IsRepeatEnabled) return false;

                MediaPlaybackAutoRepeatMode current = info.AutoRepeatMode.HasValue
                    ? info.AutoRepeatMode.Value
                    : MediaPlaybackAutoRepeatMode.None;

                MediaPlaybackAutoRepeatMode next;
                switch (current)
                {
                    case MediaPlaybackAutoRepeatMode.None:
                        next = MediaPlaybackAutoRepeatMode.List;
                        break;
                    case MediaPlaybackAutoRepeatMode.List:
                        next = MediaPlaybackAutoRepeatMode.Track;
                        break;
                    default:
                        next = MediaPlaybackAutoRepeatMode.None;
                        break;
                }

                return await session.TryChangeAutoRepeatModeAsync(next).AsTask();
            }
            catch
            {
                return false;
            }
        }

        private List<GlobalSystemMediaTransportControlsSession> GetSafeSessions()
        {
            List<GlobalSystemMediaTransportControlsSession> result = new List<GlobalSystemMediaTransportControlsSession>();
            if (_manager == null) return result;
            try
            {
                var sessions = _manager.GetSessions();
                if (sessions != null)
                {
                    foreach (GlobalSystemMediaTransportControlsSession s in sessions)
                    {
                        if (s != null) result.Add(s);
                    }
                }
            }
            catch
            {
            }
            return result;
        }

        private static List<MediaSessionSummary> BuildSessionSummaries(
            List<GlobalSystemMediaTransportControlsSession> sessions,
            string selectedAppId)
        {
            List<MediaSessionSummary> list = new List<MediaSessionSummary>();
            HashSet<string> seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (GlobalSystemMediaTransportControlsSession s in sessions)
            {
                try
                {
                    string appId = s.SourceAppUserModelId ?? string.Empty;
                    string label = FormatSourceApp(appId);
                    if (string.IsNullOrEmpty(label))
                    {
                        label = ShortenFallbackAumid(appId);
                    }
                    if (string.IsNullOrEmpty(label) || seenNames.Contains(label))
                    {
                        continue;
                    }
                    seenNames.Add(label);

                    bool playing = false;
                    try
                    {
                        GlobalSystemMediaTransportControlsSessionPlaybackInfo info = s.GetPlaybackInfo();
                        playing = info != null && info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                    }
                    catch
                    {
                    }

                    list.Add(new MediaSessionSummary
                    {
                        AppId = appId,
                        DisplayName = label,
                        IsPlaying = playing,
                        IsSelected = string.Equals(appId, selectedAppId, StringComparison.OrdinalIgnoreCase)
                    });
                }
                catch
                {
                }
            }
            return list;
        }

        private GlobalSystemMediaTransportControlsSession PickBestSession(List<GlobalSystemMediaTransportControlsSession> all)
        {
            if (_manager == null) return null;

            // 1. Honor explicit click-selected session from widget switcher if still alive
            if (!string.IsNullOrEmpty(_manualSessionAppId))
            {
                foreach (GlobalSystemMediaTransportControlsSession s in all)
                {
                    if (string.Equals(s.SourceAppUserModelId, _manualSessionAppId, StringComparison.OrdinalIgnoreCase))
                    {
                        return s;
                    }
                }
                _manualSessionAppId = string.Empty;
            }

            // 2. Honor Settings preferred player if active
            if (_preferredSource != MediaSourcePreference.Auto)
            {
                foreach (GlobalSystemMediaTransportControlsSession s in all)
                {
                    if (MatchesPreference(s.SourceAppUserModelId, _preferredSource))
                    {
                        return s;
                    }
                }
            }

            // 3. Prefer Windows current session if actively playing
            GlobalSystemMediaTransportControlsSession current = null;
            try { current = _manager.GetCurrentSession(); } catch { }

            if (current != null)
            {
                try
                {
                    GlobalSystemMediaTransportControlsSessionPlaybackInfo info = current.GetPlaybackInfo();
                    if (info != null && info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                    {
                        return current;
                    }
                }
                catch
                {
                }
            }

            // 4. Otherwise pick any actively playing session
            foreach (GlobalSystemMediaTransportControlsSession s in all)
            {
                try
                {
                    GlobalSystemMediaTransportControlsSessionPlaybackInfo info = s.GetPlaybackInfo();
                    if (info != null && info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                    {
                        return s;
                    }
                }
                catch
                {
                }
            }

            return current ?? (all.Count > 0 ? all[0] : null);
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

        private void HookCurrentSession()
        {
            GlobalSystemMediaTransportControlsSession best = PickBestSession(GetSafeSessions());
            HookSpecificSession(best);
        }

        private void HookSpecificSession(GlobalSystemMediaTransportControlsSession target)
        {
            lock (_lockObj)
            {
                if (_hookedSession != null)
                {
                    try
                    {
                        _hookedSession.MediaPropertiesChanged -= Session_Changed;
                        _hookedSession.PlaybackInfoChanged -= Session_Changed;
                        _hookedSession.TimelinePropertiesChanged -= Session_Changed;
                    }
                    catch
                    {
                    }
                    _hookedSession = null;
                }

                if (target != null)
                {
                    try
                    {
                        _hookedSession = target;
                        _hookedSession.MediaPropertiesChanged += Session_Changed;
                        _hookedSession.PlaybackInfoChanged += Session_Changed;
                        _hookedSession.TimelinePropertiesChanged += Session_Changed;
                    }
                    catch
                    {
                    }
                }
            }
        }

        private void Manager_CurrentSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args)
        {
            HookCurrentSession();
            if (MediaChanged != null)
            {
                MediaChanged();
            }
        }

        private void Manager_SessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, SessionsChangedEventArgs args)
        {
            HookCurrentSession();
            if (MediaChanged != null)
            {
                MediaChanged();
            }
        }

        private void Session_Changed(GlobalSystemMediaTransportControlsSession sender, object args)
        {
            if (MediaChanged != null)
            {
                MediaChanged();
            }
        }

        private static async Task<byte[]> ReadThumbnailBytesAsync(IRandomAccessStreamReference thumbRef)
        {
            try
            {
                using (IRandomAccessStreamWithContentType stream = await thumbRef.OpenReadAsync().AsTask())
                {
                    if (stream == null || stream.Size == 0 || stream.Size > 1024 * 1024)
                    {
                        return null;
                    }

                    using (Stream netStream = stream.AsStreamForRead())
                    using (MemoryStream ms = new MemoryStream())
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

        private static string FormatSourceApp(string aumid)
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
                if (_hookedSession != null)
                {
                    try
                    {
                        _hookedSession.MediaPropertiesChanged -= Session_Changed;
                        _hookedSession.PlaybackInfoChanged -= Session_Changed;
                        _hookedSession.TimelinePropertiesChanged -= Session_Changed;
                    }
                    catch
                    {
                    }
                    _hookedSession = null;
                }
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
