using Android.App;
using Android.Content;
using Android.Service.QuickSettings;

namespace Musebase.Android.Services;

[Service(Name = "app.lyrx.android.DesktopLyricsTileService", Exported = true,
    Label = "@string/desktop_lyrics", Icon = "@drawable/ic_stat_lyrics",
    Permission = "android.permission.BIND_QUICK_SETTINGS_TILE")]
[IntentFilter(["android.service.quicksettings.action.QS_TILE"])]
[MetaData("android.service.quicksettings.TOGGLEABLE_TILE", Value = "true")]
public sealed class DesktopLyricsTileService : TileService
{
    internal const string EnableFromTileAction = "app.lyrx.android.ENABLE_DESKTOP_LYRICS_FROM_TILE";

    public override void OnStartListening()
    {
        base.OnStartListening();
        LyrxApp.Instance.DesktopLyricsEnabledChanged -= UpdateTile;
        LyrxApp.Instance.DesktopLyricsEnabledChanged += UpdateTile;
        LyrxApp.Instance.FloatingModeChanged -= RefreshMode;
        LyrxApp.Instance.FloatingModeChanged += RefreshMode;
        UpdateTile(LyrxApp.Instance.Settings.DesktopLyricsEnabled);
    }

    public override void OnStopListening()
    {
        LyrxApp.Instance.FloatingModeChanged -= RefreshMode;
        LyrxApp.Instance.DesktopLyricsEnabledChanged -= UpdateTile;
        base.OnStopListening();
    }

    public override void OnDestroy()
    {
        LyrxApp.Instance.FloatingModeChanged -= RefreshMode;
        LyrxApp.Instance.DesktopLyricsEnabledChanged -= UpdateTile;
        base.OnDestroy();
    }

    public override void OnClick()
    {
        base.OnClick();
        if (IsLocked)
            UnlockAndRun(new Java.Lang.Runnable(Toggle));
        else
            Toggle();
    }

    private void Toggle()
    {
        var app = LyrxApp.Instance;
        if (app.Settings.DesktopLyricsEnabled)
        {
            app.SetDesktopLyricsEnabled(false);
            DesktopLyricsService.Stop(this);
            UpdateTile(false);
            return;
        }

        if (DesktopLyricsService.HasOverlayPermission(this))
        {
            app.SetDesktopLyricsEnabled(true);
            if (DesktopLyricsService.TryStart(this))
            {
                UpdateTile(true);
                return;
            }
            app.SetDesktopLyricsEnabled(false);
        }
        OpenEnableActivity();
    }

    private void RefreshMode() => UpdateTile(LyrxApp.Instance.Settings.DesktopLyricsEnabled);

    private void UpdateTile(bool enabled)
    {
        using var tile = QsTile;
        if (tile is null) return;
        tile.State = enabled ? TileState.Active : TileState.Inactive;
        if (OperatingSystem.IsAndroidVersionAtLeast(29))
            tile.Subtitle = LyrxApp.Instance.Settings.ModeName;
        tile.UpdateTile();
    }

    private void OpenEnableActivity()
    {
        using var intent = new Intent(this, typeof(MainActivity))
            .SetAction(EnableFromTileAction)!
            .AddFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop | ActivityFlags.SingleTop)!;
        if (OperatingSystem.IsAndroidVersionAtLeast(34))
        {
            using var pending = PendingIntent.GetActivity(this, 107, intent,
                PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
            if (pending is not null) StartActivityAndCollapse(pending);
        }
        else
        {
            StartActivityAndCollapse(intent);
        }
    }
}
