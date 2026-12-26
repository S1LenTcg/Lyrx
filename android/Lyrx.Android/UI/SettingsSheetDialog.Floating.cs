using Android.App;
using Android.Content;
using Android.Views;
using Android.Widget;
using Musebase.Android.Services;

namespace Musebase.Android.UI;

internal static partial class SettingsSheetDialog
{
    private static (View Home, View Page, Action Refresh) BuildFloatingLyrics(Activity ctx, LyrxApp app,
        Dialog dialog, Action<bool> enable, Action<SubPage> openPage, FrameLayout calibration, Action syncCalibration,
        LinearLayout font, LinearLayout position, LinearLayout highlight)
    {
        var settings = app.Settings;
        var group = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        var page = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        var controls = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        var (preview, refreshDesktop) = BuildDesktopPreviewCard(ctx, app);
        var margin = UiHelpers.Dp(ctx, 21);
        calibration.AddView(preview, new FrameLayout.LayoutParams(
            Fill, UiHelpers.Dp(ctx, ctx.Resources!.Configuration!.ScreenHeightDp < 550 ? 82 : 150))
            { LeftMargin = margin, RightMargin = margin });
        dialog.Window!.DecorView!.LayoutChange += (_, e) =>
        {
            if (e.Bottom - e.Top == e.OldBottom - e.OldTop) return;
            var height = UiHelpers.Dp(ctx, e.Bottom - e.Top < UiHelpers.Dp(ctx, 550) ? 82 : 150);
            var lp = preview.LayoutParameters!;
            if (lp.Height == height) return;
            lp.Height = height;
            preview.LayoutParameters = lp;
        };
        var strip = new FrameLayout(ctx);
        calibration.AddView(strip, new FrameLayout.LayoutParams(Fill, Wrap));
        var (refreshStatus, playDemo) = BuildStatusPreview(ctx, app, strip);
        var card = CreateSection(ctx);
        group.AddView(card);
        Action<bool>? syncSwitch = null;
        var (toggle, setEnabled) = CreateToggleSwitch(ctx, settings.DesktopLyricsEnabled, value =>
        {
            enable(value);
            syncSwitch?.Invoke(settings.DesktopLyricsEnabled);
        });
        syncSwitch = setEnabled;
        toggle.ContentDescription = "启用悬浮歌词";
        card.AddView(CreateSettingRow(ctx, "桌面歌词", "离开 Lyrx 后显示", toggle));
        controls.SetPadding(0, UiHelpers.Dp(ctx, 10), 0, 0);
        card.AddView(controls);
        var (entry, summary) = ValueRow(ctx, "样式与行为", () => openPage(SubPage.Floating));
        card.AddView(entry);
        var access = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        card.AddView(access);
        var smartRequested = false;

        void RequestAccess()
        {
            if (DesktopLyricsAccessibilityService.IsConnected)
            {
                AccessChanged();
                return;
            }
            using var consent = new AlertDialog.Builder(ctx);
            consent.SetTitle(Resource.String.desktop_lyrics_auto_anchor);
            consent.SetMessage(Resource.String.desktop_lyrics_auto_anchor_disclosure);
            consent.SetNegativeButton(global::Android.Resource.String.Cancel, (_, _) => { });
            consent.SetPositiveButton("前往系统设置", (_, _) =>
            {
                try
                {
                    using var intent = new Intent(global::Android.Provider.Settings.ActionAccessibilitySettings);
                    ctx.StartActivity(intent);
                    smartRequested = true;
                }
                catch (ActivityNotFoundException)
                {
                    Toast.MakeText(ctx, "请在系统设置的无障碍页面开启 Lyrx", ToastLength.Long)?.Show();
                }
            });
            consent.Show();
        }

        void ChooseMode(string id)
        {
            var mode = Enum.Parse<FloatingMode>(id);
            smartRequested = mode == FloatingMode.Smart && !DesktopLyricsAccessibilityService.IsEnabled(ctx);
            // Keep the working overlay until permission is granted. Opening Android
            // settings is always an explicit action, never a side effect of selection.
            if (!smartRequested) app.SetFloatingMode(mode);
            Refresh();
        }

        void RefreshPreview()
        {
            var style = settings.AppearanceFor(settings.Mode);
            var detail = style.Capsule ? "半透明胶囊" : "无框描边";
            summary.Text = $"{style.FontSp} sp · {detail}";
            if (settings.StatusBarLyrics) refreshStatus();
            else refreshDesktop();
        }
        void Refresh()
        {
            controls.RemoveAllViews();
            controls.AddView(CreateSegmentedControl(ctx,
                [(nameof(FloatingMode.Free), "自由悬浮"), (nameof(FloatingMode.Smart), "智能吸附"),
                 (nameof(FloatingMode.StatusBar), "状态栏歌词")], settings.Mode.ToString(), ChooseMode, desktopModes: true));
            strip.Visibility = settings.StatusBarLyrics ? ViewStates.Visible : ViewStates.Gone;
            preview.Visibility = settings.StatusBarLyrics ? ViewStates.Gone : ViewStates.Visible;
            syncCalibration();
            page.RemoveAllViews();
            font.RemoveAllViews();
            position.RemoveAllViews();
            highlight.RemoveAllViews();
            access.RemoveAllViews();
            if ((smartRequested || settings.Mode == FloatingMode.Smart) && !DesktopLyricsAccessibilityService.IsConnected)
            {
                var granted = DesktopLyricsAccessibilityService.IsEnabled(ctx);
                var (row, _) = CreateNavSummaryRow(ctx, granted ? "智能吸附正在连接" : "开启智能吸附权限",
                    granted ? "已授权，连接后自动生效。点此检查系统设置"
                        : settings.Mode == FloatingMode.Smart ? "无障碍服务已关闭，点此重新开启"
                        : $"点此授权，开启前继续使用{settings.ModeName}", RequestAccess);
                access.AddView(row);
            }
            AddAppearanceControls(ctx, page, app, RefreshPreview, playDemo, openPage, font, position, highlight);
            RefreshPreview();
        }

        void EnabledChanged(bool enabled)
        {
            setEnabled(enabled);
            RefreshPreview();
        }
        void LockedChanged(bool _) => Refresh();
        void AccessChanged()
        {
            if (smartRequested && DesktopLyricsAccessibilityService.IsEnabled(ctx))
            {
                smartRequested = false;
                app.SetFloatingMode(FloatingMode.Smart);
            }
            Refresh();
        }
        void OnVisibilityChanged()
        {
            if (app.HasVisibleActivity && (smartRequested || settings.Mode == FloatingMode.Smart))
                AccessChanged();
        }
        void CoverChanged()
        {
            if (calibration.IsShown && settings.AppearanceFor(settings.Mode) is { Karaoke: true, ColorMode: "cover" })
                RefreshPreview();
        }
        app.NowPlaying.ArtworkChanged += CoverChanged;
        app.NowPlaying.CoverHighlightChanged += CoverChanged;
        app.ActivityVisibilityChanged += OnVisibilityChanged;
        app.DesktopLyricsEnabledChanged += EnabledChanged;
        app.DesktopLyricsPositionLockedChanged += LockedChanged;
        DesktopLyricsAccessibilityService.ConnectionChanged += AccessChanged;
        dialog.DismissEvent += (_, _) =>
        {
            app.NowPlaying.ArtworkChanged -= CoverChanged;
            app.NowPlaying.CoverHighlightChanged -= CoverChanged;
            app.ActivityVisibilityChanged -= OnVisibilityChanged;
            app.DesktopLyricsEnabledChanged -= EnabledChanged;
            app.DesktopLyricsPositionLockedChanged -= LockedChanged;
            DesktopLyricsAccessibilityService.ConnectionChanged -= AccessChanged;
        };
        Refresh();
        return (group, page, Refresh);
    }
}
