using Android.App;
using Android.Animation;
using Android.Content.Res;
using Android.Util;
using Android.Views;
using Android.Widget;
using Musebase.Android.Services;
using Musebase.Engine;

namespace Musebase.Android.UI;

internal static partial class SettingsSheetDialog
{
    private static int StatusBarTopInset(Activity activity, int minimum)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            using var metrics = activity.WindowManager!.CurrentWindowMetrics;
            using var safe = metrics.WindowInsets.GetInsetsIgnoringVisibility(
                WindowInsets.Type.StatusBars() | WindowInsets.Type.DisplayCutout());
            return Math.Max(minimum, safe.Top);
        }
        var resources = activity.Resources!;
        var id = resources.GetIdentifier("status_bar_height", "dimen", "android");
        return Math.Max(minimum, id == 0 ? UiHelpers.Dp(activity, 24) : resources.GetDimensionPixelSize(id));
    }

    private static (Action Refresh, Action PlayDemo) BuildStatusPreview(Activity ctx, LyrxApp app, FrameLayout calibration)
    {
        var style = app.Settings.StatusBarStyle;
        var preview = new StatusBarLyricsView(ctx);
        preview.Alpha = DesktopLyricsOverlay.TouchThroughAlpha(ctx);
        var demo = ValueAnimator.OfFloat(0f, 6f)!;
        demo.SetDuration(6000);
        demo.SetInterpolator(new global::Android.Views.Animations.LinearInterpolator());
        demo.Update += (_, _) =>
        {
            if (!preview.IsShown)
            {
                demo.Cancel();
                return;
            }
            preview.UpdateProgress(6 * demo.AnimatedFraction, interpolate: false);
        };
        calibration.ViewDetachedFromWindow += (_, _) => demo.Cancel();
        calibration.AddView(Artwork(ctx, 8, dim: true), new FrameLayout.LayoutParams(Fill, UiHelpers.Dp(ctx, 100)));
        calibration.AddView(preview);
        void PlacePreview()
        {
            if (calibration.Width <= 0) return;
            var placement = style.Place(calibration.Width, ctx.Resources!.DisplayMetrics!.Density);
            preview.LayoutParameters = new FrameLayout.LayoutParams(placement.Width,
                ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.Left)
            {
                LeftMargin = placement.Left,
                TopMargin = UiHelpers.Dp(ctx, style.GapDp),
            };
        }
        calibration.LayoutChange += (_, e) =>
        {
            if (e.Right - e.Left != e.OldRight - e.OldLeft) PlacePreview();
        };
        void ShowSample() => preview.ShowSample(
            style.PreferTranslation ? "风把夜色吹向街口" : "Wind carries dusk to the corner",
            style.Karaoke && !style.PreferTranslation);
        demo.AnimationEnd += (_, _) => ShowSample();
        void Refresh()
        {
            demo.Cancel();
            preview.ApplyStyle(style);
            ShowSample();
            PlacePreview();
        }
        void PlayDemo()
        {
            demo.Cancel();
            if (!ValueAnimator.AreAnimatorsEnabled())
            {
                Toast.MakeText(ctx, "系统动画已关闭，长句将以省略号截断", ToastLength.Short)?.Show();
                return;
            }
            const string text = "沿着安静的街道走过路口，看着远处的灯光一盏一盏亮起，夜风吹过河岸，星光落在窗边";
            var marks = new KaraokeMark[] { new(0, 0), new(7, 1.1), new(12, 1.8), new(19, 2.8),
                new(26, 3.9), new(33, 4.8), new(text.Length, 5.8) };
            preview.SetLine(StatusBarLine.From(PlaybackViewState.Empty with
            {
                LineContent = text,
                LineTranslation = "Walking down a quiet street, I see the lights come on one by one across the river.",
                LineSpanSeconds = 6,
                Karaoke = marks,
            }, style));
            demo.Start();
        }
        return (Refresh, PlayDemo);
    }

    private static void AddAppearanceControls(Activity ctx, LinearLayout page, LyrxApp app,
        Action refreshPreview, Action playDemo, Action<SubPage> navigate,
        LinearLayout appearance, LinearLayout position, LinearLayout highlight)
    {
        var settings = app.Settings;
        var style = settings.AppearanceFor(settings.Mode);
        var card = CreateSection(ctx, verticalPadDp: 4);
        var (appearanceRow, fontValue) = ValueRow(ctx, "字体与背景", () => navigate(SubPage.Font));
        var (positionRow, positionValue) = ValueRow(ctx, "状态栏位置", () => navigate(SubPage.Position));
        void UpdateDetails()
        {
            fontValue.Text = $"{style.FontSp} sp · {(style.Capsule ? "半透明胶囊" : "无框描边")}";
            if (style is StatusBarLyricsOptions bar)
                positionValue.Text = $"顶部 {bar.GapDp} dp · 宽度 {bar.WidthPercent}%";
        }
        UpdateDetails();
        page.AddView(card);
        void Save()
        {
            settings.Save();
            UpdateDetails();
            refreshPreview();
        }
        void Toggle(string title, string? detail, bool current, Action<bool> change)
        {
            var (toggle, _) = CreateToggleSwitch(ctx, current, value => { change(value); Save(); });
            toggle.ContentDescription = title;
            if (card.ChildCount > 0) card.AddView(MakeHairline(ctx, 6));
            card.AddView(CreateSettingRow(ctx, title, detail, toggle));
        }

        var palette = BuildHighlightPalette(ctx, style, refreshPreview, app.SaveSettings, highlight, () => navigate(SubPage.Highlight));
        void SyncPalette() => palette.Visibility = style.Karaoke ? ViewStates.Visible : ViewStates.Gone;
        Toggle("逐字高亮", null, style.Karaoke, value =>
        {
            style.Karaoke = value;
            SyncPalette();
        });
        SyncPalette();
        card.AddView(palette);
        card.AddView(MakeHairline(ctx, 0));
        card.AddView(appearanceRow);
        if (style is StatusBarLyricsOptions)
        {
            card.AddView(MakeHairline(ctx, 0));
            card.AddView(positionRow);
        }
        if (style is FloatingLyricsStyle floating)
            Toggle("显示译文", null, floating.ShowTranslation ?? settings.ShowTranslation, v => floating.ShowTranslation = v);
        else if (style is StatusBarLyricsOptions strip)
        {
            Toggle("优先译文", "有译文时只显示译文，逐字高亮仅用于原文", strip.PreferTranslation,
                v => strip.PreferTranslation = v);
            card.AddView(CreateActionRowButton(ctx, "预览长句", AccentGreen, playDemo));
        }

        var reset = new List<Action>();
        void Slider(LinearLayout group, string title, string unit, int min, int max, int value, int defaultValue, Action<int> change)
        {
            var label = new TextView(ctx) { Text = $"{value} {unit}" };
            label.SetTextSize(ComplexUnitType.Sp, 13);
            label.SetTextColor(TextMuted);
            group.AddView(CreateSettingRow(ctx, title, null, label, wrapRightWidth: true));
            var slider = new SeekBar(ctx)
            {
                Max = max - min,
                Progress = value - min,
                ContentDescription = title,
                ProgressTintList = ColorStateList.ValueOf(AccentGreen),
                ThumbTintList = ColorStateList.ValueOf(AccentGreen),
            };
            var dragging = false;
            slider.StartTrackingTouch += (_, _) => dragging = true;
            slider.StopTrackingTouch += (_, _) =>
            {
                dragging = false;
                app.Settings.Save();
            };
            slider.ProgressChanged += (_, e) =>
            {
                var next = min + e.Progress;
                label.Text = $"{next} {unit}";
                change(next);
                UpdateDetails();
                refreshPreview();
                if (!dragging && e.FromUser) app.Settings.Save();
            };
            reset.Add(() => slider.Progress = defaultValue - min);
            group.AddView(slider, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, UiHelpers.Dp(ctx, 40)));
        }

        LyricsAppearance defaults = settings.StatusBarLyrics ? new StatusBarLyricsOptions() : new FloatingLyricsStyle();
        Slider(appearance, "字号", "sp", 10, 20, style.FontSp, defaults.FontSp, v => style.FontSp = v);
        Slider(appearance, "不透明度", "%", 30, 100, style.Opacity, defaults.Opacity, v => style.Opacity = v);
        appearance.AddView(CreateSubLabel(ctx, "字重"));
        appearance.AddView(CreateSegmentedControl(ctx,
            [("400", "常规"), ("500", "适中"), ("600", "半粗"), ("700", "粗体")],
            style.Weight.ToString(), id => { style.Weight = int.Parse(id); Save(); }));
        appearance.AddView(CreateGroupHeader(ctx, "歌词背景", 24));
        appearance.AddView(CreateSegmentedControl(ctx, [("plain", "无框描边"), ("capsule", "半透明胶囊")],
            style.Capsule ? "capsule" : "plain", id => { style.Capsule = id == "capsule"; Save(); }));
        void AddReset(LinearLayout group)
        {
            var actions = reset.ToArray();
            reset.Clear();
            group.AddView(CreateActionRowButton(ctx, "恢复本组滑块默认值", AccentGreen, () =>
            {
                foreach (var restore in actions) restore();
                Save();
            }));
        }
        AddReset(appearance);
        if (style is StatusBarLyricsOptions status)
        {
            position.AddView(CreateGroupHeader(ctx, "位置", 12));
            var initial = new StatusBarLyricsOptions();
            Slider(position, "顶部间距", "dp", 0, 64, status.GapDp, initial.GapDp, v => status.GapDp = v);
            Slider(position, "水平偏移", "dp", -80, 80, status.OffsetDp, initial.OffsetDp, v => status.OffsetDp = v);
            Slider(position, "显示宽度", "%", 40, 100, status.WidthPercent, initial.WidthPercent, v => status.WidthPercent = v);
            AddReset(position);
        }
        card.AddView(CreateGroupHeader(ctx, "显示行为", 20));
        if (settings.Mode == FloatingMode.Free)
            Toggle("锁定歌词位置", settings.DesktopLyricsPositionLocked
                ? "触摸穿透，可从通知解锁" : "上下拖动调整位置，长按歌词打开菜单",
                settings.DesktopLyricsPositionLocked, app.SetDesktopLyricsPositionLocked);
        if (settings.Mode == FloatingMode.Smart)
            Toggle("空间不足时使用状态栏歌词", "沿用状态栏的样式和位置，关闭后无空位时隐藏",
                settings.SmartStatusBarFallback, v => settings.SmartStatusBarFallback = v);
        Toggle("横屏自动隐藏", null, style.HideInLandscape, v => style.HideInLandscape = v);
        card.AddView(MakeHairline(ctx, 6));
        card.AddView(CreateActionRowButton(ctx, "将当前样式应用到其他模式", AccentGreen, () =>
        {
            var targets = Enum.GetValues<FloatingMode>().Where(m => m != settings.Mode).ToArray();
            var labels = targets.Select(AndroidAppSettings.NameFor).Append("其他两种模式").ToArray();
            using var picker = new AlertDialog.Builder(ctx);
            picker.SetTitle("复制字体、背景、不透明度和高亮到…");
            picker.SetItems(labels, (_, e) =>
            {
                foreach (var mode in targets)
                    if (e.Which == targets.Length || mode == targets[e.Which])
                        style.CopyAppearanceTo(settings.AppearanceFor(mode));
                settings.Save();
                Toast.MakeText(ctx, $"已应用到{labels[e.Which]}", ToastLength.Short)?.Show();
            });
            picker.SetNegativeButton(global::Android.Resource.String.Cancel, (_, _) => { });
            picker.Show();
        }));
    }
}
