using Android.App;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Util;
using Android.Views;
using Android.Widget;
using Musebase.Android.Services;

namespace Musebase.Android.UI;

internal static partial class SettingsSheetDialog
{
    private static View BuildHighlightPalette(Activity ctx, LyricsAppearance style,
        Action refreshPreview, Action save, LinearLayout sliders, Action open)
    {
        int Dp(float value) => UiHelpers.Dp(ctx, value);
        var palette = new LinearLayout(ctx) { Orientation = global::Android.Widget.Orientation.Vertical };
        var swatches = new LinearLayout(ctx);
        palette.AddView(swatches, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(46)));
        var code = new TextView(ctx) { Gravity = GravityFlags.CenterVertical };
        code.SetTextSize(ComplexUnitType.Sp, 13);
        code.SetTextColor(TextMuted);
        var expand = new TextView(ctx) { Text = "更多配色  ›", Gravity = GravityFlags.CenterVertical };
        expand.SetTextSize(ComplexUnitType.Sp, 13);
        expand.SetTextColor(TextPrimary);
        var header = new LinearLayout(ctx) { Clickable = true };
        header.AddView(code, new LinearLayout.LayoutParams(0, Dp(44), 1));
        header.AddView(expand, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, Dp(44)));
        header.Click += (_, _) => open();
        palette.AddView(header);
        sliders.AddView(CreateGroupHeader(ctx, "高亮颜色", 12));
        var extraSwatches = new LinearLayout(ctx);
        sliders.AddView(extraSwatches, new LinearLayout.LayoutParams(Fill, Dp(56)));
        var selectedColor = Label(ctx, "", 13, TextMuted);
        selectedColor.SetPadding(0, 0, 0, Dp(18));
        sliders.AddView(selectedColor);
        (string Name, int Rgb)[] presets =
        [
            ("冰川蓝", LyricsAppearance.DefaultHighlight), ("雾霭紫", 0xB09AF5),
            ("玫瑰粉", 0xE98BA7), ("落日橘", 0xF49B78), ("香槟金", 0xE2BC78), ("鼠尾草绿", 0x80C9A5),
        ];
        var dots = new List<(int? Rgb, FrameLayout Ring, View Check)>();
        var channels = new List<(int Shift, SeekBar Slider, TextView Value)>();
        var gradients = new LinearLayout(ctx);
        sliders.AddView(gradients);
        void Sync()
        {
            var rgb = style.HighlightRgb;
            code.Text = style.ColorMode switch
            {
                "cover" => "跟随封面 · 默认冰川蓝",
                "dusk" => "蓝紫渐变",
                "sunset" => "落日渐变",
                _ => presets.FirstOrDefault(p => p.Rgb == rgb).Name ?? $"#{rgb:X6}",
            };
            selectedColor.Text = code.Text;
            foreach (var (color, ring, check) in dots)
            {
                bool selected = color == null ? style.ColorMode == "cover" : style.ColorMode == "solid" && color == rgb;
                if (ring.Selected == selected) continue;
                ring.Selected = selected;
                check.Visibility = selected ? ViewStates.Visible : ViewStates.Invisible;
                ring.Background = selected
                    ? UiHelpers.RoundedRect(ctx, Color.Transparent, 18, Color.White, 1.5f) : null;
            }
            foreach (var (shift, slider, value) in channels)
            {
                var channel = (rgb >> shift) & 255;
                if (slider.Progress != channel) slider.Progress = channel;
                value.Text = channel.ToString();
            }
        }
        void Choose(string mode, int? rgb = null, bool persist = true)
        {
            style.HighlightMode = mode;
            if (rgb.HasValue) style.HighlightRgb = rgb.Value;
            Sync();
            refreshPreview();
            if (persist) save();
        }
        void Swatch(LinearLayout target, string name, int? rgb)
        {
            var cell = new FrameLayout(ctx) { Clickable = true, ContentDescription = name };
            var ring = new FrameLayout(ctx);
            var dot = rgb.HasValue
                ? new View(ctx) { Background = UiHelpers.RoundedRect(ctx, new Color(rgb.Value | unchecked((int)0xFF000000)), 14) }
                : Artwork(ctx, 14);
            ring.AddView(dot, new FrameLayout.LayoutParams(Dp(28), Dp(28), GravityFlags.Center));
            var check = Glyph(ctx, ClassicIconKind.Check, rgb == null ? TextPrimary : BgWindow);
            check.Visibility = ViewStates.Invisible;
            ring.AddView(check, new FrameLayout.LayoutParams(Dp(17), Dp(17), GravityFlags.Center));
            cell.AddView(ring, new FrameLayout.LayoutParams(Dp(36), Dp(36), GravityFlags.Center));
            cell.Click += (_, _) => Choose(rgb == null ? "cover" : "solid", rgb);
            dots.Add((rgb, ring, check));
            target.AddView(cell, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1));
        }
        foreach (var target in new[] { swatches, extraSwatches })
        {
            Swatch(target, "跟随封面", null);
            foreach (var (name, rgb) in presets) Swatch(target, name, rgb);
        }

        void Gradient(string name, string mode)
        {
            var colors = (style with { HighlightMode = mode }).Colors(null);
            var button = new LinearLayout(ctx) { Background = UiHelpers.RoundedRect(ctx, BgWindow, 6, BorderPopup, 1) };
            button.SetGravity(GravityFlags.Center);
            var gradient = new GradientDrawable(GradientDrawable.Orientation.LeftRight,
                [colors.Start | unchecked((int)0xFF000000), colors.End | unchecked((int)0xFF000000)]);
            gradient.SetCornerRadius(Dp(8));
            button.AddView(new View(ctx) { Background = gradient },
                new LinearLayout.LayoutParams(Dp(16), Dp(16)) { RightMargin = Dp(8) });
            button.AddView(Label(ctx, name, 14, TextPrimary));
            button.Click += (_, _) => Choose(mode);
            gradients.AddView(button, new LinearLayout.LayoutParams(0, Dp(44), 1)
                { LeftMargin = Dp(3), RightMargin = Dp(3), BottomMargin = Dp(10) });
        }
        Gradient("蓝紫渐变", "dusk");
        Gradient("落日渐变", "sunset");
        var level = new TextView(ctx) { Text = $"{style.UnsungBrightness}%" };
        level.SetTextColor(TextPrimary);
        sliders.AddView(CreateSettingRow(ctx, "未唱部分亮度", null, level, wrapRightWidth: true));
        var brightness = new SeekBar(ctx)
        {
            ContentDescription = "未唱部分亮度", Max = 55, Progress = style.UnsungBrightness - 45,
            ProgressTintList = ColorStateList.ValueOf(AccentGreen), ThumbTintList = ColorStateList.ValueOf(AccentGreen),
        };
        var sliding = false;
        brightness.StartTrackingTouch += (_, _) => sliding = true;
        brightness.StopTrackingTouch += (_, _) => { sliding = false; save(); };
        brightness.ProgressChanged += (_, e) =>
        {
            if (!e.FromUser) return;
            style.UnsungBrightness = 45 + e.Progress;
            level.Text = $"{style.UnsungBrightness}%";
            refreshPreview();
            if (!sliding) save();
        };
        sliders.AddView(brightness, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(40)));
        sliders.AddView(MakeHairline(ctx, 10));
        sliders.AddView(CreateGroupHeader(ctx, "自定义颜色", 6));
        void AddChannel(string title, int shift, Color tint)
        {
            var row = new LinearLayout(ctx);
            row.SetGravity(GravityFlags.CenterVertical);
            var label = new TextView(ctx) { Text = title };
            label.SetTextColor(TextPrimary);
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
                Choose("solid", (style.HighlightRgb & ~(255 << shift)) | (e.Progress << shift), !dragging);
            };
            channels.Add((shift, slider, value));
            row.AddView(label, new LinearLayout.LayoutParams(0, Wrap, 1));
            row.AddView(value, new LinearLayout.LayoutParams(Dp(36), ViewGroup.LayoutParams.WrapContent));
            sliders.AddView(row);
            sliders.AddView(slider, new LinearLayout.LayoutParams(Fill, Dp(42)));
        }
        AddChannel("红色", 16, Color.Rgb(255, 132, 129));
        AddChannel("绿色", 8, Color.Rgb(102, 227, 155));
        AddChannel("蓝色", 0, Color.Rgb(111, 184, 255));
        Sync();
        return palette;
    }
}
