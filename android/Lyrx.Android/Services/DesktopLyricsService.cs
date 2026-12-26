using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Content.Res;
using Android.Graphics.Drawables;
using Android.OS;
using Musebase.Android.UI;
using Musebase.Engine;
using SystemSettings = Android.Provider.Settings;

namespace Musebase.Android.Services;

[Service(Name = "app.lyrx.android.DesktopLyricsService", Exported = false)]
public sealed class DesktopLyricsService : Service
{
    private const string LegacyChannelId = "desktop-lyrics";
    private const string ChannelId = "desktop-lyrics-controls";
    private const string StopAction = "app.lyrx.android.STOP_DESKTOP_LYRICS";
    private const string LockPositionAction = "app.lyrx.android.LOCK_LYRICS_POSITION";
    private const string UnlockPositionAction = "app.lyrx.android.UNLOCK_LYRICS_POSITION";
    private const string RefreshNotificationAction = "app.lyrx.android.REFRESH_DESKTOP_LYRICS_NOTIFICATION";
    private const int NotificationId = 104;
    private const int RequestCodeOpen = 104;
    private const int RequestCodeToggleLock = 105;
    private const int RequestCodeStop = 106;

    private static LyrxApp App => LyrxApp.Instance;
    private DesktopLyricsOverlay? _overlay;
    private StatusBarLyricsOverlay? _statusBar;
    private ScreenReceiver? _screenReceiver;
    private bool _started;
    private bool _screenOn;
    private readonly Handler _handler = new(Looper.MainLooper!);
    private Java.Lang.Runnable? _retryOverlay;
    private bool _retryingOverlay;

    internal static bool HasOverlayPermission(Context context) => SystemSettings.CanDrawOverlays(context);

    internal static bool HasNotificationPermission(Context context)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(33)
            && context.CheckSelfPermission(global::Android.Manifest.Permission.PostNotifications) != Permission.Granted)
        {
            return false;
        }

        var manager = context.GetSystemService(NotificationService) as NotificationManager;
        return manager?.AreNotificationsEnabled() ?? true;
    }

    internal static bool TryStart(Context context)
    {
        if (!HasOverlayPermission(context)) return false;

        try
        {
            using var intent = new Intent(context, typeof(DesktopLyricsService));
            return context.StartForegroundService(intent) is not null;
        }
        catch (Exception ex)
        {
            AndroidLog.Write($"[desktop-lyrics] 无法启动服务: {ex}");
            return false;
        }
    }

    internal static void RefreshNotification(Context context)
    {
        if (!HasOverlayPermission(context)) return;

        try
        {
            using var intent = new Intent(context, typeof(DesktopLyricsService));
            intent.SetAction(RefreshNotificationAction);
            context.StartForegroundService(intent);
        }
        catch (Exception ex)
        {
            AndroidLog.Write($"[desktop-lyrics] 无法刷新通知: {ex}");
        }
    }

    internal static void Stop(Context context)
    {
        using var intent = new Intent(context, typeof(DesktopLyricsService));
        context.StopService(intent);
    }

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        if (intent?.Action == StopAction)
        {
            Disable();
            return StartCommandResult.NotSticky;
        }

        try
        {
            if (App.Settings.DesktopLyricsEnabled && App.Settings.Mode == FloatingMode.Free && HasOverlayPermission(this)
                && intent?.Action is LockPositionAction or UnlockPositionAction)
            {
                App.SetDesktopLyricsPositionLocked(intent.Action == LockPositionAction);
            }

            if (!_started)
            {
                using var notification = CreateNotification();
                if (OperatingSystem.IsAndroidVersionAtLeast(34))
                    StartForeground(NotificationId, notification, ForegroundService.TypeSpecialUse);
                else
                    StartForeground(NotificationId, notification);

                if (!App.Settings.DesktopLyricsEnabled || !HasOverlayPermission(this))
                {
                    Disable();
                    return StartCommandResult.NotSticky;
                }

                _started = true;
                App.NowPlaying.ReconnectNotificationListener();
                App.Coordinator.StateChanged += Refresh;
                App.Coordinator.StatusChanged += LogLyricsStatus;
                App.Coordinator.LineProgressChanged += UpdateProgress;
                App.ActivityVisibilityChanged += RefreshCurrentState;
                App.NowPlaying.ArtworkChanged += RefreshCoverColor;
                App.NowPlaying.CoverHighlightChanged += RefreshCoverColor;
                App.DesktopLyricsPositionLockedChanged += OnPositionLockChanged;
                DesktopLyricsAccessibilityService.PageChanged += RefreshCurrentState;
                var receiver = new ScreenReceiver(this);
                using var filter = new IntentFilter(Intent.ActionScreenOn);
                filter.AddAction(Intent.ActionScreenOff);
                filter.AddAction(Intent.ActionUserPresent);
                if (OperatingSystem.IsAndroidVersionAtLeast(33))
                    RegisterReceiver(receiver, filter, ReceiverFlags.NotExported);
                else
                    RegisterReceiver(receiver, filter);
                _screenReceiver = receiver;
                RefreshScreenState();
                if (intent is null)
                    AndroidLog.Write("[desktop-lyrics] 系统已恢复桌面歌词服务");
            }
            else if (intent?.Action == RefreshNotificationAction)
            {
                UpdateNotification();
            }

            RefreshCurrentState();
        }
        catch (Exception ex)
        {
            AndroidLog.Write($"[desktop-lyrics] 无法启动前台服务: {ex}");
            StopSelf();
            return StartCommandResult.NotSticky;
        }

        return StartCommandResult.Sticky;
    }

    public override void OnConfigurationChanged(Configuration? newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        DesktopLyricsAccessibilityService.Observe(false);
        RemoveOverlay();
        RefreshCurrentState();
    }

    public override void OnDestroy()
    {
        _started = false;
        if (_retryOverlay is { } retry)
        {
            _handler.RemoveCallbacks(retry);
            retry.Dispose();
            _retryOverlay = null;
        }
        _handler.Dispose();
        if (_screenReceiver is { } receiver)
        {
            UnregisterReceiver(receiver);
            receiver.Dispose();
            _screenReceiver = null;
        }
        App.Coordinator.StateChanged -= Refresh;
        App.Coordinator.StatusChanged -= LogLyricsStatus;
        App.Coordinator.LineProgressChanged -= UpdateProgress;
        App.ActivityVisibilityChanged -= RefreshCurrentState;
        App.NowPlaying.ArtworkChanged -= RefreshCoverColor;
        App.NowPlaying.CoverHighlightChanged -= RefreshCoverColor;
        App.DesktopLyricsPositionLockedChanged -= OnPositionLockChanged;
        DesktopLyricsAccessibilityService.PageChanged -= RefreshCurrentState;
        DesktopLyricsAccessibilityService.Observe(false);
        App.MonitorDesktopPlayback(false);
        RemoveOverlay();
        StopForeground(StopForegroundFlags.Remove);
        base.OnDestroy();
    }

    private void RemoveOverlay()
    {
        RemoveStatusBar();
        var overlay = _overlay;
        _overlay = null;
        try
        {
            overlay?.Hide();
        }
        catch (Exception ex)
        {
            AndroidLog.Write($"[desktop-lyrics] 无法移除悬浮窗: {ex}");
        }
    }

    private void RemoveStatusBar()
    {
        var strip = _statusBar;
        _statusBar = null;
        try { strip?.Hide(); }
        catch (Exception ex) { AndroidLog.Write($"[desktop-lyrics] 无法移除状态栏歌词: {ex}"); }
    }

    private static void LogLyricsStatus(LyricsStatus status)
    {
        if (App.NowPlaying.TimingDiagnostics && App.Settings.StatusBarLyrics)
            AndroidLog.Write($"[status-lyrics] 歌词状态={status.Kind} 播放中={App.NowPlaying.IsPlaying}");
    }

    private void UpdateProgress(double elapsed)
    {
        _statusBar?.UpdateProgress(elapsed);
        _overlay?.UpdateProgress(elapsed);
    }

    private void RefreshCoverColor()
    {
        var settings = App.Settings;
        if (settings.AppearanceFor(settings.Mode) is { Karaoke: true, ColorMode: "cover" } ||
            (settings.Mode == FloatingMode.Smart && settings.SmartStatusBarFallback &&
                settings.StatusBarStyle is { Karaoke: true, ColorMode: "cover" }))
            RefreshCurrentState();
    }

    private void RefreshCurrentState() => Refresh(App.Coordinator.CurrentState);

    private void RefreshScreenState()
    {
        var power = (PowerManager?)GetSystemService(PowerService);
        _screenOn = power?.IsInteractive ?? true;
        App.MonitorDesktopPlayback(_screenOn);
        if (_screenOn)
        {
            App.EnsureNowPlayingStarted();
            App.Coordinator.RefreshCurrentLine();
        }
        RefreshCurrentState();
    }

    private sealed class ScreenReceiver(DesktopLyricsService owner) : BroadcastReceiver
    {
        public override void OnReceive(Context? context, Intent? intent) => owner.RefreshScreenState();
    }

    private void OnPositionLockChanged(bool locked)
    {
        RefreshCurrentState();
        if (!App.Settings.DesktopLyricsEnabled) return;

        UpdateNotification();
    }

    private void UpdateNotification()
    {
        using var notification = CreateNotification();
        var manager = (NotificationManager)GetSystemService(NotificationService)!;
        manager.Notify(NotificationId, notification);
    }

    private void Refresh(PlaybackViewState state)
    {
        if (!_started) return;

        if (!HasOverlayPermission(this))
        {
            Disable();
            return;
        }

        try
        {
            var settings = App.Settings;
            var original = state.LineContent?.Trim();
            var hideInLandscape = settings.StatusBarLyrics
                ? settings.StatusBarStyle.HideInLandscape : settings.DesktopStyle.HideInLandscape;
            var canShow = settings.DesktopLyricsEnabled && _screenOn && !App.HasVisibleActivity
                && !(hideInLandscape
                    && Resources?.Configuration?.Orientation == global::Android.Content.Res.Orientation.Landscape);
            if (!canShow || !state.IsPlaying || string.IsNullOrEmpty(original)
                || App.Coordinator.LyricsFor(App.NowPlaying.CurrentTrack) is null)
            {
                if (_overlay is not null && global::Android.Util.Log.IsLoggable("LyrxAnchor", global::Android.Util.LogPriority.Debug))
                    global::Android.Util.Log.Debug("LyrxAnchor", $"suspend allowed={canShow} playing={state.IsPlaying} empty={string.IsNullOrEmpty(original)}");
                DesktopLyricsAccessibilityService.Observe(false);
                _overlay?.Hide();
                if (canShow && settings.StatusBarLyrics) _statusBar?.Suspend();
                else _statusBar?.Hide();
                return;
            }

            if (settings.StatusBarLyrics)
            {
                DesktopLyricsAccessibilityService.Observe(false);
                _overlay?.Hide();
                _statusBar ??= new StatusBarLyricsOverlay(this);
                _statusBar.Render(state, settings.StatusBarStyle);
                return;
            }

            _statusBar?.Hide();
            var translation = (settings.DesktopStyle.ShowTranslation ?? settings.ShowTranslation)
                ? state.LineTranslation?.Trim() : null;
            if (settings.HideSameTranslation && string.Equals(original, translation, StringComparison.OrdinalIgnoreCase))
                translation = null;

            DesktopLyricsAccessibilityService.Observe(settings.DesktopLyricsAutoAnchor);
            GetOverlay().Render(state, original, translation, DesktopLyricsAccessibilityService.Page);
        }
        catch (Exception ex)
        {
            OnOverlayError(ex);
        }
    }

    private void Disable()
    {
        App.SetDesktopLyricsEnabled(false);
        StopSelf();
    }

    private void OnOverlayError(Exception error)
    {
        AndroidLog.Write($"[desktop-lyrics] 悬浮歌词显示失败: {error}");
        RemoveOverlay();
        if (_retryOverlay is not null || _retryingOverlay) return;

        _retryOverlay = new Java.Lang.Runnable(() =>
        {
            var retry = _retryOverlay;
            _retryOverlay = null;
            _retryingOverlay = true;
            try { RefreshCurrentState(); }
            finally
            {
                _retryingOverlay = false;
                retry?.Dispose();
            }
        });
        _handler.PostDelayed(_retryOverlay, 750);
    }

    private DesktopLyricsOverlay GetOverlay() => _overlay ??= new DesktopLyricsOverlay(this, App.Settings,
        () => App.SetDesktopLyricsPositionLocked(true), Disable, OnOverlayError,
        DesktopLyricsAccessibilityService.ConfirmPlacement);

    private Notification CreateNotification()
    {
        var manager = (NotificationManager)GetSystemService(NotificationService)!;
        manager.DeleteNotificationChannel(LegacyChannelId);
        using var channel = new NotificationChannel(ChannelId, GetString(Resource.String.desktop_lyrics), NotificationImportance.Default);
        channel.SetShowBadge(false);
        channel.SetSound(null, null);
        channel.EnableVibration(false);
        manager.CreateNotificationChannel(channel);

        const PendingIntentFlags piFlags = PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable;
        using var openIntent = new Intent(this, typeof(MainActivity));
        openIntent.AddFlags(ActivityFlags.ClearTop | ActivityFlags.SingleTop);
        using var open = PendingIntent.GetActivity(this, RequestCodeOpen, openIntent, piFlags);
        using var stopIntent = new Intent(this, typeof(DesktopLyricsService));
        stopIntent.SetAction(StopAction);
        using var stop = PendingIntent.GetService(this, RequestCodeStop, stopIntent, piFlags);
        using var stopIcon = Icon.CreateWithResource(this, Resource.Drawable.ic_stat_lyrics);
        var stopLabel = App.Settings.StatusBarLyrics ? "关闭状态栏歌词" : GetString(Resource.String.desktop_lyrics_stop);
        using var action = new Notification.Action.Builder(stopIcon, stopLabel, stop).Build();
        var locked = App.Settings.DesktopLyricsPositionLocked;
        using var positionIntent = new Intent(this, typeof(DesktopLyricsService));
        positionIntent.SetAction(locked ? UnlockPositionAction : LockPositionAction);
        using var position = PendingIntent.GetService(this, RequestCodeToggleLock, positionIntent, piFlags);
        var positionLabel = locked ? Resource.String.desktop_lyrics_unlock_position : Resource.String.desktop_lyrics_lock_position;
        using var positionAction = new Notification.Action.Builder(stopIcon, GetString(positionLabel), position).Build();
        using var builder = new Notification.Builder(this, ChannelId);
        builder.SetSmallIcon(Resource.Drawable.ic_stat_lyrics)
            .SetContentTitle(App.Settings.StatusBarLyrics ? App.Settings.ModeName : $"悬浮歌词 · {App.Settings.ModeName}")
            .SetContentText(GetString(Resource.String.desktop_lyrics_notification_text))
            .SetContentIntent(open)
            .SetVisibility(NotificationVisibility.Public)
            .SetOngoing(true)
            .SetOnlyAlertOnce(true)
            .AddAction(action);
        if (App.Settings.Mode == FloatingMode.Free)
            builder.AddAction(positionAction);
        if (OperatingSystem.IsAndroidVersionAtLeast(31))
            builder.SetForegroundServiceBehavior((int)NotificationForegroundService.Immediate);
        return builder.Build();
    }
}
