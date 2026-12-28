using System.Text.Json;
using OWHudVisualizer.Models;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace OWHudVisualizer.Services;

/// <summary>
/// Reads live track metadata, cover art, playback status, and timeline progress from
/// Windows GSMTC (Spotify, YouTube/Chrome/Edge/Firefox, Yandex Music, Apple Music, VLC, etc.).
/// </summary>
public class MediaSessionService : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly HdArtworkService _hdArtwork = new();
    private readonly LyricsService _lyrics = new();
    private readonly object _lock = new();
    private CancellationTokenSource? _hdCoverCts;
    private CancellationTokenSource? _lyricsCts;

    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _hookedSession;
    private readonly SemaphoreSlim _refreshSignal = new(0, 1);
    private long _stateVersion = 1;
    private MediaTrackState _current = new();
    private LyricsPayload _currentLyrics = new("", "", "none", new());
    private byte[]? _coverBytes;
    private string _coverMime = "image/jpeg";
    private string _lastTrackKey = "";
    private bool _hdCoverFetchedForCurrent;
    private bool _lyricsFetchedForCurrent;

    public Func<bool>? ShouldFetchLyrics { get; set; }
    public Func<bool>? ShouldFetchCover { get; set; }
    public long StateVersion => Interlocked.Read(ref _stateVersion);
    public event Action<MediaTrackState>? TrackChanged;
    public event Action? StateUpdated;

    public MediaTrackState GetState()
    {
        lock (_lock)
        {
            return new MediaTrackState
            {
                Title = _current.Title,
                Artist = _current.Artist,
                Album = _current.Album,
                SourceApp = _current.SourceApp,
                IsPlaying = _current.IsPlaying,
                PositionSec = _current.PositionSec,
                DurationSec = _current.DurationSec,
                CoverVersion = _current.CoverVersion,
                HasCover = _current.HasCover,
                LyricsVersion = _current.LyricsVersion,
                HasLyrics = _current.HasLyrics
            };
        }
    }

    public LyricsPayload GetLyrics()
    {
        lock (_lock)
        {
            return _currentLyrics;
        }
    }

    public (byte[] Bytes, string Mime)? GetCover()
    {
        lock (_lock)
        {
            if (_coverBytes == null || _coverBytes.Length == 0) return null;
            return (_coverBytes, _coverMime);
        }
    }

    public void Start()
    {
        Task.Run(() => PollLoopAsync(_cts.Token));
    }

    public void RefreshOptionalLookups()
    {
        string key, title, artist, album;
        double dur;
        bool needCover, needLyrics;

        lock (_lock)
        {
            key = _lastTrackKey;
            title = _current.Title;
            artist = _current.Artist;
            album = _current.Album;
            dur = _current.DurationSec;
            needCover = (ShouldFetchCover?.Invoke() ?? true) && !_hdCoverFetchedForCurrent && !string.IsNullOrWhiteSpace(title);
            needLyrics = (ShouldFetchLyrics?.Invoke() ?? false) && !_lyricsFetchedForCurrent && !string.IsNullOrWhiteSpace(title);
            if (needCover) _hdCoverFetchedForCurrent = true;
            if (needLyrics) _lyricsFetchedForCurrent = true;
        }

        if (needCover) TriggerHdCoverLookup(key, title, artist, album);
        if (needLyrics) TriggerLyricsLookup(key, title, artist, album, dur);
    }

    private void SignalRefresh()
    {
        try
        {
            if (_refreshSignal.CurrentCount == 0)
                _refreshSignal.Release();
        }
        catch { }
    }

    private void AttachSessionEvents(GlobalSystemMediaTransportControlsSession? session)
    {
        if (ReferenceEquals(_hookedSession, session)) return;
        if (_hookedSession != null)
        {
            try
            {
                _hookedSession.MediaPropertiesChanged -= OnSessionChanged;
                _hookedSession.PlaybackInfoChanged -= OnSessionChanged;
                _hookedSession.TimelinePropertiesChanged -= OnSessionChanged;
            }
            catch { }
        }
        _hookedSession = session;
        if (_hookedSession != null)
        {
            try
            {
                _hookedSession.MediaPropertiesChanged += OnSessionChanged;
                _hookedSession.PlaybackInfoChanged += OnSessionChanged;
                _hookedSession.TimelinePropertiesChanged += OnSessionChanged;
            }
            catch { }
        }
    }

    private void OnSessionChanged(GlobalSystemMediaTransportControlsSession sender, object args)
        => SignalRefresh();

    private void OnManagerSessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, object args)
        => SignalRefresh();

    private async Task PollLoopAsync(CancellationToken ct)
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (_manager != null)
            {
                _manager.CurrentSessionChanged += OnManagerSessionsChanged;
                _manager.SessionsChanged += OnManagerSessionsChanged;
            }
        }
        catch { }

        while (!ct.IsCancellationRequested)
        {
            try
            {
                await RefreshFromGsmtcAsync(ct);
            }
            catch { }

            // Event-driven wake on track/play/timeline change, with light 1500ms fallback reconciliation
            try { await _refreshSignal.WaitAsync(1500, ct); } catch { break; }
            if (ct.IsCancellationRequested) break;
            // Small coalescing window when GSMTC fires 3 events back-to-back on track switch
            try { await Task.Delay(35, ct); } catch { break; }
            while (_refreshSignal.CurrentCount > 0)
            {
                try { _refreshSignal.Wait(0); } catch { break; }
            }
        }
    }

    private async Task RefreshFromGsmtcAsync(CancellationToken ct)
    {
        if (_manager == null)
        {
            try { _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync(); }
            catch { return; }
        }

        // Prefer actively playing session, otherwise current session
        var sessions = _manager.GetSessions();
        GlobalSystemMediaTransportControlsSession? session = null;

        if (sessions != null && sessions.Count > 0)
        {
            foreach (var s in sessions)
            {
                try
                {
                    if (s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                    {
                        session = s;
                        break;
                    }
                }
                catch { }
            }
        }
        session ??= _manager.GetCurrentSession();
        AttachSessionEvents(session);
        if (session == null) return;

        var playback = session.GetPlaybackInfo();
        bool isPlaying = playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

        var props = await session.TryGetMediaPropertiesAsync();
        if (props == null) return;

        var title = CleanTitle(props.Title ?? "");
        var artist = CleanArtist(props.Artist ?? "", props.AlbumArtist ?? "");
        var album = props.AlbumTitle ?? "";
        var sourceApp = FormatSourceApp(session.SourceAppUserModelId ?? "");

        // If YouTube / browser puts "Artist - Title" in title and empty artist, split cleanly
        if (string.IsNullOrWhiteSpace(artist) && title.Contains(" - "))
        {
            var idx = title.IndexOf(" - ", StringComparison.Ordinal);
            var left = title[..idx].Trim();
            var right = title[(idx + 3)..].Trim();
            if (left.Length > 0 && right.Length > 0)
            {
                artist = left;
                title = right;
            }
        }

        // Timeline interpolation
        double posSec = 0;
        double durSec = 0;
        try
        {
            var tl = session.GetTimelineProperties();
            durSec = Math.Max(0, (tl.EndTime - tl.StartTime).TotalSeconds);
            posSec = Math.Max(0, (tl.Position - tl.StartTime).TotalSeconds);
            if (isPlaying && tl.LastUpdatedTime.Year > 2000)
            {
                var elapsed = (DateTimeOffset.UtcNow - tl.LastUpdatedTime).TotalSeconds;
                if (elapsed > 0 && elapsed < 300)
                    posSec += elapsed;
            }
            if (durSec > 0) posSec = Math.Min(posSec, durSec);
        }
        catch { }

        string newKey = $"{title}||{artist}";
        byte[]? thumbBytes = null;
        string? thumbMime = null;
        bool wantCover = ShouldFetchCover?.Invoke() ?? true;

        if (wantCover && newKey != _lastTrackKey && props.Thumbnail != null)
        {
            try
            {
                using var stream = await props.Thumbnail.OpenReadAsync();
                if (stream != null && stream.Size > 0 && stream.Size < 12 * 1024 * 1024)
                {
                    using var reader = new DataReader(stream);
                    var bytes = new byte[stream.Size];
                    await reader.LoadAsync((uint)stream.Size);
                    reader.ReadBytes(bytes);
                    thumbBytes = bytes;
                    thumbMime = string.IsNullOrWhiteSpace(stream.ContentType) ? DetectImageMime(bytes) : stream.ContentType;
                }
            }
            catch { }
        }

        var next = new MediaTrackState
        {
            Title = title,
            Artist = artist,
            Album = album,
            SourceApp = sourceApp,
            IsPlaying = isPlaying,
            PositionSec = posSec,
            DurationSec = durSec
        };

        ApplyState(next, thumbBytes, thumbMime);
    }

    private void ApplyState(MediaTrackState next, byte[]? newCoverBytes, string? newCoverMime)
    {
        bool changed;
        bool meaningfulUpdate;
        bool fetchCover = false;
        bool fetchLyrics = false;

        lock (_lock)
        {
            changed = next.TrackKey != _lastTrackKey;
            if (changed)
            {
                _lastTrackKey = next.TrackKey;
                _hdCoverFetchedForCurrent = false;
                _lyricsFetchedForCurrent = false;

                if (newCoverBytes != null && newCoverBytes.Length > 0)
                {
                    _coverBytes = newCoverBytes;
                    _coverMime = newCoverMime ?? "image/jpeg";
                    next.HasCover = true;
                    next.CoverVersion = Guid.NewGuid().ToString("N")[..8];
                }
                else
                {
                    _coverBytes = null;
                    next.HasCover = false;
                    next.CoverVersion = "";
                }
                next.HasLyrics = false;
                next.LyricsVersion = "";
                _currentLyrics = new LyricsPayload(next.TrackKey, "", string.IsNullOrWhiteSpace(next.Title) ? "none" : "searching", new());

                if (!string.IsNullOrWhiteSpace(next.Title))
                {
                    fetchCover = ShouldFetchCover?.Invoke() ?? true;
                    fetchLyrics = ShouldFetchLyrics?.Invoke() ?? false;
                    if (fetchCover) _hdCoverFetchedForCurrent = true;
                    if (fetchLyrics) _lyricsFetchedForCurrent = true;
                }
                meaningfulUpdate = true;
            }
            else
            {
                next.HasCover = _coverBytes != null && _coverBytes.Length > 0;
                next.CoverVersion = _current.CoverVersion;
                next.HasLyrics = _current.HasLyrics;
                next.LyricsVersion = _current.LyricsVersion;

                meaningfulUpdate =
                    next.IsPlaying != _current.IsPlaying ||
                    next.SourceApp != _current.SourceApp ||
                    Math.Abs(next.DurationSec - _current.DurationSec) > 0.5 ||
                    Math.Abs(next.PositionSec - _current.PositionSec) > 0.75;
            }

            _current = next;
        }

        if (meaningfulUpdate)
        {
            Interlocked.Increment(ref _stateVersion);
            StateUpdated?.Invoke();
        }

        if (changed)
        {
            TrackChanged?.Invoke(next);
            if (fetchCover)
                TriggerHdCoverLookup(next.TrackKey, next.Title, next.Artist, next.Album);
            if (fetchLyrics)
                TriggerLyricsLookup(next.TrackKey, next.Title, next.Artist, next.Album, next.DurationSec);
        }
    }

    private void TriggerLyricsLookup(string trackKey, string title, string artist, string album, double durationSec)
    {
        try { _lyricsCts?.Cancel(); } catch { }
        var localCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        _lyricsCts = localCts;

        _ = Task.Run(async () =>
        {
            try
            {
                // Debounce rapid track skipping before firing external HTTP requests
                await Task.Delay(260, localCts.Token);
                var lines = await _lyrics.FetchSyncedLyricsAsync(title, artist, album, durationSec, localCts.Token);
                if (localCts.IsCancellationRequested) return;

                bool updated = false;
                lock (_lock)
                {
                    if (_lastTrackKey != trackKey) return;
                    var ver = Guid.NewGuid().ToString("N")[..8];
                    if (lines != null && lines.Count > 0)
                    {
                        _currentLyrics = new LyricsPayload(trackKey, ver, "found", lines);
                        _current.HasLyrics = true;
                        _current.LyricsVersion = ver;
                    }
                    else
                    {
                        _currentLyrics = new LyricsPayload(trackKey, ver, "notfound", new());
                        _current.HasLyrics = false;
                        _current.LyricsVersion = ver;
                    }
                    updated = true;
                }
                if (updated)
                {
                    Interlocked.Increment(ref _stateVersion);
                    StateUpdated?.Invoke();
                }
            }
            catch { }
        }, localCts.Token);
    }

    private void TriggerHdCoverLookup(string trackKey, string title, string artist, string album)
    {
        try { _hdCoverCts?.Cancel(); } catch { }
        var localCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        _hdCoverCts = localCts;

        _ = Task.Run(async () =>
        {
            try
            {
                // Debounce rapid track skipping before hitting iTunes/Deezer
                await Task.Delay(260, localCts.Token);
                var hd = await _hdArtwork.FindAndDownloadHdCoverAsync(title, artist, album, localCts.Token);
                if (hd == null || localCts.IsCancellationRequested) return;

                bool updated = false;
                lock (_lock)
                {
                    if (_lastTrackKey != trackKey) return;
                    _coverBytes = hd.Value.Bytes;
                    _coverMime = hd.Value.Mime;
                    _current.HasCover = true;
                    _current.CoverVersion = Guid.NewGuid().ToString("N")[..8];
                    updated = true;
                }
                if (updated)
                {
                    Interlocked.Increment(ref _stateVersion);
                    StateUpdated?.Invoke();
                }
            }
            catch { }
        }, localCts.Token);
    }

    public async Task SendMediaCommandAsync(string cmd)
    {
        try
        {
            var session = _manager?.GetCurrentSession();
            if (session == null) return;
            switch (cmd)
            {
                case "playpause": await session.TryTogglePlayPauseAsync(); break;
                case "next": await session.TrySkipNextAsync(); break;
                case "prev": await session.TrySkipPreviousAsync(); break;
            }
        }
        catch { }
    }

    private static string CleanTitle(string s)
    {
        s = s.Trim();
        // Strip common YouTube suffixes
        if (s.EndsWith(" - YouTube", StringComparison.OrdinalIgnoreCase))
            s = s[..^" - YouTube".Length].Trim();
        if (s.EndsWith(" - YouTube Music", StringComparison.OrdinalIgnoreCase))
            s = s[..^" - YouTube Music".Length].Trim();
        return s;
    }

    private static string CleanArtist(string artist, string albumArtist)
    {
        var a = string.IsNullOrWhiteSpace(artist) ? albumArtist : artist;
        a = a.Trim();
        if (a.EndsWith(" - Topic", StringComparison.OrdinalIgnoreCase))
            a = a[..^" - Topic".Length].Trim();
        return a;
    }

    private static string FormatSourceApp(string aumid)
    {
        var low = aumid.ToLowerInvariant();
        if (low.Contains("spotify")) return "Spotify";
        if (low.Contains("chrome")) return "Chrome / YouTube";
        if (low.Contains("msedge") || low.Contains("edge")) return "Edge / YouTube";
        if (low.Contains("firefox")) return "Firefox / YouTube";
        if (low.Contains("opera")) return "Opera / YouTube";
        if (low.Contains("brave")) return "Brave / YouTube";
        if (low.Contains("yandex")) return "Yandex Music";
        if (low.Contains("applemusic")) return "Apple Music";
        if (low.Contains("vlc")) return "VLC";
        var idx = aumid.LastIndexOf('!');
        return idx >= 0 && idx < aumid.Length - 1 ? aumid[(idx + 1)..] : aumid;
    }

    private static string DetectImageMime(byte[] bytes)
    {
        if (bytes.Length >= 4 && bytes[0] == 0x89 && bytes[1] == 0x50) return "image/png";
        if (bytes.Length >= 4 && bytes[0] == 0x52 && bytes[1] == 0x49) return "image/webp";
        return "image/jpeg";
    }

    public void Dispose()
    {
        _cts.Cancel();
        AttachSessionEvents(null);
        if (_manager != null)
        {
            try
            {
                _manager.CurrentSessionChanged -= OnManagerSessionsChanged;
                _manager.SessionsChanged -= OnManagerSessionsChanged;
            }
            catch { }
        }
        try { _hdCoverCts?.Cancel(); } catch { }
        try { _lyricsCts?.Cancel(); } catch { }
        _refreshSignal.Dispose();
        _hdArtwork.Dispose();
        _lyrics.Dispose();
    }
}
