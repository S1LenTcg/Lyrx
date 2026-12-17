using Android.App;
using Android.Content;
using Android.Views;
using Android.Widget;
using Musebase.Android.Services;

namespace Musebase.Android.UI;

internal static partial class SettingsSheetDialog
{
    private static (View View, Action Refresh) BuildFloatingLyrics(Activity ctx, LyrxApp app,
        Dialog dialog, Action<bool> enable, Action openStatusBar)
    {
        var settings = app.Settings;
        var group = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        group.AddView(CreateGroupHeader(ctx, "悬浮歌词"));
        var (preview, refreshPreview) = BuildDesktopPreviewCard(ctx, app);
        group.AddView(preview, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = UiHelpers.Dp(ctx, 10),
        });
        var card = CreateCard(ctx);
        group.AddView(card);
        Action<bool>? syncSwitch = null;
        var (toggle, setEnabled) = CreateToggleSwitch(ctx, settings.DesktopLyricsEnabled, value =>
        {
            enable(value);
            syncSwitch?.Invoke(settings.DesktopLyricsEnabled);
        });
        syncSwitch = setEnabled;
        toggle.ContentDescription = "启用悬浮歌词";
        card.AddView(CreateSettingRow(ctx, "启用悬浮歌词",
            "离开 Lyrx 后显示 · 可从通知或快捷磁贴关闭", toggle));
        card.AddView(MakeHairline(ctx, 12));
        var controls = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        card.AddView(controls);
        var waitingForAccess = false;

        void RequestAccess()
        {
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
                    waitingForAccess = true;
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
            waitingForAccess = false;
            var mode = Enum.Parse<FloatingMode>(id);
            if (mode == FloatingMode.Smart && !DesktopLyricsAccessibilityService.IsConnected)
            {
                // Keep the current mode until Android confirms a successful connection.
                Refresh();
                RequestAccess();
                return;
            }
            app.SetFloatingMode(mode);
            Refresh();
        }

        void Refresh()
        {
            refreshPreview();
            controls.RemoveAllViews();
            controls.AddView(CreateSegmentedControl(ctx,
                [(nameof(FloatingMode.Free), "自由悬浮"), (nameof(FloatingMode.Smart), "智能吸附"),
                 (nameof(FloatingMode.StatusBar), "状态栏歌词")], settings.Mode.ToString(), ChooseMode));
            if (settings.Mode == FloatingMode.StatusBar)
            {
                var style = settings.StatusBarStyle;
                var (row, _) = CreateNavSummaryRow(ctx, "外观、逐字颜色与位置",
                    $"{style.FontSp} sp · 宽度 {style.WidthPercent}% · 顶部间距 {style.GapDp} dp", openStatusBar);
                controls.AddView(row);
                return;
            }

            controls.AddView(MakeHairline(ctx, 12));
            if (settings.Mode == FloatingMode.Free)
            {
                var (lockToggle, _) = CreateToggleSwitch(ctx, settings.DesktopLyricsPositionLocked,
                    app.SetDesktopLyricsPositionLocked);
                lockToggle.ContentDescription = "锁定歌词位置";
                controls.AddView(CreateSettingRow(ctx, "锁定歌词位置", settings.DesktopLyricsPositionLocked
                    ? "触摸穿透，可从通知解锁" : "上下拖动调整位置，长按歌词打开菜单", lockToggle));
            }
            else if (!DesktopLyricsAccessibilityService.IsConnected)
            {
                var (row, _) = CreateNavSummaryRow(ctx, "开启智能吸附权限",
                    "需先在系统无障碍设置中开启 Lyrx", RequestAccess);
                controls.AddView(row);
            }
            else
            {
                controls.AddView(CreateGroupHeader(ctx, "长句跟随播放滚动，空间不足时收起译文、缩小字号", 0));
            }
            AddFloatingAppearance(ctx, controls, settings, refreshPreview);
        }

        void EnabledChanged(bool enabled)
        {
            setEnabled(enabled);
            refreshPreview();
        }
        void LockedChanged(bool _) => Refresh();
        void AccessChanged()
        {
            if (waitingForAccess && DesktopLyricsAccessibilityService.IsConnected)
            {
                waitingForAccess = false;
                app.SetFloatingMode(FloatingMode.Smart);
            }
            Refresh();
        }
        app.DesktopLyricsEnabledChanged += EnabledChanged;
        app.DesktopLyricsPositionLockedChanged += LockedChanged;
        DesktopLyricsAccessibilityService.ConnectionChanged += AccessChanged;
        dialog.DismissEvent += (_, _) =>
        {
            app.DesktopLyricsEnabledChanged -= EnabledChanged;
            app.DesktopLyricsPositionLockedChanged -= LockedChanged;
            DesktopLyricsAccessibilityService.ConnectionChanged -= AccessChanged;
        };
        Refresh();
        return (group, Refresh);
    }

    private static void AddFloatingAppearance(Activity ctx, LinearLayout controls,
        AndroidAppSettings settings, Action refreshPreview)
    {
        var style = settings.DesktopStyle;
        void Save()
        {
            settings.Save();
            refreshPreview();
        }
        void Choice(string title, (string Id, string Label)[] choices, string current, Action<string> set)
        {
            controls.AddView(MakeHairline(ctx, 11));
            controls.AddView(CreateGroupHeader(ctx, title, 0));
            controls.AddView(CreateSegmentedControl(ctx, choices, current, id => { set(id); Save(); }));
        }
        Choice("背景样式", [("plain", "无框描边"), ("capsule", "半透明胶囊")],
            style.Capsule ? "capsule" : "plain", id => style.Capsule = id == "capsule");
        Choice("歌词字号", [("compact", "紧凑"), ("normal", "标准"), ("large", "偏大")],
            style.TextSize, id => style.TextSize = id);

        void Toggle(string title, bool value, Action<bool> set)
        {
            var (toggle, _) = CreateToggleSwitch(ctx, value, enabled => { set(enabled); Save(); });
            toggle.ContentDescription = title;
            controls.AddView(MakeHairline(ctx, 12));
            controls.AddView(CreateSettingRow(ctx, title, null, toggle));
        }
        Toggle("显示译文", style.ShowTranslation ?? settings.ShowTranslation, value => style.ShowTranslation = value);
        if (settings.Mode == FloatingMode.Smart)
        {
            var (fallback, _) = CreateToggleSwitch(ctx, settings.SmartStatusBarFallback, value =>
            {
                settings.SmartStatusBarFallback = value;
                Save();
            });
            fallback.ContentDescription = "空间不足时使用状态栏歌词";
            controls.AddView(MakeHairline(ctx, 12));
            controls.AddView(CreateSettingRow(ctx, "空间不足时使用状态栏歌词",
                "沿用状态栏位置，可能遮住页面内容。关闭后无空位时隐藏", fallback));
        }
        Toggle("横屏时自动隐藏", style.HideInLandscape, value => style.HideInLandscape = value);
    }
}
