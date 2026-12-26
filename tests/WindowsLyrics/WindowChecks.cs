using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Musebase.Core;
using Musebase.Core.Palette;
using Musebase.Engine;
using Musebase.Windows.Services;

namespace Musebase.Windows;

// Build with WindowChecks.targets in a separate output folder. No media connection or user settings.
internal static class WindowChecks
{
    [STAThread]
    public static void Main(string[] covers)
    {
        var app = new Application();
        var settings = new AppSettings { ClassicShowTranslation = true, ClassicBackgroundMode = "burgundy" };
        var player = new NowPlayingService();
        using var engine = new LyricsCoordinator(player, new WpfEngineDispatcher(app.Dispatcher)) { TargetLanguage = "zh" };
        var window = new ClassicLyricsWindow(engine, player, settings, _ => {}, () => {}, () => {});
        if (covers.FirstOrDefault() == "--settings-only")
        {
            SettingsChecks.Run(covers.Skip(1).FirstOrDefault());
            window.CheckPaletteSelection();
            return;
        }
        SettingsChecks.Run(covers.FirstOrDefault());
        window.CheckPaletteSelection();
        window.CheckDesktopLayout(covers);
        SearchWindow.CheckCorrection(app.Dispatcher);
    }
}

public sealed partial class SearchWindow
{
    private sealed class SampleSource : INowPlayingSource
    {
        public TrackInfo? CurrentTrack { get; set; } = new("Last Light", "Lyrx Studio", "Home", TimeSpan.FromSeconds(214), "Test");
        public bool IsPlaying => false;
        public event Action<TrackInfo?>? TrackChanged;
        public void ChangeTrack(TrackInfo track)
        {
            CurrentTrack = track;
            TrackChanged?.Invoke(track);
        }
        public event Action<bool>? IsPlayingChanged { add { } remove { } }
        public TimeSpan? GetEstimatedPosition() => TimeSpan.FromSeconds(19.95);
        public PlaybackControls GetControls() => PlaybackControls.None;
        public Task<bool> TogglePlayPauseAsync() => Task.FromResult(false);
        public Task<bool> SkipNextAsync() => Task.FromResult(false);
        public Task<bool> SkipPreviousAsync() => Task.FromResult(false);
        public Task<bool> SeekAsync(TimeSpan position) => Task.FromResult(false);
    }

    internal static void CheckCorrection(Dispatcher dispatcher)
    {
        var player = new SampleSource();
        using var engine = new LyricsCoordinator(player, new WpfEngineDispatcher(dispatcher));
        var saved = false;
        var view = new SearchWindow(engine,player.GetEstimatedPosition, () => { }, (_,_) => saved = true);
        Lyrics Candidate(string album, string? length, string source)
        {
            string[] text = ["A little light", "Along the river", "One more mile", "The last train slips out of sight",
                "And all the streetlights flicker on", "We follow the last light home", "The city hums beneath our feet",
                "There’s still a little summer left", "In every corner of this street", "A quiet song, a long way home"];
            string[] tr = ["一束微光", "沿着河岸", "再走一英里", "末班车消失在视线尽头", "街灯一盏一盏亮起",
                "我们循着最后一缕光回家", "城市在脚下轻轻喧唱", "夏天还剩下那么一点", "在这条街的每个转角", "一首轻轻的歌，一条长长的归途"];
            var lyrics = new Lyrics(text.Select((t,i) => new LyricsLine(t,i*4)));
            lyrics.IdTags[Lyrics.TagAlbum] = album;
            if (length != null) lyrics.IdTags[Lyrics.TagLength] = length;
            lyrics.Metadata.ServiceName = source;
            for (var i = 0; i < tr.Length; i++) lyrics.Lines[i].Attachments["tr"] = tr[i];
            lyrics.Lines[0].Attachments[LineAttachments.TagTimeTag] = new InlineTimeTags([new(2,.5)],2).ToString();
            return lyrics;
        }
        var studio = Candidate("Home","214.2","本地示例");
        var live = Candidate("Live","247","现场示例");
        var other = Candidate("Acoustic",null,"不插电示例");
        var root = (FrameworkElement)view.Content;
        void Layout()
        {
            root.Measure(new Size(960,620));
            root.Arrange(new Rect(0,0,960,620));
            root.UpdateLayout();
        }
        Layout();
        view.ShowResults([live,other,studio]);
        Layout();
        if (view.Selected != studio || view._active != 4 || DurationDelta(other,player.CurrentTrack) != null)
            throw new InvalidOperationException("version rank or preview position failed");
        view.Adjust(.1);
        Layout();
        if (view._active != 5 || engine.TrackOffsetSeconds != 0 || saved || engine.CurrentLyrics != null)
            throw new InvalidOperationException("correction preview changed stored state");
        var pixels = new RenderTargetBitmap(960,620,96,96,PixelFormats.Pbgra32);
        pixels.Render(root);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(pixels));
        using var file = File.Create(Path.Combine(AppContext.BaseDirectory, "correction.png"));
        png.Save(file);
        var old = player.CurrentTrack!;
        // 使用抑制列表跳过联网，再以本地候选测试真实的引擎切歌和确认路径。
        engine.TargetLanguage = "zh";
        for (int i = 1; i <= 20; i++)
        {
            var next = old with { Title = "Test " + i };
            engine.SuppressedTrackKeys.Add(ClassicLyricsWindow.TrackOffsetKey(next)!);
            player.ChangeTrack(next);
            dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            if (view.CheckTarget() || view._applyButton.IsEnabled || view.Selected != null || saved)
                throw new InvalidOperationException("stale candidate remained selectable");
            if (engine.LyricsFor(next) != null || engine.UseLyricsAsync(old,studio).GetAwaiter().GetResult())
                throw new InvalidOperationException("stale selection accepted");
            var candidate = Candidate("Home","214.2","本地示例");
            if (!engine.UseLyricsAsync(next,candidate).GetAwaiter().GetResult() || engine.LyricsFor(next) != candidate)
                throw new InvalidOperationException("current selection rejected");
            old = next;
        }
        view.Close();
        Console.WriteLine("PASS: ranking, cue, draft isolation, 20 simulated track changes and stale selection checks");
    }
}

internal sealed partial class ClassicLyricsWindow
{
    private static void Pump(int ms)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    internal void CheckDesktopLayout(string[] covers)
    {
        var root = (FrameworkElement)Content;
        var pairs = new (string Main, string Translation)[] {
            ("I watched the harbour turn to gold", "我看着海港染成了金色"),
            ("We left the windows open wide", "我们把窗户敞开"),
            ("A paper map across your knees", "一张纸地图铺在你的膝上"),
            ("The last train slips out of sight", "末班车消失在视线尽头"),
            ("And all the streetlights flicker on", "街灯一盏一盏亮起"),
            ("We follow the last light home", "我们循着最后一缕光回家"),
            ("The city hums beneath our feet", "城市在脚下轻轻哼唱"),
            ("There’s still a little summer left", "夏天还剩下那么一点"),
            ("In every corner of this street", "在这条街的每个转角"),
            ("You turn around to catch the sound", "你转过身去听那阵声响"),
            ("A quiet song, a long way home", "一首轻轻的歌，一条长长的归途"),
            ("沿着河岸走到天色渐暗，等最后一班渡船驶回灯火通明的港湾", "We wait by the river for the last ferry home")
        };
        _lyrics = new Lyrics(pairs.Select((p,i) => {
            var line = new LyricsLine(p.Main, i * 4);
            line.Attachments["tr"] = p.Translation;
            return line;
        }).ToList());
        _title.Text = "Last Light"; _artist.Text = "Lyrx Studio";
        _elapsed.Text = "1:18"; _duration.Text = "3:34";
        _progress.Maximum = 214; _progress.Value = 78;
        UpdateTransport(new TransportState(new PlaybackControls(true,true,true),true,true,false,null,true,true));
        var cover = new DrawingVisual();
        using (var g = cover.RenderOpen())
        {
            g.DrawRectangle(new LinearGradientBrush(Color.FromRgb(70,19,51), Color.FromRgb(255,139,86),90), null, new Rect(0,0,120,120));
            g.DrawEllipse(Brushes.Bisque,null,new Point(63,54),30,30);
            for (int i=0; i<4; i++)
                g.DrawEllipse(new SolidColorBrush(Color.FromRgb((byte)(153-35*i),30,54)),null,new Point(i%2==0?94:22,114+12*i),106,54);
        }
        var bitmap = new RenderTargetBitmap(120,120,96,96,PixelFormats.Pbgra32);
        bitmap.Render(cover); _cover.Source = bitmap;
        RenderLyrics();
        _activeIndex = 5;
        ApplyActivePalette();
        Pump(320);
        void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }
        void Render(string name, int w, int h)
        {
            root.UpdateLayout();
            var pixels = new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
            pixels.Render(root);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(pixels));
            using var file = File.Create(Path.Combine(AppContext.BaseDirectory, name + ".png"));
            png.Save(file);
        }
        double lastSize = 0;
        static BitmapSource Swatches(params Color[] pixels)
        {
            var data = pixels.SelectMany(c => new byte[] { c.B, c.G, c.R, c.A }).ToArray();
            return BitmapSource.Create(pixels.Length, 1, 96, 96, PixelFormats.Bgra32, null, data, data.Length);
        }
        var fallback = ClassicLyricsPalette.FromCover(null);
        Require(ClassicLyricsPalette.FromCover(Swatches(Colors.White,Colors.Gray,Colors.Black)) == fallback,
            "neutral cover gained a hue");
        Require(ClassicLyricsPalette.FromCover(Swatches(Color.FromArgb(0,255,0,0))) == fallback,
            "fully transparent cover gained a hue");
        // Repeated extraction determinism + BGRA32/ARGB32 cross-platform parity
        var firstGradient = ClassicLyricsPalette.FromCover(bitmap);
        for (int rep = 0; rep < 10; rep++)
            Require(ClassicLyricsPalette.FromCover(bitmap) == firstGradient, "palette extraction was non-deterministic");
        byte[] sampleBgra = [222, 154, 78, 255, 20, 30, 180, 255, 134, 145, 154, 128];
        int[] sampleArgb = [unchecked((int)0xFF4E9ADE), unchecked((int)0xFFB41E14), unchecked((int)0x809A9186)];
        Require(CoverPaletteExtractor.ExtractFromBgra32(sampleBgra) == CoverPaletteExtractor.ExtractFromArgb32(sampleArgb),
            "BGRA32 and ARGB32 extractors diverged");
        // Small 1% and 2% bright corner badges on white must stay neutral, while 6% vivid focal stripe on muted paper promotes
        var white1PctRed = Swatches(Enumerable.Repeat(Colors.White, 99).Append(Colors.Red).ToArray());
        Require(ClassicLyricsPalette.FromCover(white1PctRed) == fallback, "1% red logo hijacked neutral cover");
        var white2PctRed = Swatches(Enumerable.Repeat(Color.FromRgb(244,244,244), 49).Append(Colors.Red).ToArray());
        Require(ClassicLyricsPalette.FromCover(white2PctRed) == fallback, "2% red badge hijacked neutral cover");
        var mutedPaper = Color.FromRgb(172, 154, 143);
        var goldenFocal = Color.FromRgb(224, 165, 30);
        var paperWithFocal = Swatches(Enumerable.Repeat(mutedPaper, 93).Concat(Enumerable.Repeat(goldenFocal, 7)).ToArray());
        var focalPal = ClassicLyricsPalette.FromCover(paperWithFocal);
        Require(focalPal.Background.R > focalPal.Background.B + 60 && focalPal.Background.G > focalPal.Background.B + 40,
            "vivid focal stripe failed to promote on muted cover");
        // Multi-accent cover (dark navy/denim base + competing coral text + emerald-teal jacket, like How Sweet)
        // must avoid coral red text and promote the harmonious same-hue-family emerald-teal jacket
        var multiAccentPixels = Enumerable.Repeat(Color.FromRgb(11, 22, 31), 50)
            .Concat(Enumerable.Repeat(Color.FromRgb(86, 117, 130), 20))
            .Concat(Enumerable.Repeat(Color.FromRgb(224, 102, 80), 6))
            .Concat(Enumerable.Repeat(Color.FromRgb(14, 165, 133), 5))
            .Concat(Enumerable.Repeat(Color.FromRgb(245, 245, 245), 19))
            .ToArray();
        var multiAccentPal = ClassicLyricsPalette.FromCover(Swatches(multiAccentPixels));
        Require(multiAccentPal.Background.G > multiAccentPal.Background.R + 30 && multiAccentPal.Background.B > multiAccentPal.Background.R + 20,
            "multi-accent cover failed to pick harmonious blue-green tone");
        // Low-saturation warm/cool tint preservation
        var warmSand = ClassicLyricsPalette.FromCover(Swatches(Color.FromRgb(154, 145, 134))).Background;
        var coolSlate = ClassicLyricsPalette.FromCover(Swatches(Color.FromRgb(131, 142, 154))).Background;
        Require(warmSand.R > warmSand.B && coolSlate.B > coolSlate.R, "low-saturation warm/cool tint lost");
        var blue = Color.FromRgb(78,154,222);
        var mixedCover = Swatches(blue,blue,blue,blue,blue,blue,blue,blue,blue,Colors.DarkRed);
        var selected = ClassicLyricsPalette.FromCover(mixedCover);
        Require(selected.Background.B > selected.Background.R, "small dark detail overrode dominant blue");
        Require(ClassicLyricsPalette.FromCover(Swatches(blue,Color.FromArgb(0,255,0,0))) == ClassicLyricsPalette.FromCover(Swatches(blue)),
            "transparent artwork changed the palette");
        var dark = ClassicLyricsPalette.FromCover(Swatches(Color.FromRgb(20,45,92))).Background;
        var light = ClassicLyricsPalette.FromCover(Swatches(Color.FromRgb(139,173,240))).Background;
        Require(ClassicLyricsPalette.RelativeLuminance(light) - ClassicLyricsPalette.RelativeLuminance(dark) > .035,
            "light and dark covers lost tonal separation");
        Require(ClassicLyricsPalette.Resolve("burgundy", selected).Background == Color.FromRgb(79,29,40), "fixed theme changed");
        foreach (var color in new[] { Colors.Blue, Colors.Red, Colors.Lime, Colors.Cyan, Colors.Gold })
        {
            var pixel = Swatches(color);
            var (bg, text) = ClassicLyricsPalette.FromCover(pixel);
            var luminance = ClassicLyricsPalette.RelativeLuminance(bg);
            var whiteContrast = 1.05 / (luminance + .05);
            var subduedContrast = (ClassicLyricsPalette.RelativeLuminance(text) + .05) / (luminance + .05);
            Require(whiteContrast >= 4.5, "low contrast on " + color);
            Require(subduedContrast >= (whiteContrast >= 5.5 ? 4.5 : 3.8), "dim future lyrics on " + color);
        }
        var mixed = "光 e\u0301 🎵 Go";
        var tags = new InlineTimeTags([new(1,.3), new(3,.6), new(6,1)], 1.5);
        var parts = BuildKaraokeSegments(mixed, tags);
        Require(parts.Any(s => mixed[s.Start..s.End] == "e\u0301") && parts.Any(s => mixed[s.Start..s.End] == "🎵"),
            "split a text element");
        Require(string.Concat(parts.Select(s => mixed[s.Start..s.End])) == mixed, "lost text");
        var karaoke = new LyricRow(mixed, null, Colors.Gray, 0, tags);
        karaoke.ApplySizing(36);
        karaoke.Measure(new Size(300, 200));
        karaoke.Arrange(new Rect(0,0,300,200));
        foreach (var t in new[] { 0.1, 0.4, 0.8, 1.2, 2, 0.1 })
            karaoke.UpdateKaraokeProgress(t, Colors.Gray, Colors.White, true);
        Require(karaoke.Main.Inlines.FirstInline.Foreground is LinearGradientBrush, "reverse seek lost sweep");
        Require(FollowDuration(760, 750, 4, false) == 0, "large seek should snap");
        Require(FollowDuration(90, 750, .25, false) < .2, "short line overran next cue");
        Require(FollowDuration(90, 750, 4, true) < FollowDuration(90, 750, 4, false), "slow seek");
        foreach (var (width, height) in new[]{(480,390),(720,550),(779,600),(780,600),(800,600),(801,600),(1060,750),(1440,900),(1920,1080)})
        {
            root.Measure(new Size(width,height));
            root.Arrange(new Rect(0,0,width,height));
            root.UpdateLayout();
            ResizeLyrics();
            root.UpdateLayout();
            FollowActiveLine(false);
            root.UpdateLayout();
            var row = _rows[_activeIndex];
            var y = row.TranslatePoint(new Point(), root).Y;
            var center = _play.TranslatePoint(new Point(_play.ActualWidth/2,0),root).X;
            var size = row.Main.FontSize;
            Console.WriteLine($"{width} x {height} font={size} center={center:F1} line={y:F1} bar={_footerBar.ActualHeight}");
            Require(y > 0 && y + row.TextHeight <= height - _footerBar.ActualHeight, "current line behind toolbar");
            Require(Math.Abs(center-width/2.0)<2,"transport off center");
            Require(_footerBar.Background == Brushes.Black && _title.FontWeight == FontWeights.Bold, "classic bar styling changed");
            Require(_panel.CornerRadius == new CornerRadius(0) && _panel.Child.Clip == null
                && _chrome.CornerRadius.BottomLeft == 0 && _chrome.CornerRadius.BottomRight == 0,
                "rounded lower corners");
            if (width >= 780) Require(Math.Abs(_footerBar.ActualHeight - 88) < 1, "unexpected playback bar height");
            if (width == 801) Require(Math.Abs(size-lastSize) <= .5, "font jump");
            lastSize = size;
            _pointerInside = true; UpdatePlaybackBar(true);
            if (width is 480 or 1060 or 1440) Render($"with-bar-{width}",width,height);
            if (width is 480 or 780 or 1060)
            {
                _coordinator.TrackOffsetSeconds = -12.35;
                UpdateOffsetButton();
                root.UpdateLayout();
                var offsetLeft = _offsetBtn.TranslatePoint(new Point(), root).X;
                var titleRight = _title.TranslatePoint(new Point(_title.ActualWidth, 0), root).X;
                var timeRight = _duration.TranslatePoint(new Point(_duration.ActualWidth, 0), root).X;
                Require(_offsetBadge.Visibility == Visibility.Visible && _offsetBadge.ActualWidth > 0, "offset badge missing");
                if (width == 780) Render("with-offset-780",width,height);
                Require(offsetLeft > (width < 780 ? titleRight : timeRight),
                    $"offset overlaps controls at {width}, offset={offsetLeft} title={titleRight} duration={timeRight}");
                Require(Math.Abs(_play.TranslatePoint(new Point(_play.ActualWidth/2,0),root).X-width/2.0)<2,
                    "offset shifted playback controls");
                _coordinator.TrackOffsetSeconds = 0;
                UpdateOffsetButton();
                root.UpdateLayout();
            }
            if (width == 1060)
            {
                var timed = _lyrics.Lines[5];
                timed.Attachments[LineAttachments.TagTimeTag] = new InlineTimeTags([new(10,1),new(19,2)],3).ToString();
                RenderLyrics();
                _activeIndex = 5;
                _settings.ClassicBackgroundMode = "dynamic";
                _coverColors = ClassicLyricsPalette.ExtractBoth(bitmap);
                ApplyActivePalette();
                root.UpdateLayout();
                FollowActiveLine(false);
                root.UpdateLayout();
                row = _rows[5];
                row.UpdateKaraokeProgress(1.75,_subdued,Colors.White,true);
                Pump(690);
                Render("karaoke",width,height);
                // Optional local covers exercise the same worker and UI handoff as playback.
                for (int i = 0; i < covers.Length; i++)
                {
                    var bytes = File.ReadAllBytes(covers[i]);
                    var prepared = PrepareCoverAsync(bytes, CancellationToken.None)
                        .WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
                    _track = new TrackInfo($"Preview {i+1}", "Lyrx Studio", "Test", TimeSpan.FromSeconds(214), "Test");
                    CancelCoverLoad();
                    ApplyPreparedCover(prepared, _track, _coverGeneration, false, CancellationToken.None);
                    Pump(700);
                    Require(((SolidColorBrush)_panel.Background).Color == prepared.Colors.Current.Background, "cover did not settle");
                    Console.WriteLine($"Preview {i+1}: {prepared.Colors.Current.Background}");
                    Render($"cover-{i+1:D2}",width,height);
                }
                _cover.Source = bitmap;
                _coverBytes = null;
                _settings.ClassicBackgroundMode = "burgundy";
                ApplyActivePalette();
                Pump(690);
                y = row.TranslatePoint(new Point(),root).Y;
                for (int j = 0; j < 20; j++)
                {
                    _activeIndex = j % 2 == 0 ? pairs.Length - 1 : 5;
                    FollowActiveLine(false);
                    root.UpdateLayout();
                }
                Require(Math.Abs(y-row.TranslatePoint(new Point(),root).Y)<1, "repeated seeks drifted");
                var barHeight = _footerBar.ActualHeight;
                var railWidth = _progress.ActualWidth;
                _isFullscreen = true;
                _relayoutFooter?.Invoke();
                root.UpdateLayout();
                Require(_footerBar.ActualHeight == barHeight && _progress.ActualWidth == railWidth,
                    "fullscreen changed playback bar layout");
                _isFullscreen = false;
                _relayoutFooter?.Invoke();
                root.UpdateLayout();
            }
            _pointerInside = false; UpdatePlaybackBar(true);
            Require(_playbackLayer.Opacity == 0 && !_playbackLayer.IsHitTestVisible, "hidden playback bar intercepts clicks");
            if (width is 480 or 1060 or 1440) Render($"lyrics-{width}", width,height);
            Require(Math.Abs(y-row.TranslatePoint(new Point(),root).Y)<.1, "lyric shifted on hide");
            _activeIndex = pairs.Length - 1;
            ApplyActivePalette();
            FollowActiveLine(false);
            root.UpdateLayout();
            var last = _rows[_activeIndex];
            var lastY = last.TranslatePoint(new Point(), root).Y;
            Require(lastY >= 0 && lastY + last.TextHeight <= height - _footerBar.ActualHeight,
                "wrapped last line covered at " + width);
            if (width == 480) Render("wrapped",width,height);
            _activeIndex = 5;
            ApplyActivePalette();
        }
        void MouseEvent(RoutedEvent routedEvent) => RaiseEvent(new System.Windows.Input.MouseEventArgs(
            System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = routedEvent });
        MouseEvent(MouseEnterEvent);
        MouseEvent(MouseLeaveEvent);
        Require(_hidePlayback.Interval == TimeSpan.FromSeconds(5) && _fullscreenIdle.Interval == _hidePlayback.Interval,
            "unexpected default playback delay");
        Pump(3200);
        Require(_playbackLayer.Opacity == 1 && _playbackLayer.IsHitTestVisible, "brief leave hid the toolbar");
        MouseEvent(MouseEnterEvent); Pump(2350);
        Require(_playbackLayer.Opacity == 1 && !_hidePlayback.IsEnabled, "return failed to cancel pending hide");
        // Verify the configured timer separately from the frame on which WPF completes the fade.
        void WaitForHide()
        {
            var deadline = Environment.TickCount64 + _settings.PlaybackHideDelaySeconds * 1000 + 550;
            while (_playbackLayer.IsHitTestVisible && Environment.TickCount64 < deadline) Pump(25);
            Require(!_playbackLayer.IsHitTestVisible, "hide timer did not start the transition");
            var transition = PlaybackTransition(1, 0);
            Require(transition.KeyFrames[^1].KeyTime.TimeSpan == TimeSpan.FromMilliseconds(360),
                "unexpected hide animation duration");
            deadline = Environment.TickCount64 + 900;
            while (_playbackLayer.Opacity > 0 && Environment.TickCount64 < deadline) Pump(16);
        }
        MouseEvent(MouseLeaveEvent); WaitForHide();
        Require(_playbackLayer.Opacity == 0 && _controlsSlide.Y == 10,
            $"leave timer failed: opacity={_playbackLayer.Opacity} slide={_controlsSlide.Y} reveal={GetValue(PlaybackRevealProperty)} base={GetAnimationBaseValue(PlaybackRevealProperty)}");
        _settings.PlaybackHideDelaySeconds = 2;
        ConfigurePlaybackDelay();
        Require(_fullscreenIdle.Interval == TimeSpan.FromSeconds(2) && _hidePlayback.Interval == _fullscreenIdle.Interval,
            "custom delay did not apply");
        _isFullscreen = true;
        MouseEvent(MouseEnterEvent);
        WaitForHide();
        Require(_playbackLayer.Opacity == 0 && !_playbackLayer.IsHitTestVisible, "fullscreen did not hide");
        SetPointerInside(true);
        Pump(430);
        Require(_playbackLayer.Opacity == 1 && _controlsSlide.Y == 0, "fullscreen did not wake");
        ShowPlaybackBar(false);
        Pump(165);
        var partialReveal = (double)GetValue(PlaybackRevealProperty);
        if (SystemParameters.ClientAreaAnimation)
            Require(partialReveal is > 0 and < 1 && _controlsSlide.Y > 0, "missing control exit motion");
        ShowPlaybackBar(true);
        Pump(450);
        Require(_playbackLayer.Opacity == 1 && _footerBar.Child.Opacity == 1 && _controlsSlide.Y == 0, "interrupted exit stuck");
        _keyboardPlayback = true;
        UpdatePlaybackBar();
        Require(!_fullscreenIdle.IsEnabled && KeepPlaybackBarVisible, "keyboard navigation could time out");
        _keyboardPlayback = false;
        _isFullscreen = false;
        SetPointerInside(false);
        _settings.AutoHidePlaybackBar=false; UpdatePlaybackBar(true);
        Require(_playbackLayer.Opacity==1, "always-show setting failed");
        EnterShareSelectionMode(5);
        Require(_playbackLayer.Opacity==0, "share actions obscured");
        ExitShareSelectionMode(false);
        Require(_playbackLayer.Opacity==1, "playback bar missing after selection");
        SetCurrentValue(TranslationProgressProperty, 0d);
        root.Measure(new Size(1060,750));
        root.Arrange(new Rect(0,0,1060,750));
        root.UpdateLayout();
        FollowActiveLine(false);
        root.UpdateLayout();
        Require(_rows[5].TextHeight <= _rows[5].Main.ActualHeight + 1,"hidden translation reserves height");
        Render("single",1060,750);
        CheckRapidCoverTransitions();
        CheckBackgroundCoverLoad();
        Console.WriteLine("PASS: playback visibility, interruption, layout, rapid 20-track palette transitions and current line");
    }

    private void CheckRapidCoverTransitions()
    {
        void Require(bool ok, string msg)
        {
            if (!ok) throw new InvalidOperationException(msg);
        }

        _settings.ClassicBackgroundMode = "dynamic";
        Color[] cycle =
        [
            Color.FromRgb(20, 45, 92),
            Color.FromRgb(231, 131, 83),
            Color.FromRgb(118, 146, 31),
            Colors.White,
            Color.FromRgb(170, 35, 30),
            Color.FromRgb(169, 192, 202),
        ];

        long prevGen = _coverGeneration;
        (Color Background, Color Subdued) lastExpected = default;
        var panelBrush = (SolidColorBrush)_panel.Background;

        for (int i = 1; i <= 20; i++)
        {
            var nextTrack = new TrackInfo($"Rapid {i}", "Lyrx Test", $"Album {i}", TimeSpan.FromSeconds(200), "Test");
            _track = nextTrack;
            CancelCoverLoad();
            Require(_coverGeneration > prevGen, "cover generation did not advance on track switch");
            prevGen = _coverGeneration;

            var c = cycle[i % cycle.Length];
            byte[] px = [c.B, c.G, c.R, 255];
            var coverBmp = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, px, 4);
            lastExpected = ClassicLyricsPalette.FromCover(coverBmp);
            _coverColors = ClassicLyricsPalette.ExtractBoth(coverBmp);
            ApplyActivePalette();

            // Simulate an interrupted mid-transition frame (45ms into 600ms fade) and verify zero white flash
            Pump(45);
            double midLum = ClassicLyricsPalette.RelativeLuminance(panelBrush.Color);
            Require(midLum < 0.25, $"palette transition flashed bright (lum={midLum:F4}) at step {i}");

        }

        Pump(660);
        Require(_background == lastExpected.Background && panelBrush.Color == lastExpected.Background,
            $"final background after 20 rapid switches ({panelBrush.Color}) did not settle on 20th track ({lastExpected.Background})");
    }

    private void CheckBackgroundCoverLoad()
    {
        static byte[] Encode(int width, int height, byte tint)
        {
            var data = new byte[width * height * 4];
            for (int i = 0; i < width * height; i++)
            {
                data[i * 4] = tint;
                data[i * 4 + 1] = (byte)(i % width * 255 / width);
                data[i * 4 + 2] = (byte)(i / width * 255 / height);
                data[i * 4 + 3] = 255;
            }
            var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, data, width * 4);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            return stream.ToArray();
        }

        var oldTrack = _track!;
        var oldGeneration = _coverGeneration;
        var pending = PrepareCoverAsync(Encode(320, 1280, 10), CancellationToken.None);
        CancelCoverLoad();
        var track = _track = new TrackInfo("New", "Test", "Album", TimeSpan.FromMinutes(3), "Test");
        var bytes = Encode(600, 600, 220);
        var latest = PrepareCoverAsync(bytes, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
        var late = pending.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
        if (!latest.Bitmap.IsFrozen || latest.Bitmap.PixelWidth != 600 || late.Bitmap.PixelHeight != 1024)
            throw new InvalidOperationException("Wrong cover size or unsafe cross-thread bitmap");
        ApplyPreparedCover(latest, track, _coverGeneration, true, CancellationToken.None);
        // Deliver old results after the latest one, isolating each guard independently.
        ApplyPreparedCover(late, track, oldGeneration, false, CancellationToken.None);
        ApplyPreparedCover(late, oldTrack, _coverGeneration, false, CancellationToken.None);
        ApplyPreparedCover(late, track, _coverGeneration, false, new CancellationToken(true));
        if (_cover.Source != latest.Bitmap || _coverBytes != bytes || !_coverFromSmtc ||
            _coverColors != latest.Colors)
            throw new InvalidOperationException("Late cover replaced current artwork or colors");
        var cancelled = new CancellationToken(true);
        try
        {
            PrepareCoverAsync(bytes, cancelled).WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
            throw new InvalidOperationException("Cancelled decode returned a cover");
        }
        catch (OperationCanceledException e) when (e.CancellationToken == cancelled) { }
        ResetCoverPalette();
        if (_coverColors.Current != ClassicLyricsPalette.FromCover(null) || _coverColors.Legacy != ClassicLyricsPalette.FromCoverLegacy(null))
            throw new InvalidOperationException("Missing cover did not restore dynamic fallback");
        Console.WriteLine("PASS: background decode, limits, cancellation, stale cover rejection and fallback");
    }
}
