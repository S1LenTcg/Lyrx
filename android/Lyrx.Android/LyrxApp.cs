using Android.App;
using Android.Content;
using Android.OS;
using Android.Runtime;
using Musebase.Android.Services;
using Musebase.Core.Search;
using Musebase.Core.Translation;
using Musebase.Engine;

namespace Musebase.Android;

/// <summary>
/// Android 应用入口：初始化日志、设置、安全密钥存储、<see cref="AndroidNowPlayingSource"/>
/// 以及跨平台核心引擎 <see cref="LyricsCoordinator"/>。
/// </summary>
[Application(Label = LyrxApp.AppLabel, Theme = "@style/LyrxTheme")]
public sealed class LyrxApp : Application, Application.IActivityLifecycleCallbacks
{
#if LYRX_OVERLAY_PREVIEW
    internal const string AppLabel = "Lyrx 悬浮测试";
    internal const string MediaLabel = "Lyrx 悬浮测试 · 播放状态监听";
    internal const string ComponentPrefix = "app.lyrx.overlaytest";
#elif LYRX_PALETTE_PREVIEW
    internal const string AppLabel = "Lyrx 取色预览";
    internal const string MediaLabel = "Lyrx 取色预览 · 播放状态监听";
    internal const string ComponentPrefix = "app.lyrx.palette";
#else
    internal const string AppLabel = "@string/app_name";
    internal const string MediaLabel = "@string/media_listener_label";
    internal const string ComponentPrefix = "app.lyrx.android";
#endif
    internal const string ShareAuthority = ComponentPrefix + ".shareprovider";

    public static LyrxApp Instance { get; private set; } = null!;

    public AndroidAppSettings Settings { get; private set; } = null!;
    public AndroidNowPlayingSource NowPlaying { get; private set; } = null!;
    public BluetoothAudioMonitor BluetoothAudio { get; private set; } = null!;
    public AndroidEngineDispatcher Dispatcher { get; private set; } = null!;
    public ITranslationCache TranslationCache { get; private set; } = null!;
    public LyricsCoordinator Coordinator { get; private set; } = null!;
    public string DataDirectory { get; private set; } = "";
    private string? _appliedTrackOffsetKey;
    private int _visibleActivityCount;

    internal bool HasVisibleActivity => _visibleActivityCount > 0;
    private bool _monitorDesktopPlayback;
    internal event Action? ActivityVisibilityChanged;
    internal event Action<bool>? DesktopLyricsEnabledChanged;
    internal event Action? FloatingModeChanged;
    internal event Action<bool>? DesktopLyricsPositionLockedChanged;

    public LyrxApp(IntPtr javaReference, JniHandleOwnership transfer)
        : base(javaReference, transfer)
    {
    }

    public override void OnCreate()
    {
        base.OnCreate();
        Instance = this;

        DataDirectory = FilesDir?.AbsolutePath
            ?? GetDir("lyrx", FileCreationMode.Private)?.AbsolutePath
            ?? global::System.Environment.GetFolderPath(global::System.Environment.SpecialFolder.Personal);

        AndroidLog.Initialize(DataDirectory);
        RegisterGlobalCrashHandlers();
        AndroidLog.Write("[app] Lyrx Android starting");

        Settings = AndroidAppSettings.Load(DataDirectory);
        RegisterActivityLifecycleCallbacks(this);
        Dispatcher = new AndroidEngineDispatcher();
        NowPlaying = new AndroidNowPlayingSource(this)
        {
            TimingDiagnostics = Settings.TimingDiagnosticsEnabled,
        };
        NowPlaying.SetSource(Settings.PlaybackSource, Settings.IncludeBrowsers, Settings.PreferredSources);
        BluetoothAudio = new BluetoothAudioMonitor(this);

        var translationsDb = Path.Combine(DataDirectory, "translations.db");
        TranslationCache = new SqliteTranslationCache(translationsDb);

        Coordinator = LyricsEngineFactory.Create(
            NowPlaying,
            Dispatcher,
            CurrentConfig(),
            TranslationCache,
            log: AndroidLog.Write);

        Coordinator.ManualOffsetSeconds = Settings.ManualOffsetSeconds;
        ApplyTrackOffsetFor(NowPlaying.CurrentTrack);
        NowPlaying.TrackChanged += track => Dispatcher.Post(() => EnsureTrackOffsetSynced(track));
        foreach (var key in Settings.SuppressedTracks)
            Coordinator.SuppressedTrackKeys.Add(key);

        Coordinator.SuppressedTracksChanged += () =>
        {
            Settings.SuppressedTracks = Coordinator.SuppressedTrackKeys.ToList();
            Settings.Save();
        };

        NowPlaying.Start();
        try
        {
            BluetoothAudio.Start();
        }
        catch (Exception ex)
        {
            AndroidLog.Write($"[bluetooth] 启动监听异常: {ex}");
        }
        Coordinator.Start();
    }

    private static bool _crashHandlersRegistered;

    private static void RegisterGlobalCrashHandlers()
    {
        if (_crashHandlersRegistered) return;
        _crashHandlersRegistered = true;

        AndroidEnvironment.UnhandledExceptionRaiser += (_, e) =>
            AndroidLog.Write($"[crash] AndroidEnvironment unhandled: {e.Exception}");

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            AndroidLog.Write($"[crash] AppDomain unhandled (terminating={e.IsTerminating}): {e.ExceptionObject}");

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            AndroidLog.Write($"[crash] Unobserved task exception: {e.Exception}");
            e.SetObserved();
        };
    }

    public EngineConfig CurrentConfig()
    {
        var cacheDb = Path.Combine(DataDirectory, "lyrics_cache.db");
        var options = new TranslatorOptions(
            DeeplApiKey: Settings.DeeplApiKey,
            LibreEndpoint: Settings.LibreTranslateEndpoint,
            LibreApiKey: Settings.LibreTranslateApiKey,
            GoogleApiKey: Settings.GoogleApiKey,
            OpenRouterApiKey: Settings.OpenRouterApiKey,
            OpenRouterModel: Settings.OpenRouterModel);

        return new EngineConfig(
            EnabledLyricsSources: Settings.EnabledLyricsSources,
            TranslationEngineId: Settings.EffectiveTranslationEngine,
            TranslatorOptions: options,
            TargetLanguage: Settings.EffectiveTargetLanguage,
            ShowOnlyTargetTranslation: Settings.ShowOnlyTargetTranslation,
            ManualOffsetSeconds: Settings.ManualOffsetSeconds,
            CacheDbPath: cacheDb,
            ApiTranslationEnabled: Settings.ApiTranslationEnabled);
    }

    public void EnsureNowPlayingStarted() => NowPlaying.Start();

    internal void MonitorDesktopPlayback(bool needed)
    {
        _monitorDesktopPlayback = needed;
        NowPlaying.SetMonitoring(HasVisibleActivity || needed);
    }

    public void SaveSettings() => Settings.Save();

    internal void SetFloatingMode(FloatingMode mode)
    {
        if (Settings.Mode == mode) return;
        Settings.Mode = mode;
        SaveSettings();
        if (Settings.DesktopLyricsEnabled)
            DesktopLyricsService.RefreshNotification(this);
        FloatingModeChanged?.Invoke();
    }

    internal void SetDesktopLyricsEnabled(bool enabled)
    {
        if (Settings.DesktopLyricsEnabled == enabled) return;
        Settings.DesktopLyricsEnabled = enabled;
        SaveSettings();
        DesktopLyricsEnabledChanged?.Invoke(enabled);
    }

    internal void SetDesktopLyricsPositionLocked(bool locked)
    {
        if (Settings.DesktopLyricsPositionLocked == locked) return;
        Settings.DesktopLyricsPositionLocked = locked;
        SaveSettings();
        DesktopLyricsPositionLockedChanged?.Invoke(locked);
    }

    void IActivityLifecycleCallbacks.OnActivityStarted(Activity activity)
    {
        if (++_visibleActivityCount == 1)
        {
            NowPlaying.SetMonitoring(true);
            ActivityVisibilityChanged?.Invoke();
        }
    }

    void IActivityLifecycleCallbacks.OnActivityStopped(Activity activity)
    {
        if (--_visibleActivityCount == 0)
        {
            NowPlaying.SetMonitoring(_monitorDesktopPlayback);
            ActivityVisibilityChanged?.Invoke();
        }
    }

    void IActivityLifecycleCallbacks.OnActivityCreated(Activity activity, Bundle? savedInstanceState) { }
    void IActivityLifecycleCallbacks.OnActivityResumed(Activity activity) { }
    void IActivityLifecycleCallbacks.OnActivityPaused(Activity activity) { }
    void IActivityLifecycleCallbacks.OnActivitySaveInstanceState(Activity activity, Bundle outState) { }
    void IActivityLifecycleCallbacks.OnActivityDestroyed(Activity activity) { }

    public void SyncTranslationEngine()
    {
        LyricsEngineFactory.ApplyTranslation(Coordinator, CurrentConfig(), TranslationCache);
        Coordinator.TargetLanguage = Settings.EffectiveTargetLanguage;
        Coordinator.ShowOnlyTargetTranslation = Settings.ShowOnlyTargetTranslation;
        Coordinator.RefreshCurrentLine();
    }

    public void SyncLyricsSources()
    {
        Coordinator.SetSearchService(new LyricsSearchService(LyricsSourceRegistry.Build(Settings.EnabledLyricsSources)));
    }

    public string GetTrackStatusSummary()
    {
        var track = NowPlaying.CurrentTrack;
        var status = Coordinator.CurrentStatus;
        if (status is null)
            return track is null ? "等待音乐播放" : $"{track.Title} — {track.Artist}";
        return status.Kind switch
        {
            LyricsStatusKind.NoTrack => "等待音乐播放",
            LyricsStatusKind.HiddenByUser => $"已隐藏歌词：{status.Track}",
            LyricsStatusKind.Cache => $"来源：本地缓存 ({status.Service})",
            LyricsStatusKind.Searching => $"正在搜索：{status.Track}",
            LyricsStatusKind.Found => $"来源：{status.Service}" + (status.Quality is { } q ? $"（匹配度 {q:0.00}）" : ""),
            LyricsStatusKind.NotFound => $"未找到同步歌词：{status.Track}",
            LyricsStatusKind.Wrong => $"已标记为错误歌词：{status.Track}",
            LyricsStatusKind.Manual => $"手动选择：{status.Service}",
            LyricsStatusKind.Edited => $"用户已编辑：{status.Track}",
            _ => status.Track ?? "",
        };
    }

    public static string? TrackOffsetKey(TrackInfo? track) =>
        track is null ? null : LyricsCacheStore.MakeKey(track.Title, track.Artist);

    /// <summary>
    /// 确保引擎中的 <see cref="LyricsCoordinator.TrackOffsetSeconds"/> 与当前曲目一致，
    /// 防止前序曲目的“仅此曲”偏移残留到下一首曲目。
    /// </summary>
    public void EnsureTrackOffsetSynced(TrackInfo? track = null)
    {
        var target = track ?? NowPlaying.CurrentTrack;
        var key = TrackOffsetKey(target);
        if (string.Equals(key, _appliedTrackOffsetKey, StringComparison.Ordinal))
            return;

        _appliedTrackOffsetKey = key;
        Coordinator.TrackOffsetSeconds = Settings.GetTrackOffset(key);
    }

    public void ApplyTrackOffsetFor(TrackInfo? track)
    {
        var key = TrackOffsetKey(track);
        _appliedTrackOffsetKey = key;
        Coordinator.TrackOffsetSeconds = Settings.GetTrackOffset(key);
    }

    public void AdjustGlobalOffsetDelta(double? deltaSeconds)
    {
        var next = deltaSeconds is null
            ? 0
            : Math.Clamp(Math.Round(Settings.ManualOffsetSeconds + deltaSeconds.Value, 2), -60d, 60d);
        if (Math.Abs(next) < 0.005) next = 0;
        Settings.ManualOffsetSeconds = next;
        Coordinator.ManualOffsetSeconds = next;
        Coordinator.RefreshCurrentLine();
        Settings.Save();
    }

    public void AdjustTrackOffsetDelta(TrackInfo? track, double? deltaSeconds)
    {
        var target = track ?? NowPlaying.CurrentTrack;
        var key = TrackOffsetKey(target);
        if (string.IsNullOrEmpty(key)) return;

        var current = string.Equals(key, _appliedTrackOffsetKey, StringComparison.Ordinal)
            ? Coordinator.TrackOffsetSeconds
            : Settings.GetTrackOffset(key);
        var next = deltaSeconds is null
            ? 0
            : Math.Clamp(Math.Round(current + deltaSeconds.Value, 2), -60d, 60d);
        if (Math.Abs(next) < 0.005) next = 0;
        _appliedTrackOffsetKey = key;
        Coordinator.TrackOffsetSeconds = next;
        Settings.SetTrackOffset(key, next);
        Settings.Save();
        Coordinator.RefreshCurrentLine();
    }

    public void AdjustOffset(double? newOffsetSeconds)
    {
        Settings.ManualOffsetSeconds = newOffsetSeconds is { } v ? Math.Round(v, 2) : 0;
        Coordinator.ManualOffsetSeconds = Settings.ManualOffsetSeconds;
        Coordinator.RefreshCurrentLine();
        Settings.Save();
    }

    public override void OnTerminate()
    {
        Coordinator?.Dispose();
        BluetoothAudio?.Dispose();
        NowPlaying?.Dispose();
        base.OnTerminate();
    }
}
