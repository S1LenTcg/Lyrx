using Android.App;
using Android.Content.Res;
using Android.Graphics;
using Android.Util;
using Android.Views;
using Android.Widget;
using Musebase.Android.Services;

namespace Musebase.Android.UI;

internal static partial class SettingsSheetDialog
{
    private static View BuildHighlightPalette(Activity ctx, StatusBarLyricsOptions style,
        StatusBarLyricsView preview, Action save)
    {
        int Dp(float value) => UiHelpers.Dp(ctx, value);
        var palette = new LinearLayout(ctx) { Orientation = global::Android.Widget.Orientation.Vertical };
        var swatches = new LinearLayout(ctx) { Orientation = global::Android.Widget.Orientation.Horizontal };
        palette.AddView(swatches, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(50))
            { TopMargin = Dp(10) });
        var sliders = new LinearLayout(ctx)
        {
            Orientation = global::Android.Widget.Orientation.Vertical,
            Visibility = ViewStates.Gone,
        };
        var code = new TextView(ctx) { Gravity = GravityFlags.CenterVertical };
        code.SetTextSize(ComplexUnitType.Sp, 13);
        code.SetTextColor(TextPrimary);
        var expand = new TextView(ctx) { Text = "自定义 RGB  ›", Gravity = GravityFlags.CenterVertical };
        expand.SetTextSize(ComplexUnitType.Sp, 13);
        expand.SetTextColor(AccentGreen);
        var header = new LinearLayout(ctx) { Clickable = true };
        var chip = new View(ctx);
        header.AddView(chip, new LinearLayout.LayoutParams(Dp(16), Dp(16))
            { Gravity = GravityFlags.CenterVertical, RightMargin = Dp(8) });
        header.AddView(code, new LinearLayout.LayoutParams(0, Dp(44), 1));
        header.AddView(expand, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, Dp(44)));
        header.Click += (_, _) =>
        {
            var show = sliders.Visibility != ViewStates.Visible;
            sliders.Visibility = show ? ViewStates.Visible : ViewStates.Gone;
            expand.Text = show ? "收起 RGB  ‹" : "自定义 RGB  ›";
        };
        palette.AddView(header);
        palette.AddView(sliders);
        var dots = new List<(int Rgb, FrameLayout Ring)>();
        var channels = new List<(int Shift, SeekBar Slider, TextView Value)>();
        void Update(int rgb)
        {
            style.HighlightRgb = rgb;
            preview.SetHighlightColor(rgb);
            code.Text = $"#{rgb:X6}";
            chip.Background = UiHelpers.RoundedRect(ctx, new Color(rgb | unchecked((int)0xFF000000)), 5,
                Color.Argb(100, 255, 255, 255), 1);
            foreach (var (color, ring) in dots)
            {
                if (ring.Selected == (color == rgb)) continue;
                ring.Selected = color == rgb;
                ring.Background = ring.Selected
                    ? UiHelpers.RoundedRect(ctx, Color.Transparent, 22, Color.White, 2) : null;
            }
            foreach (var (shift, slider, value) in channels)
            {
                var channel = (rgb >> shift) & 255;
                if (slider.Progress != channel) slider.Progress = channel;
                value.Text = channel.ToString();
            }
        }
        (string Name, int Rgb)[] presets =
        [
            ("薄荷绿（默认）", StatusBarLyricsOptions.DefaultHighlight), ("天蓝", 0x64CAFF),
            ("浅紫", 0xC0A1FF), ("樱粉", 0xFF92BC), ("珊瑚橙", 0xFF9267), ("金黄", 0xFFDB63),
        ];
        foreach (var (name, rgb) in presets)
        {
            var cell = new FrameLayout(ctx) { Clickable = true, ContentDescription = name };
            var ring = new FrameLayout(ctx);
            var dot = new View(ctx)
            {
                Background = UiHelpers.RoundedRect(ctx, new Color(rgb | unchecked((int)0xFF000000)), 16),
            };
            ring.AddView(dot, new FrameLayout.LayoutParams(Dp(31), Dp(31), GravityFlags.Center));
            cell.AddView(ring, new FrameLayout.LayoutParams(Dp(41), Dp(41), GravityFlags.Center));
            cell.Click += (_, _) => { Update(rgb); save(); };
            dots.Add((rgb, ring));
            swatches.AddView(cell, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1));
        }
        void AddChannel(string title, int shift, Color tint)
        {
            var row = new LinearLayout(ctx);
            row.SetGravity(GravityFlags.CenterVertical);
            var label = new TextView(ctx) { Text = title };
            label.SetTextColor(tint);
            var value = new TextView(ctx) { Gravity = GravityFlags.End };
            value.SetTextColor(TextPrimary);
            var slider = new SeekBar(ctx)
            {
                Max = 255, ContentDescription = title,
                ProgressTintList = ColorStateList.ValueOf(tint),
                ThumbTintList = ColorStateList.ValueOf(tint),
            };
            var dragging = false;
            slider.StartTrackingTouch += (_, _) => dragging = true;
            slider.StopTrackingTouch += (_, _) => { dragging = false; save(); };
            slider.ProgressChanged += (_, e) =>
            {
                if (!e.FromUser) return;
                Update((style.HighlightRgb & ~(255 << shift)) | (e.Progress << shift));
                if (!dragging) save();
            };
            channels.Add((shift, slider, value));
            row.AddView(label, new LinearLayout.LayoutParams(Dp(24), ViewGroup.LayoutParams.WrapContent));
            row.AddView(slider, new LinearLayout.LayoutParams(0, Dp(44), 1));
            row.AddView(value, new LinearLayout.LayoutParams(Dp(36), ViewGroup.LayoutParams.WrapContent));
            sliders.AddView(row);
        }
        AddChannel("红", 16, Color.Rgb(255, 132, 129));
        AddChannel("绿", 8, Color.Rgb(102, 227, 155));
        AddChannel("蓝", 0, Color.Rgb(111, 184, 255));
        sliders.AddView(CreateActionRowButton(ctx, "恢复默认薄荷绿", AccentGreen, () =>
        {
            Update(StatusBarLyricsOptions.DefaultHighlight);
            save();
        }));
        Update(style.HighlightRgb);
        return palette;
    }
}
