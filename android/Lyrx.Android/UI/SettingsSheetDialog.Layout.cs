using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Text;
using Android.Util;
using Android.Views;
using Android.Widget;
using Musebase.Android.Services;

namespace Musebase.Android.UI;

internal static partial class SettingsSheetDialog
{
    private const int Fill = ViewGroup.LayoutParams.MatchParent;
    private const int Wrap = ViewGroup.LayoutParams.WrapContent;

    private static TextView Label(Context ctx, string text, float sp, Color color, int weight = UiHelpers.FontWeightRegular)
    {
        var label = new TextView(ctx) { Text = text };
        label.SetTextSize(ComplexUnitType.Sp, sp);
        label.SetTextColor(color);
        UiHelpers.SetFontWeight(label, weight);
        return label;
    }

    private static VectorIconView Glyph(Context ctx, ClassicIconKind kind, Color tint)
    {
        var icon = new VectorIconView(ctx, kind);
        icon.Configure(kind, tint, iconFraction: 0.94f);
        return icon;
    }

    private static (LinearLayout Row, TextView Value) ValueRow(Context ctx, string title, Action? click = null)
    {
        var row = new LinearLayout(ctx) { Clickable = true, Focusable = true };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetMinimumHeight(UiHelpers.Dp(ctx, 57));
        row.AddView(Label(ctx, title, 15.5f, TextPrimary), new LinearLayout.LayoutParams(Wrap, Wrap)
            { RightMargin = UiHelpers.Dp(ctx, 12) });
        var value = Label(ctx, "", 13.5f, TextMuted);
        value.Gravity = GravityFlags.End;
        row.AddView(value, new LinearLayout.LayoutParams(0, Wrap, 1));
        var arrow = Glyph(ctx, ClassicIconKind.ChevronDown, TextMuted);
        arrow.Rotation = -90;
        row.AddView(arrow, new LinearLayout.LayoutParams(UiHelpers.Dp(ctx, 16), UiHelpers.Dp(ctx, 16))
            { LeftMargin = UiHelpers.Dp(ctx, 6) });
        if (click != null) row.Click += (_, _) => click();
        return (row, value);
    }

    private static View ChoiceRow(Activity ctx, string title, IReadOnlyList<(string Id, string Label)> items,
        string selected, Action<string> change)
    {
        var labels = items.Select(x => x.Label).ToArray();
        var index = Math.Max(0, items.ToList().FindIndex(x => x.Id.Equals(selected, StringComparison.OrdinalIgnoreCase)));
        var (row, value) = ValueRow(ctx, title);
        row.Click += (_, _) => Open();
        value.Text = labels[index];
        return row;

        void Open()
        {
            using var picker = new AlertDialog.Builder(ctx, global::Android.Resource.Style.ThemeMaterialDialogAlert);
            picker.SetTitle(title);
            picker.SetSingleChoiceItems(labels, index, (sender, e) =>
            {
                (sender as Dialog)?.Dismiss();
                if (index == e.Which) return;
                index = e.Which;
                value.Text = labels[index];
                change(items[index].Id);
            });
            picker.Show();
        }
    }

    // Settings share the player's already decoded artwork and resolved palette.
    private static void BindPlayer(Activity ctx, View view, Action<MainActivity> render)
    {
        if (ctx is not MainActivity player) return;
        void Refresh() => render(player);
        view.ViewAttachedToWindow += (_, _) => { player.PreviewChanged += Refresh; Refresh(); };
        view.ViewDetachedFromWindow += (_, _) => player.PreviewChanged -= Refresh;
    }

    private static ImageView Artwork(Activity ctx, int radius, bool dim = false)
    {
        var image = new ImageView(ctx)
        {
            OutlineProvider = new RoundedOutlineProvider(UiHelpers.Dp(ctx, radius)),
            ClipToOutline = true,
        };
        image.SetScaleType(ImageView.ScaleType.CenterCrop);
        image.SetBackgroundColor(LyricsPalette.CoverFrameBackground);
        if (dim) image.SetColorFilter(Color.Argb(78, 0, 0, 0));
        BindPlayer(ctx, image, player =>
        {
            image.SetImageBitmap(player.PreviewArtwork);
            if (player.PreviewArtwork == null && dim)
                image.Background = new global::Android.Graphics.Drawables.GradientDrawable(
                    global::Android.Graphics.Drawables.GradientDrawable.Orientation.TlBr,
                    [Color.Rgb(25, 77, 94).ToArgb(), Color.Rgb(15, 37, 51).ToArgb()]);
        });
        return image;
    }

    private static LinearLayout CreateTrackRow(Activity ctx, LyrxApp app, Action? click = null, bool large = false)
    {
        int Dp(int n) => UiHelpers.Dp(ctx, n);
        var row = new LinearLayout(ctx);
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(0, Dp(6), 0, Dp(large ? 24 : 18));
        var size = Dp(large ? 102 : 54);
        var cover = new FrameLayout(ctx);
        cover.AddView(Artwork(ctx, 6), new FrameLayout.LayoutParams(Fill, Fill));
        var placeholder = Label(ctx, "♫", large ? 36 : 22, TextMuted);
        placeholder.Gravity = GravityFlags.Center;
        cover.AddView(placeholder);
        row.AddView(cover, new LinearLayout.LayoutParams(size, size) { RightMargin = Dp(14) });
        var info = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        var title = Label(ctx, "", large ? 23 : 18, TextPrimary, UiHelpers.FontWeightBold);
        var artist = Label(ctx, "", large ? 15 : 13, TextMuted);
        foreach (var tv in new[] { title, artist })
        {
            tv.SetMaxLines(large ? 2 : 1);
            tv.Ellipsize = TextUtils.TruncateAt.End;
            info.AddView(tv);
        }
        var status = Label(ctx, "", 12.5f, TextMuted);
        if (large) info.AddView(status, new LinearLayout.LayoutParams(Fill, Wrap) { TopMargin = Dp(6) });
        row.AddView(info, new LinearLayout.LayoutParams(0, Wrap, 1));
        if (click != null)
        {
            row.AddView(Label(ctx, "当前歌曲", 13, TextMuted));
            var arrow = Glyph(ctx, ClassicIconKind.ChevronDown, TextMuted);
            arrow.Rotation = -90;
            row.AddView(arrow, new LinearLayout.LayoutParams(Dp(16), Dp(16)));
            row.Click += (_, _) => click();
        }
        BindPlayer(ctx, row, player =>
        {
            var track = app.NowPlaying.CurrentTrack;
            placeholder.Visibility = player.PreviewArtwork == null ? ViewStates.Visible : ViewStates.Gone;
            title.Text = track?.Title ?? "等待播放";
            artist.Text = track?.Artist ?? "请先在音乐应用中播放歌曲";
            if (large) status.Text = track == null ? "" : app.GetTrackStatusSummary();
        });
        return row;
    }

    private static View CreateLyricsSample(Activity ctx, LyrxApp app, bool bilingual)
    {
        var box = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        box.SetGravity(GravityFlags.CenterVertical);
        var pad = UiHelpers.Dp(ctx, 19);
        box.SetPadding(pad, pad, pad, pad);
        box.SetMinimumHeight(UiHelpers.Dp(ctx, bilingual ? 140 : 164));
        var before = Label(ctx, "沿着海岸慢慢走", 17, TextMuted, UiHelpers.FontWeightSemiBold);
        var active = Label(ctx, bilingual ? "Wind carries dusk to the corner" : "风把夜色吹向街口",
            23, TextPrimary, UiHelpers.FontWeightBold);
        var after = Label(ctx, bilingual ? "风把夜色吹向街口" : "远处亮起一盏灯", bilingual ? 15 : 17,
            TextMuted, bilingual ? UiHelpers.FontWeightRegular : UiHelpers.FontWeightSemiBold);
        if (!bilingual) box.AddView(before);
        box.AddView(active);
        box.AddView(after);
        BindPlayer(ctx, box, player =>
        {
            var (bg, muted) = player.PreviewColors;
            box.Background = UiHelpers.RoundedRect(ctx, bg, 8);
            before.SetTextColor(muted);
            after.SetTextColor(bilingual ? Color.White : muted);
            after.Visibility = bilingual && !app.Settings.ShowTranslation ? ViewStates.Gone : ViewStates.Visible;
            var gap = UiHelpers.Dp(ctx, bilingual ? 6 : app.Settings.LyricsLineSpacing switch
                { "compact" => 3, "loose" => 16, _ => 9 });
            active.SetPadding(0, bilingual ? 0 : gap, 0, gap);
        });
        return box;
    }

    private static void PopulateBackground(Activity ctx, LyrxApp app, LinearLayout page, Action<string> select)
    {
        int Dp(int n) => UiHelpers.Dp(ctx, n);
        page.AddView(CreateLyricsSample(ctx, app, false));
        page.AddView(CreateGroupHeader(ctx, "跟随专辑封面", 22));
        var colors = new LinearLayout(ctx);
        var indicators = new Dictionary<string, View>(StringComparer.OrdinalIgnoreCase);
        void Refresh()
        {
            var current = app.Settings.BackgroundMode;
            if (string.Equals(current, "black", StringComparison.OrdinalIgnoreCase)) current = "midnight";
            if (current == null || !indicators.ContainsKey(current)) current = "dynamic";
            foreach (var (id, check) in indicators)
                check.Visibility = id.Equals(current, StringComparison.OrdinalIgnoreCase) ? ViewStates.Visible : ViewStates.Invisible;
        }
        foreach (var preset in LyricsPalette.ThemePresets)
        {
            var check = Glyph(ctx, ClassicIconKind.Check, preset.IsDynamic ? AccentGreen : TextPrimary);
            indicators[preset.Id] = check;
            View choice;
            if (preset.IsDynamic)
            {
                var original = preset.Id == "dynamic";
                var row = CreateSettingRow(ctx, ResolvePresetShortName(preset.Id),
                    original ? "默认算法，沿用原有配色" : "尝试新版取色算法", check, true);
                check.LayoutParameters = new LinearLayout.LayoutParams(Dp(20), Dp(20));
                var chip = new View(ctx);
                BindPlayer(ctx, chip, player => chip.Background = UiHelpers.RoundedRect(ctx,
                    original ? player.OriginalCoverColor : ReadingPalettePreview.IsSelected(app.Settings.BackgroundMode)
                        ? player.PreviewColors.Background : preset.Background, 5));
                row.AddView(chip, 0, new LinearLayout.LayoutParams(Dp(36), Dp(36)) { RightMargin = Dp(14) });
                page.AddView(row);
                page.AddView(MakeHairline(ctx, 5));
                choice = row;
            }
            else
            {
                var cell = new FrameLayout(ctx) { ContentDescription = preset.Label };
                var dot = new FrameLayout(ctx) { Background = UiHelpers.RoundedRect(ctx, preset.Background, 16, BorderPopup, 1) };
                dot.AddView(check, new FrameLayout.LayoutParams(Dp(18), Dp(18), GravityFlags.Center));
                cell.AddView(dot, new FrameLayout.LayoutParams(Dp(32), Dp(32), GravityFlags.Center));
                colors.AddView(cell, new LinearLayout.LayoutParams(0, Dp(48), 1));
                choice = cell;
            }
            choice.Click += (_, _) => { select(preset.Id); Refresh(); };
        }
        page.AddView(CreateGroupHeader(ctx, "固定背景", 20));
        page.AddView(colors);
        page.AddView(Label(ctx, "仅改变应用内背景。桌面歌词高亮颜色可在各模式中单独设置。", 13, TextMuted));
        Refresh();
    }
}
