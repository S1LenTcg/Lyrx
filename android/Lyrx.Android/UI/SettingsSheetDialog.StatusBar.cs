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

    private static LinearLayout BuildStatusBarPage(Activity ctx, LyrxApp app, FrameLayout calibration)
    {
        var style = app.Settings.StatusBarStyle;
        var page = new LinearLayout(ctx) { Orientation = global::Android.Widget.Orientation.Vertical };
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
        calibration.SetMinimumHeight(UiHelpers.Dp(ctx, 102));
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
        void ShowSample() => preview.ShowSample(style, "Starlight falls across the window", "星光落在窗边，夜色渐渐安静");
        demo.AnimationEnd += (_, _) => ShowSample();
        void Refresh()
        {
            demo.Cancel();
            preview.ApplyStyle(style);
            ShowSample();
            PlacePreview();
        }
        void Save()
        {
            Refresh();
            app.Settings.Save();
        }
        Refresh();

        page.AddView(CreateGroupHeader(ctx, "逐字高亮"));
        var karaoke = CreateCard(ctx);
        page.AddView(karaoke);
        var palette = BuildHighlightPalette(ctx, style, preview, app.SaveSettings);
        palette.Visibility = style.Karaoke ? ViewStates.Visible : ViewStates.Gone;
        var (karaokeSwitch, _) = CreateToggleSwitch(ctx, style.Karaoke, enabled =>
        {
            style.Karaoke = enabled;
            palette.Visibility = enabled ? ViewStates.Visible : ViewStates.Gone;
            Save();
        });
        karaokeSwitch.ContentDescription = "逐字高亮";
        karaoke.AddView(CreateSettingRow(ctx, "高亮已唱部分", "原文有逐字时间轴时生效，译文按整句滚动", karaokeSwitch));
        karaoke.AddView(palette);
        karaoke.AddView(MakeHairline(ctx, 8));
        karaoke.AddView(CreateActionRowButton(ctx, "播放原文长句示例", AccentGreen, PlayDemo));

        page.AddView(CreateGroupHeader(ctx, "位置与大小 · 顶部实时预览"));
        var position = CreateCard(ctx);
        page.AddView(position);
        var reset = new List<Action>();
        void Slider(string title, string unit, int min, int max, int value, int defaultValue, Action<int> change)
        {
            var label = new TextView(ctx) { Text = $"{value} {unit}" };
            label.SetTextSize(ComplexUnitType.Sp, 13);
            label.SetTextColor(AccentGreen);
            position.AddView(CreateSettingRow(ctx, title, null, label, wrapRightWidth: true));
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
                Refresh();
                if (!dragging && e.FromUser) app.Settings.Save();
            };
            reset.Add(() => slider.Progress = defaultValue - min);
            position.AddView(slider, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, UiHelpers.Dp(ctx, 40)));
        }

        var defaults = new StatusBarLyricsOptions();
        Slider("顶部间距", "dp", 0, 64, style.GapDp, defaults.GapDp, v => style.GapDp = v);
        Slider("水平偏移", "dp", -80, 80, style.OffsetDp, defaults.OffsetDp, v => style.OffsetDp = v);
        Slider("显示宽度", "%", 40, 100, style.WidthPercent, defaults.WidthPercent, v => style.WidthPercent = v);
        Slider("字号", "sp", 10, 20, style.FontSp, defaults.FontSp, v => style.FontSp = v);
        Slider("不透明度", "%", 30, 100, style.Opacity, defaults.Opacity, v => style.Opacity = v);
        position.AddView(CreateActionRowButton(ctx, "恢复滑块默认值", AccentGreen, () =>
        {
            foreach (var restore in reset) restore();
            Save();
        }));

        page.AddView(CreateGroupHeader(ctx, "外观与内容"));
        var appearance = CreateCard(ctx);
        page.AddView(appearance);
        appearance.AddView(CreateSegmentedControl(ctx, [("plain", "无框描边"), ("capsule", "半透明胶囊")],
            style.Capsule ? "capsule" : "plain", id =>
            {
                style.Capsule = id == "capsule";
                Save();
            }));
        appearance.AddView(MakeHairline(ctx, 10));
        appearance.AddView(CreateSegmentedControl(ctx, [("400", "常规"), ("500", "适中"), ("700", "粗体")],
            style.Weight.ToString(), id =>
            {
                style.Weight = int.Parse(id);
                Save();
            }));
        void Toggle(string title, string detail, bool value, Action<bool> change)
        {
            var (toggle, _) = CreateToggleSwitch(ctx, value, enabled =>
            {
                change(enabled);
                Save();
            });
            toggle.ContentDescription = title;
            appearance.AddView(MakeHairline(ctx, 12));
            appearance.AddView(CreateSettingRow(ctx, title, detail, toggle));
        }
        Toggle("优先显示译文", "没有译文时显示原文", style.PreferTranslation, v => style.PreferTranslation = v);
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
            preview.SetLine(new StatusBarLine(text, 6, style.Karaoke ? marks : null));
            demo.Start();
        }
        Toggle("横屏时自动隐藏", "转回竖屏后自动恢复", style.HideInLandscape, v => style.HideInLandscape = v);
        return page;
    }
}
