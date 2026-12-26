using Android.Content;
using Android.Graphics;
using Android.Media;
using Android.Media.Session;
using MediaController = Android.Media.Session.MediaController;
using Android.OS;
using Android.Provider;
using Musebase.Core.Search;
using Musebase.Engine;

namespace Musebase.Android.Services;

/// <summary>
/// <see cref="INowPlayingSource"/> 的 Android 实现：
/// 通过 <see cref="MediaSessionManager"/> + <see cref="MediaController.Callback"/> 监听系统媒体会话，
/// 负责选源、广告过滤、视频标题清洗、播放位置外推及传输控制。
/// </summary>
public sealed class AndroidNowPlayingSource : Java.Lang.Object, INowPlayingSource, MediaSessionManager.IOnActiveSessionsChangedListener
{
    private static readonly string[] BrowserTokens =
    {
        "chrome", "firefox", "mozilla", "edge", "emmx", "opera", "brave", "vivaldi",
        "ucmobile", "quark", "via", "kiwi", "samsung.android.app.sbrowser", "webview",
    };

    private static readonly string[] VideoAppTokens =
    {
        "bilibili", "bili", "youtube", "youku", "iqiyi", "tencent.qqlive", "netflix",
        "disney", "primevideo", "twitch", "vlc", "mxtech", "podcast", "audible",
        "douyin", "tiktok", "kuaishou", "acfun",
    };

    private readonly Context _context;
    private readonly ComponentName _listenerComponent;
    private readonly MediaSessionManager? _sessionManager;
    private readonly object _lock = new();
    private readonly Handler _handler = new(Looper.MainLooper!);
    private readonly Java.Lang.Runnable _reconcile;
    private readonly ControllerCallback _controllerCallback;

    private MediaController? _activeController;
    private string _sourceMode = "auto";
    private bool _includeBrowsers;
    private string[] _preferredSources = Array.Empty<string>();
    private bool _listenerRegistered;
    private bool _monitoring;

    private PlaybackSample? _sample;
    private MediaSessionClock _sessionClock = new();
    private string? _lastTrackIdentity;
    private long _diagLastUpdateTime = -1;
    private long _diagLastReportedMs = -1;
    private string? _diagTrackKey;

    public TrackInfo? CurrentTrack { get; private set; }
    public bool IsPlaying { get; private set; }
    internal bool WaitingAtEnd { get; private set; }
    public bool TimingDiagnostics { get; set; }

    public event Action<TrackInfo?>? TrackChanged;
    public event Action<bool>? IsPlayingChanged;
    public event Action? ArtworkChanged;
    internal event Action? EndWaitChanged;

    public AndroidNowPlayingSource(Context context)
    {
        _context = context.ApplicationContext ?? context;
        _listenerComponent = new ComponentName(_context, Java.Lang.Class.FromType(typeof(MediaListenerService)));
        _sessionManager = _context.GetSystemService(Context.MediaSessionService) as MediaSessionManager;
        _controllerCallback = new ControllerCallback(this);
        _reconcile = new Java.Lang.Runnable(Reconcile);
        MediaListenerService.ListenerConnectionChanged += OnListenerConnectionChanged;
    }

    public bool HasNotificationAccess()
    {
        try
        {
            var enabled = Settings.Secure.GetString(_context.ContentResolver, "enabled_notification_listeners");
            if (string.IsNullOrWhiteSpace(enabled)) return false;
            var flattened = _listenerComponent.FlattenToString();
            var shortName = _listenerComponent.FlattenToShortString();
            // A separately installed preview must not satisfy the main app's permission check.
            return enabled.Split(':').Any(entry =>
                string.Equals(entry, flattened, StringComparison.OrdinalIgnoreCase)
                || string.Equals(entry, shortName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(entry, _context.PackageName, StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return false;
        }
    }

    public void Start()
    {
        TryRegisterSessionsListener();
        RefreshSessions();
    }

    internal void ReconnectNotificationListener()
    {
        // After an in-place update, notification access may still be granted but unbound.
        if (MediaListenerService.IsConnected || !HasNotificationAccess()) return;
        try
        {
            MediaListenerService.RequestRebind(_listenerComponent);
        }
        catch (Exception ex)
        {
            AndroidLog.Write($"[media] 请求重新连接通知监听失败: {ex.Message}");
        }
    }

    internal void SetMonitoring(bool needed)
    {
        if (_monitoring == needed) return;
        _monitoring = needed;
        _handler.RemoveCallbacks(_reconcile);
        if (needed) _handler.Post(_reconcile);
    }

    private void Reconcile()
    {
        if (!_monitoring) return;
        // Some players replace a session or update its state without delivering a callback.
        Start();
        if (_monitoring) _handler.PostDelayed(_reconcile, IsPlaying && LyrxApp.Instance.Settings.DesktopLyricsEnabled
            && !LyrxApp.Instance.HasVisibleActivity ? 1000 : 2500);
    }

    public void SetSource(string? mode, bool includeBrowsers, IEnumerable<string>? preferredSources = null)
    {
        lock (_lock)
        {
            _sourceMode = string.IsNullOrWhiteSpace(mode) ? "auto" : mode.Trim();
            _includeBrowsers = includeBrowsers;
            _preferredSources = preferredSources?
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(p => p.Trim())
                .ToArray() ?? Array.Empty<string>();
        }
        RefreshSessions();
    }

    public IReadOnlyList<string> GetAvailableSources()
    {
        if (_sessionManager is null || !HasNotificationAccess()) return Array.Empty<string>();
        try
        {
            var sessions = _sessionManager.GetActiveSessions(_listenerComponent);
            return sessions
                .Select(c => c.PackageName)
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(p => p!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    private bool _sampledCover;
    private int? _coverHighlight;
    internal event Action? CoverHighlightChanged;
    internal void SetCoverHighlight(int? rgb)
    {
        bool changed = !_sampledCover || _coverHighlight != rgb;
        _sampledCover = true;
        _coverHighlight = rgb;
        if (changed) CoverHighlightChanged?.Invoke();
    }

    // Background playback can run without MainActivity. Read the session bitmap
    // once on demand, never open a URL or retain artwork for the overlay.
    internal int? CoverHighlight
    {
        get
        {
            if (_sampledCover) return _coverHighlight;
            try
            {
                var pixels = UI.LyricsPalette.SamplePixels(GetCurrentArtworkBitmap());
                UI.LyricsPalette.FromPixels(pixels, out _coverHighlight);
            }
            catch (Exception) { _coverHighlight = null; }
            _sampledCover = true;
            return _coverHighlight;
        }
    }

    public Bitmap? GetCurrentArtworkBitmap()
    {
        MediaController? controller;
        lock (_lock) controller = _activeController;
        var meta = controller?.Metadata;
        if (meta is null) return null;
        return meta.GetBitmap(MediaMetadata.MetadataKeyAlbumArt)
            ?? meta.GetBitmap(MediaMetadata.MetadataKeyArt);
    }

    public string? GetCurrentArtworkUri()
    {
        MediaController? controller;
        lock (_lock) controller = _activeController;
        var meta = controller?.Metadata;
        if (meta is null) return null;
        return meta.GetString(MediaMetadata.MetadataKeyAlbumArtUri)
            ?? meta.GetString(MediaMetadata.MetadataKeyArtUri);
    }

    public TimeSpan? GetEstimatedPosition()
    {
        if (_sample is not { PositionMs: >= 0 } sample) return null;

        var deltaMs = sample.State == PlaybackStateCode.Playing
            ? Math.Max(0, SystemClock.ElapsedRealtime() - sample.ClockMs)
            : 0;
        var estimatedMs = sample.PositionMs + deltaMs * (double)sample.Speed;
        if (CurrentTrack?.Duration is { } dur)
            estimatedMs = Math.Min(estimatedMs, dur.TotalMilliseconds);

        if (TimingDiagnostics && (sample.ClockMs != _diagLastUpdateTime || sample.PositionMs != _diagLastReportedMs))
        {
            var tKey = CurrentTrack is { } t ? $"{t.Title}|{t.Artist}" : "(无曲目)";
            if (!string.Equals(tKey, _diagTrackKey, StringComparison.Ordinal))
            {
                AndroidLog.Write($"[timing] ---- 曲目切换 → {tKey} | 来源={CurrentTrack?.SourceAppId ?? "未知"} ----");
                _diagTrackKey = tKey;
            }
            AndroidLog.Write($"[timing] reported={sample.PositionMs}ms stale={deltaMs}ms speed={sample.Speed:0.00} est={estimatedMs:0}ms");
            _diagLastUpdateTime = sample.ClockMs;
            _diagLastReportedMs = sample.PositionMs;
        }

        return TimeSpan.FromMilliseconds(Math.Max(0, estimatedMs));
    }

    public PlaybackControls GetControls()
    {
        if (_sample is not { } sample) return PlaybackControls.None;
        var actions = sample.Actions;
        var canPrev = (actions & PlaybackState.ActionSkipToPrevious) != 0;
        var canNext = (actions & PlaybackState.ActionSkipToNext) != 0;
        var canPlayPause = (actions & (PlaybackState.ActionPlayPause | PlaybackState.ActionPlay | PlaybackState.ActionPause)) != 0;
        return new PlaybackControls(canPrev, canPlayPause, canNext);
    }

    public Task<bool> TogglePlayPauseAsync()
    {
        MediaController? controller;
        lock (_lock) controller = _activeController;
        if (controller is null) return Task.FromResult(false);

        try
        {
            using var state = controller.PlaybackState;
            using var controls = controller.GetTransportControls();
            if (state?.State == PlaybackStateCode.Playing) controls.Pause();
            else controls.Play();
            return Task.FromResult(true);
        }
        catch
        {
            return Task.FromResult(false);
        }
    }

    public Task<bool> SkipNextAsync()
    {
        MediaController? controller;
        lock (_lock) controller = _activeController;
        if (controller is null) return Task.FromResult(false);

        try
        {
            controller.GetTransportControls().SkipToNext();
            return Task.FromResult(true);
        }
        catch
        {
            return Task.FromResult(false);
        }
    }

    public Task<bool> SkipPreviousAsync()
    {
        MediaController? controller;
        lock (_lock) controller = _activeController;
        if (controller is null) return Task.FromResult(false);

        try
        {
            controller.GetTransportControls().SkipToPrevious();
            return Task.FromResult(true);
        }
        catch
        {
            return Task.FromResult(false);
        }
    }

    public Task<bool> SeekAsync(TimeSpan position)
    {
        MediaController? controller;
        lock (_lock) controller = _activeController;
        if (controller is null) return Task.FromResult(false);

        try
        {
            var targetMs = Math.Max(0L, (long)position.TotalMilliseconds);
            controller.GetTransportControls().SeekTo(targetMs);
            return Task.FromResult(true);
        }
        catch
        {
            return Task.FromResult(false);
        }
    }

    public void OnActiveSessionsChanged(IList<MediaController>? controllers) =>
        AttachBestController(controllers);

    private void OnListenerConnectionChanged(bool connected)
    {
        if (connected) Start();
    }

    private void TryRegisterSessionsListener()
    {
        if (_sessionManager is null || !HasNotificationAccess()) return;
        lock (_lock)
        {
            if (_listenerRegistered) return;
            try
            {
                _sessionManager.AddOnActiveSessionsChangedListener(this, _listenerComponent, _handler);
                _listenerRegistered = true;
            }
            catch (Exception ex)
            {
                AndroidLog.Write($"[media] 注册会话监听失败: {ex.Message}");
            }
        }
    }

    private void RefreshSessions()
    {
        if (_sessionManager is null || !HasNotificationAccess())
        {
            AttachBestController(null);
            return;
        }
        try
        {
            var sessions = _sessionManager.GetActiveSessions(_listenerComponent);
            AttachBestController(sessions);
        }
        catch (Exception ex)
        {
            AndroidLog.Write($"[media] 读取活跃会话失败: {ex.Message}");
        }
    }

    private void AttachBestController(IList<MediaController>? controllers)
    {
        var picked = PickBestController(controllers);
        bool changed;

        lock (_lock)
        {
            changed = !SameController(_activeController, picked);
            if (changed)
            {
                if (_activeController is not null)
                {
                    try { _activeController.UnregisterCallback(_controllerCallback); } catch { }
                }
                _activeController = picked;
                _sample = null;
                // The timestamp belongs to a session token, not an app or a song title.
                _sessionClock = new();
                if (_activeController is not null)
                {
                    try { _activeController.RegisterCallback(_controllerCallback, _handler); } catch { }
                }
            }
        }

        if (changed)
            AndroidLog.Write($"[media] 选中会话: {picked?.PackageName ?? "(无)"} (模式={_sourceMode})");

        RefreshFromActiveController();
    }

    private MediaController? PickBestController(IList<MediaController>? controllers)
    {
        if (controllers is null || controllers.Count == 0) return null;

        bool Eligible(MediaController c)
        {
            var pkg = c.PackageName ?? "";
            if (!string.Equals(_sourceMode, "auto", StringComparison.OrdinalIgnoreCase))
                return string.Equals(pkg, _sourceMode, StringComparison.OrdinalIgnoreCase);
            if (_preferredSources.Length > 0)
                return _preferredSources.Any(p => string.Equals(p, pkg, StringComparison.OrdinalIgnoreCase));
            if (!_includeBrowsers && IsBrowserPackage(pkg)) return false;
            return _includeBrowsers || !IsVideoPackage(pkg);
        }

        MediaController? firstEligible = null;
        foreach (var controller in controllers)
        {
            if (!Eligible(controller)) continue;
            firstEligible ??= controller;
            using var state = controller.PlaybackState;
            if (state?.State == PlaybackStateCode.Playing)
                return controller;
        }
        return firstEligible;
    }

    private void RefreshFromActiveController()
    {
        MediaController? controller;
        lock (_lock) controller = _activeController;

        TrackInfo? nextTrack = null;
        PlaybackSample? nextSample = null;

        if (controller is not null)
        {
            try
            {
                using var state = controller.PlaybackState;
                using var meta = controller.Metadata;
                if (meta is not null)
                {
                    var rawTitle = meta.GetString(MediaMetadata.MetadataKeyTitle) ?? "";
                    var rawArtist = meta.GetString(MediaMetadata.MetadataKeyArtist)
                                    ?? meta.GetString(MediaMetadata.MetadataKeyAlbumArtist)
                                    ?? "";
                    var album = meta.GetString(MediaMetadata.MetadataKeyAlbum) ?? "";
                    var durationMs = meta.GetLong(MediaMetadata.MetadataKeyDuration);
                    var duration = durationMs > 0 ? TimeSpan.FromMilliseconds(durationMs) : (TimeSpan?)null;
                    var adFlag = meta.GetLong(AdSignals.AdvertisementMetadataKey);
                    var mediaId = meta.GetString(MediaMetadata.MetadataKeyMediaId);
                    var packageName = controller.PackageName ?? "";

                    if (!string.IsNullOrWhiteSpace(rawTitle)
                        && !AdSignals.LooksLikeAd(adFlag, mediaId, rawArtist, album))
                    {
                        string title;
                        string artist;
                        if (IsBrowserPackage(packageName) || IsVideoPackage(packageName))
                        {
                            SearchTermCleaner.ExtractVideoSongInfo(rawTitle, rawArtist, out title, out artist);
                        }
                        else
                        {
                            title = rawTitle.Trim();
                            artist = rawArtist.Trim();
                        }

                        nextTrack = new TrackInfo(title, artist, album.Trim(), duration, packageName);
                    }
                }

                if (state is not null)
                {
                    var previous = TrackIdentity(nextTrack) == _lastTrackIdentity ? _sample : null;
                    nextSample = ReadSample(state, previous, nextTrack, SystemClock.ElapsedRealtime());
                }
            }
            catch
            {
                // 会话可能已销毁
            }
        }

        var trackIdentity = TrackIdentity(nextTrack);
        var trackChanged = !Equals(nextTrack, CurrentTrack);
        var identityChanged = !string.Equals(trackIdentity, _lastTrackIdentity, StringComparison.Ordinal);
        var nextPlaying = nextSample?.State == PlaybackStateCode.Playing;
        var playingChanged = nextPlaying != IsPlaying;
        var wasWaiting = WaitingAtEnd;

        _sample = nextSample;
        // The end-of-track troubleshooting action opens NetEase, so keep it app-specific.
        WaitingAtEnd = nextPlaying && nextTrack?.SourceAppId == "com.netease.cloudmusic" && _sessionClock.WaitingAtEnd;
        if (identityChanged) _sampledCover = false;
        CurrentTrack = nextTrack;
        _lastTrackIdentity = trackIdentity;
        IsPlaying = nextPlaying;

        if (trackChanged)
            TrackChanged?.Invoke(nextTrack);
        if (identityChanged)
            ArtworkChanged?.Invoke();
        if (playingChanged)
            IsPlayingChanged?.Invoke(nextPlaying);
        if (wasWaiting != WaitingAtEnd)
        {
            AndroidLog.Write(WaitingAtEnd ? "[media] 网易云曲尾超过 10 秒未切换" : "[media] 已退出曲尾等待");
            EndWaitChanged?.Invoke();
        }
    }

    private static string? TrackIdentity(TrackInfo? track) => track is null
        ? null : $"{track.SourceAppId}|{track.Title}|{track.Artist}";

    private PlaybackSample ReadSample(PlaybackState state, PlaybackSample? previous, TrackInfo? track, long now)
    {
        var position = state.Position;
        var reportedTime = state.LastPositionUpdateTime;
        var speed = float.IsFinite(state.PlaybackSpeed) && state.PlaybackSpeed > 0.05f
            ? state.PlaybackSpeed : 1f;
        var clock = now;
        if (track is not null)
        {
            var estimating = _sessionClock.Estimating;
            (position, clock) = _sessionClock.Observe(track.Title, position, reportedTime,
                state.State == PlaybackStateCode.Playing, speed, now, (long?)track.Duration?.TotalMilliseconds,
                track.Artist, track.Album);
            if (TimingDiagnostics && estimating != _sessionClock.Estimating)
                AndroidLog.Write(_sessionClock.Estimating
                    ? "[media] 进度缺失或沿用旧曲目，启用本地计时"
                    : "[media] 进度已恢复");
        }
        else if (reportedTime > 0 && reportedTime <= now)
            clock = reportedTime;
        else if (previous is { } prior && prior.PositionMs == position
            && prior.State == state.State && prior.Speed == speed)
            clock = prior.ClockMs; // Preserve the local anchor when a player omits its timestamp.

        return new PlaybackSample(position, clock, speed, state.State, state.Actions);
    }

    private sealed record PlaybackSample(long PositionMs, long ClockMs, float Speed, PlaybackStateCode State, long Actions);

    private static bool SameController(MediaController? a, MediaController? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is null || b is null) return false;
        // Each query can produce fresh managed wrappers for the same Android session token.
        return Java.Util.Objects.Equals(a.SessionToken, b.SessionToken);
    }

    private static bool IsBrowserPackage(string packageName) =>
        ContainsAnyToken(packageName, BrowserTokens);

    private static bool IsVideoPackage(string packageName) =>
        ContainsAnyToken(packageName, VideoAppTokens);

    private static bool ContainsAnyToken(string value, string[] tokens)
    {
        if (string.IsNullOrEmpty(value)) return false;
        foreach (var token in tokens)
        {
            if (value.Contains(token, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            SetMonitoring(false);
            MediaListenerService.ListenerConnectionChanged -= OnListenerConnectionChanged;
            lock (_lock)
            {
                if (_listenerRegistered && _sessionManager is not null)
                {
                    try { _sessionManager.RemoveOnActiveSessionsChangedListener(this); } catch { }
                    _listenerRegistered = false;
                }
                if (_activeController is not null)
                {
                    try { _activeController.UnregisterCallback(_controllerCallback); } catch { }
                    _activeController = null;
                }
            }
            _reconcile.Dispose();
            _handler.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class ControllerCallback(AndroidNowPlayingSource owner) : MediaController.Callback
    {
        public override void OnMetadataChanged(MediaMetadata? metadata)
        {
            owner._sampledCover = false;
            owner.RefreshFromActiveController();
            owner.ArtworkChanged?.Invoke();
        }

        public override void OnPlaybackStateChanged(PlaybackState? state) =>
            owner.RefreshFromActiveController();

        public override void OnSessionDestroyed() =>
            owner.RefreshSessions();
    }
}
