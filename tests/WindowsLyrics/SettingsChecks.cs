using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Musebase.Engine;
using Musebase.Windows.Services;

namespace Musebase.Windows;

internal static class SettingsChecks
{
    private static IEnumerable<T> Find<T>(DependencyObject node) where T : FrameworkElement
    {
        if (node is UIElement { Visibility: Visibility.Collapsed }) yield break;
        if (node is T value) yield return value;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); ++i)
            foreach (var child in Find<T>(VisualTreeHelper.GetChild(node, i))) yield return child;
    }

    internal static void Run(string? art)
    {
        var settings = new AppSettings { CharacterKaraoke = true, TargetLanguage = "ZH", ClassicShowTranslation = false };
        TrackInfo? track = new("街口", "南岸", "街口", TimeSpan.FromSeconds(222), "Test");
        BitmapSource? cover = art == null ? null : ClassicLyricsPalette.DecodeCover(File.ReadAllBytes(art));
        var palettes = ClassicLyricsPalette.ExtractBoth(cover);
        int paletteChanges = 0;
        double offset = 0;
        int saves = 0, changes = 0, reloads = 0, searches = 0, edits = 0, exports = 0, wrong = 0, fonts = 0;
        var window = new ClassicSettingsWindow(settings, ["Spotify.exe", "cloudmusic.exe"], () => track,
            () =>
            {
                var selected = palettes.Select(settings.ClassicUseLegacyPalette);
                return (cover, selected.Background, selected.Subdued);
            },
            () => track == null ? "等待播放" : "网易云音乐 · 已匹配逐字歌词",
            () => offset, d => offset = d.HasValue ? offset + d.Value : 0, () => reloads++,
            () => searches++, () => edits++, () => exports++, () => wrong++, _ => fonts++, () => paletteChanges++,
            () => changes++, () => saves++);
        var root = (FrameworkElement)window.Content;
        void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException("Settings: " + label);
            Console.WriteLine("PASS settings: " + label);
        }
        void Layout(int width = 920, int height = 650)
        {
            root.Measure(new Size(width, height));
            root.Arrange(new Rect(0, 0, width, height));
            root.UpdateLayout();
            root.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            root.UpdateLayout();
        }
        void Capture(string name, int width, int height)
        {
            Layout(width, height);
            var pixels = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            pixels.Render(root);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(pixels));
            using var file = File.Create(Path.Combine(AppContext.BaseDirectory, "settings-" + name + ".png"));
            png.Save(file);
        }
        T Control<T>(string name) where T : FrameworkElement =>
            Find<T>(root).First(c => AutomationProperties.GetName(c) == name ||
                c is Button { Content: string caption } && caption == name);
        void Click(string name)
        {
            Control<Button>(name).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Layout();
        }
        void Switch(string name)
        {
            var box = Control<CheckBox>(name);
            box.IsChecked = !box.IsChecked;
            box.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Layout();
        }
        string[] pages = ["播放与窗口", "歌词外观", "歌词来源", "双语与翻译", "当前歌曲", "高级设置"];
        Layout();
        for (int i = 0; i < pages.Length; ++i)
        {
            settings.ClassicShowTranslation = i == 3;
            Click(pages[i]);
            Capture((i+1).ToString(), 920, 650);
            var scroll = Find<ScrollViewer>(root).First();
            Check(scroll.ScrollableHeight < 1 && Find<TextBlock>(scroll).First().Text == pages[i], pages[i]);
            Layout(600, 430);
            Check(Find<Button>(root).Where(b => pages.Contains(AutomationProperties.GetName(b)))
                .Count(b => b.ActualHeight >= 45) == 6 && scroll.ScrollableWidth == 0, pages[i] + " small");
        }
        Check(saves == 0 && changes == 0, "opening and navigating do not write");
        Click("播放与窗口");
        var player = Control<ComboBox>("播放器");
        player.SelectedIndex = 1;
        Check(settings.PlaybackSource == "Spotify.exe", "lock playback source");
        settings.PlaybackSource = "auto";
        window.RefreshExternalState();
        Check(player.SelectedIndex == 0, "sync tray selection");
        Switch("始终置顶");
        Switch("自动隐藏播放栏");
        Check(settings.ClassicTopmost && !Control<ComboBox>("播放栏停留时间").IsEnabled, "window and playback delay");
        Switch("自动隐藏播放栏");
        Control<ComboBox>("播放栏停留时间").SelectedIndex = 0;
        Check(settings.PlaybackHideDelaySeconds == AppSettings.PlaybackHideDelays[0], "delay choice");
        Click("偏好播放器");
        var preferred = Find<CheckBox>(root).First(c => AutomationProperties.GetName(c) == "Spotify");
        Switch(AutomationProperties.GetName(preferred));
        Check(settings.PreferredSources.SequenceEqual(["Spotify.exe"]), "preferred player");
        Click("清空限制");
        Check(settings.PreferredSources.Count == 0 && preferred.IsChecked == false, "clear preferences");
        Click("网易云音乐插件");
        Check(Control<Button>("安装 InfLink-rs…").IsEnabled, "plugin entry");
        Click("歌词外观");
        var font = Control<ComboBox>("歌词字体");
        if (ClassicLyricsFonts.HasBundledSpotifyMix)
        {
            font.SelectedIndex = 1;
            Check(settings.ClassicLyricsFont == "windows-default" && fonts == 2, "font selection");
            font.SelectedIndex = 0;
        }
        var algorithm = Control<ComboBox>("取色算法");
        var theme = Control<ComboBox>("背景颜色");
        Check(algorithm.SelectedIndex == 0 && !settings.ClassicUseLegacyPalette, "current palette by default");
        algorithm.SelectedIndex = 1;
        Capture("legacy", 920, 650);
        var json = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);
        var stored = System.Text.Json.JsonSerializer.Serialize(settings, json);
        Check(System.Text.Json.JsonSerializer.Deserialize<AppSettings>(stored, json)!.ClassicUseLegacyPalette &&
            !System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{}", json)!.ClassicUseLegacyPalette,
            "palette preference round trip and old settings");
        Check(settings.ClassicUseLegacyPalette && paletteChanges == 1 &&
            Find<Border>(root).Any(b => b.Height == 166 && b.Background is SolidColorBrush brush &&
                brush.Color == ClassicLyricsPalette.FromCoverLegacy(cover).Background), "legacy preview");
        theme.SelectedIndex = 2;
        Check(!Find<ComboBox>(root).Any(c => AutomationProperties.GetName(c) == "取色算法"), "fixed theme hides algorithm");
        theme.SelectedIndex = 0;
        Check(Control<ComboBox>("取色算法").SelectedIndex == 1, "dynamic theme remembers algorithm");
        algorithm.SelectedIndex = 0;
        Check(!settings.ClassicUseLegacyPalette && paletteChanges == 4, "switch back without reloading lyrics");
        Control<ComboBox>("歌词行距").SelectedIndex = 2;
        Control<ComboBox>("背景颜色").SelectedIndex = 2;
        Switch("显示译文");
        Check(settings.LyricsLineSpacing == "loose" && settings.ClassicBackgroundMode == "midnight" &&
            settings.ClassicShowTranslation && fonts >= 1, "appearance");
        Click("双语与翻译");
        Check(Control<CheckBox>("显示译文").IsChecked == true, "translation follows appearance");
        Switch("显示译文");
        Control<ComboBox>("目标语言").SelectedIndex = 2;
        Check(settings.TargetLanguage == "EN", "language");
        var engine = Control<ComboBox>("翻译服务");
        engine.SelectedIndex = 2;
        Check(settings.ApiTranslationEnabled && Find<PasswordBox>(root).Any(), "key editor");
        Find<PasswordBox>(root).Single().Password = "sample";
        engine.SelectedIndex = 3;
        Check(settings.DeeplApiKey == "sample" && settings.GoogleApiKey == null &&
            Find<PasswordBox>(root).Single().Password.Length == 0, "pending key stays with its provider");
        engine.SelectedIndex = 2;
        Check(Find<PasswordBox>(root).Single().Password == "sample", "restore provider key");
        engine.SelectedIndex = 0;
        Check(!settings.ApiTranslationEnabled && !Find<PasswordBox>(root).Any(), "provider-only translation");
        Click("歌词外观");
        Check(Control<CheckBox>("显示译文").IsChecked == false, "appearance follows translation");
        Click("歌词来源");
        foreach (var name in new[] { "QQ 音乐", "酷狗音乐", "LRCLIB", "网易云音乐" }) Switch(name);
        Check(settings.EnabledLyricsSources.SequenceEqual(["netease"]) && Control<CheckBox>("网易云音乐").IsChecked == true, "source fallback");
        Click("重新获取");
        Click("当前歌曲");
        if (cover != null) Check(Find<Image>(root).Single().Source == cover, "shared active artwork");
        Click("提前 0.2 秒");
        Check(offset == .2, "timing");
        Click("重置");
        Click("更换歌词");
        Click("编辑歌词");
        Click("导出为 LRC 文件");
        Click("标记歌词有误");
        Check(offset == 0 && searches == 1 && exports == 1 && wrong == 1 && edits == 1 && reloads == 1, "track actions");
        track = null;
        cover = null;
        window.RefreshExternalState();
        Check(Find<Image>(root).Single().Source == null && Find<TextBlock>(root).Any(t => t.Text == "等待播放"), "idle");
        Click("高级设置");
        Switch("记录同步日志");
        Control<ComboBox>("滚动后恢复同步").SelectedIndex = 0;
        Check(settings.TimingDiagnosticsEnabled && settings.AutoSyncSeconds == 0, "advanced");
        // A font change saves and updates the font directly, without reconfiguring the playback source.
        Check(saves == changes + fonts - 1 + paletteChanges, "all changes persisted once");
        window.Close();
    }
}

internal sealed partial class ClassicLyricsWindow
{
    internal void CheckPaletteSelection()
    {
        var previous = _settings.ClassicBackgroundMode;
        byte[] pixels = [44, 103, 225, 255];
        var sample = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, pixels, 4);
        _coverColors = ClassicLyricsPalette.ExtractBoth(sample);
        var modern = ClassicLyricsPalette.FromCover(sample);
        var legacy = ClassicLyricsPalette.FromCoverLegacy(sample);
        if (modern == legacy) throw new InvalidOperationException("Palette fixture must distinguish algorithms");
        foreach (var useLegacy in new[] { true, false, true })
        {
            _settings.ClassicUseLegacyPalette = useLegacy;
            _settings.ClassicBackgroundMode = "dynamic";
            ApplyActivePalette();
            if ((_background, _subdued) != (useLegacy ? legacy : modern))
                throw new InvalidOperationException("Incorrect dynamic palette");
            _settings.ClassicBackgroundMode = "burgundy";
            ApplyActivePalette();
            if ((_background, _subdued) != ClassicLyricsPalette.Resolve("burgundy", modern))
                throw new InvalidOperationException("Fixed theme changed with palette selection");
        }
        ResetCoverPalette();
        _settings.ClassicBackgroundMode = "dynamic";
        ApplyActivePalette();
        if ((_background, _subdued) != ClassicLyricsPalette.FromCoverLegacy(null))
            throw new InvalidOperationException("Incorrect legacy fallback");
        _settings.ClassicUseLegacyPalette = false;
        _settings.ClassicBackgroundMode = previous;
        ApplyActivePalette();
        Console.WriteLine("PASS settings: live current / legacy colors, fixed themes and missing cover");
    }
}
