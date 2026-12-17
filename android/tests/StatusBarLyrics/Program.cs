using System.Runtime.CompilerServices;
using System.Text.Json;
using Musebase.Android.Services;
using Musebase.Engine;

// Run on the desktop without a device. Simulate the pixel boundaries returned by TextLayout.
static void Check(bool condition, [CallerArgumentExpression(nameof(condition))] string? description = null)
{
    if (!condition) throw new InvalidOperationException(description);
}

var options = new StatusBarLyricsOptions();
var state = PlaybackViewState.Empty with
{
    LineContent = "  星光🌙  ",
    LineTranslation = "  Starlight  ",
    LineSpanSeconds = 8,
    KaraokeDurationSeconds = 4,
    Karaoke = [new(0, 0), new(3, 1), new(4, 1.5), new(4, 2), new(5, 4)]
};
var line = StatusBarLine.From(state, options);
Check(line.Text == "星光🌙" && line.LeadingSpaces == 2);
float Boundary(int i) => i switch { 0 => 0, 1 => 12, 2 => 28, 4 => 48, _ => throw new Exception("split surrogate") };
var timeline = StatusBarTimeline.Create(line, Boundary)!;
Check(timeline.PositionAt(-1) == 0);
Check(timeline.PositionAt(1) == 12);
Check(timeline.PositionAt(1.25) == 20);
Check(timeline.PositionAt(1.75) == 28);
Check(timeline.PositionAt(3) == 38);
Check(timeline.PositionAt(8) == 48);
Check(timeline.PositionAt(0.5) == 6); // seek backwards
var rtl = StatusBarTimeline.Create(line, i => 48 - Boundary(i))!;
Check(rtl.PositionAt(1) == 36 && rtl.PositionAt(4) == 0);
Check(StatusBarTimeline.Create(line, i => i == 1 ? 30 : Boundary(i)) == null);
Check(StatusBarTimeline.Create(line with { Marks = null }, Boundary) == null);
Check(StatusBarTimeline.Create(line with { Marks = [new(0, 0)] }, Boundary) == null);
Check(StatusBarTimeline.Create(line with { Marks = [new(3, 2), new(4, 1)] }, Boundary) == null);
Check(StatusBarTimeline.Create(line with { Marks = [new(4, double.NaN)] }, Boundary) == null);
var incomplete = StatusBarTimeline.Create(line with { Marks = [new(4, 2)] }, Boundary)!;
Check(incomplete.PositionAt(3) == 38 && incomplete.PositionAt(5) == 48);
var duplicate = StatusBarTimeline.Create(line with { Marks = [new(3, 1), new(4, 1), new(6, 3)] }, Boundary)!;
Check(duplicate.PositionAt(1) == 28 && duplicate.PositionAt(2) == 38);
options.PreferTranslation = true;
var translated = StatusBarLine.From(state, options);
Check(translated.Text == "Starlight" && translated.Marks == null);
Check(StatusBarLine.From(state with { LineTranslation = " " }, options).Marks != null);
options.Karaoke = false;
Check(StatusBarLine.From(state with { LineTranslation = null }, options).Marks == null);
Check(StatusBarTimeline.Translation(30, 100, 300) == 0);
Check(StatusBarTimeline.Translation(120, 100, 300) == -70);
Check(StatusBarTimeline.Translation(290, 100, 300) == -200);
Check(StatusBarTimeline.Translation(60, 100, 80) == 0);
Check(StatusBarLyricsOptions.ScrollFraction(2, 4) == .5f);
Check(StatusBarLyricsOptions.ScrollFraction(4, 0) == 0);
Console.WriteLine("PASS: timing, seek, pauses, Unicode, RTL, translation, fallback, scroll bounds");

var json = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
AndroidAppSettings Load(string data)
{
    var result = JsonSerializer.Deserialize<AndroidAppSettings>(data, json)!;
    result.NormalizeFloatingLyrics();
    return result;
}
Check(Load("{}").Mode == FloatingMode.Free);
Check(Load("""{"desktopLyricsAutoAnchor":true}""").Mode == FloatingMode.Smart);
var settings = Load("""
    {"desktopLyricsAutoAnchor":true,"statusBarLyrics":true,"desktopLyricsCapsule":true,
     "desktopLyricsTextSize":"large","desktopLyricsVerticalPosition":0.42,"desktopLyricsShowTranslation":false,
     "statusBarStyle":{"widthPercent":81,"gapDp":3}}
    """);
Check(settings.Mode == FloatingMode.StatusBar && !settings.DesktopLyricsAutoAnchor);
Check(settings.StatusBarStyle.HighlightRgb == 0x5BFFB3);
Check(settings.SmartStyle == settings.FreeStyle && settings.SmartStyle.ShowTranslation == false);
settings.Mode = FloatingMode.Smart;
settings.DesktopStyle.Capsule = false;
settings.DesktopStyle.TextSize = "compact";
settings.DesktopStyle.HideInLandscape = true;
settings.StatusBarStyle.HighlightRgb = 0x005DEF;
var restored = Load(JsonSerializer.Serialize(settings, json));
Check(restored.Mode == FloatingMode.Smart && restored.DesktopStyle.FontSizes.Original == 14);
Check(!restored.DesktopStyle.Capsule && restored.DesktopStyle.HideInLandscape);
restored.Mode = FloatingMode.Free;
Check(restored.DesktopStyle.Capsule && restored.DesktopStyle.FontSizes.Original == 19);
Check(!restored.DesktopStyle.HideInLandscape && restored.DesktopLyricsVerticalPosition == 0.42f);
restored.Mode = FloatingMode.StatusBar;
Check(restored.StatusBarStyle.HighlightRgb == 0x005DEF && restored.StatusBarStyle.WidthPercent == 81);
foreach (var color in new[] { -1, 0, 0xFFFFFF, 0x1000000 })
{
    var style = new StatusBarLyricsOptions { HighlightRgb = color };
    style.Normalize();
    Check(style.HighlightRgb == (color is 0 or 0xFFFFFF ? color : StatusBarLyricsOptions.DefaultHighlight));
}
Console.WriteLine("PASS: legacy migration, independent mode preferences, RGB validation and persistence");

// K70 Ultra, 1220 x 2712. Expanded title, search field and the first settings rows.
AnchorObstacle[] rows = [
    new(69, 296, 339, 392), new(0, 416, 1220, 555),
    new(30, 566, 1190, 744), new(30, 759, 1190, 922),
    new(30, 922, 1190, 1061), new(30, 1061, 1190, 1200)
];
Check(LyricsAnchor.Find(rows, 142, 936, 565, 1193, 10, 90, 565) == null);
Check(LyricsAnchor.Find(rows, 142, 936, 148, 416, 10, 138, null) == 148);
Check(LyricsAnchor.Find(rows, 142, 936, 148, 416, 10, 139, null) == null);
// A side button does not block the center. A newly scrolled row invalidates an old position.
AnchorObstacle[] controls = [new(1100, 150, 1200, 580), new(0, 310, 1220, 420)];
Check(LyricsAnchor.Find(controls, 142, 936, 150, 600, 10, 90, 210) == 210);
Check(LyricsAnchor.Find(controls, 142, 936, 150, 600, 10, 90, 250) == 150);
Check(LyricsAnchor.Find(controls, 142, 936, 150, 600, 10, 165, 250) == 430);
Check(LyricsAnchor.Find(controls, 142, 936, 150, 600, 10, 171, null) == null);
Check(LyricsAnchor.Place(rows, 142, 936, 138, 416, 1193, 10, 138, 187, 565, true) == 148);
Check(LyricsAnchor.Place(rows, 142, 936, 138, 416, 1193, 10, 138, 187, 565, false) == null);
AnchorObstacle[] compass = [new(1081, 153, 1190, 262), new(30, 294, 1190, 442), new(0, 462, 1220, 594)];
Check(LyricsAnchor.Place(compass, 142, 936, 138, 277, 1193, 10, 90, 187, 604, true) == null);
Check(LyricsAnchor.Place(compass, 246, 728, 138, 277, 1193, 10, 90, 187, 604, true) == 148);
Console.WriteLine("PASS: dense rows, header space, side controls, scroll and exact gap boundaries");

// Substitute measured row heights in pixels; Android supplies its own metrics at runtime.
static int Height(SmartStage stage, int width) => stage switch
{
    SmartStage.Bilingual => 138,
    SmartStage.Original => 90,
    SmartStage.Compact => 55,
    SmartStage.StatusBar => 75,
    _ => throw new InvalidOperationException()
};
var profile = Load("""
    {"desktopLyricsAutoAnchor":true,"statusBarStyle":{"widthPercent":100,"gapDp":64,"fontSp":20}}
    """);
Check(profile.Mode == FloatingMode.Smart && profile.SmartStatusBarFallback);
var saved = JsonSerializer.Serialize(profile, json);
var status = profile.StatusBarStyle;
Check(profile.SmartFallbackFor(true, false) == status);
Check(profile.SmartFallbackFor(false, false) == null);
Check(profile.SmartFallbackFor(true, true) == null);
var area = new SmartArea(0, 138, 1220, 2620, 416, true, 1193, 2.6f);
var expanded = area.Choose(rows, null, true, status, Height);
Check(expanded == new SmartPlacement(SmartStage.Bilingual, 142, 148, 936, 138));
Check(area.Choose(rows, null, false, status, Height).Stage == SmartStage.Original);
var compassArea = area with { Header = 277 };
Check(compassArea.Choose(compass, null, true, status, Height)
    == new SmartPlacement(SmartStage.Original, 246, 148, 728, 90));
AnchorObstacle[] smallGap = [new(0, 213, 1220, 1193)];
Check(area.Choose(smallGap, null, true, status, Height)
    == new SmartPlacement(SmartStage.Compact, 142, 148, 936, 55));
AnchorObstacle[] sideMenus = [new(0, 138, 320, 1193), new(900, 138, 1220, 1193)];
Check(area.Choose(sideMenus, null, true, status, Height)
    == new SmartPlacement(SmartStage.Compact, 350, 426, 520, 55));
// The store's top bar, tabs and recommendation grid leave no free strip.
AnchorObstacle[] feed = [new(0, 138, 1220, 311), new(0, 296, 1220, 420),
    new(0, 420, 1220, 789), new(0, 789, 1220, 1193)];
var dense = area.Choose(feed, expanded.Y, true, status, Height);
Check(dense == new SmartPlacement(SmartStage.StatusBar, 0, 304, 1220, 75));
Check(area.Choose(feed, null, true, null, Height).Stage == SmartStage.Hidden);
Check((area with { Bottom = 360, Limit = 350 }).Choose(feed, null, true, status, Height).Stage == SmartStage.Hidden);
Check((area with { Right = 200 }).Choose([], null, true, status, Height).Stage == SmartStage.Hidden);
Check(area.Choose(rows, dense.Y, true, status, Height) == expanded);
Check(JsonSerializer.Serialize(profile, json) == saved);
profile.SmartStatusBarFallback = false;
Check(!Load(JsonSerializer.Serialize(profile, json)).SmartStatusBarFallback);
Check(profile.SmartFallbackFor(true, false) == null);
Console.WriteLine("PASS: five smart stages, K70 Ultra layouts, automatic recovery and independent status preferences");

// Actual WeChat Discover <-> Moments window rectangles on the K70 Ultra.
// The window slides in from the right, then the old page slides back from the left.
var transition = new AnchorWindowTransition();
var weChat = area with { Header = 273, HasHeader = false };
var stable = weChat.Choose([], null, true, status, Height);
Check(stable.X == 142 && stable.Y == 283 && stable.Width == 936);
foreach (var (left, right) in new[] { (610, 1830), (-246, 973), (822, 2042), (-269, 950) })
{
    var clipped = weChat with { Left = Math.Max(0, left), Right = Math.Min(1220, right) };
    Check(clipped.Choose([], stable.Y, true, status, Height) != stable);
    Check(transition.ShouldDefer(left, 0, right - left, 2712, 1220, 2712));
    Check(!transition.ShouldDefer(0, 0, 1220, 2712, 1220, 2712));
    Check(weChat.Choose([], stable.Y, true, status, Height) == stable);
}
// App launches on HyperOS also scale the incoming window. These are real frames
// from Clock, Calculator, Compass, NetEase and Browser, including their final few pixels.
foreach (var (left, top, right, bottom) in new[]
    { (29, 18, 1233, 2694), (206, 96, 1340, 2616), (100, 55, 1271, 2657),
      (643, 136, 1741, 2576), (4, 3, 1221, 2709), (10, 7, 1224, 2705) })
{
    Check(transition.ShouldDefer(left, top, right - left, bottom - top, 1220, 2712));
    Check(!transition.ShouldDefer(0, 0, 1220, 2712, 1220, 2712));
}
Check(!transition.ShouldDefer(207, 1207, 805, 654, 1220, 2712)); // Baidu dialog
var parentWindow = new AnchorObstacle(0, 0, 1220, 2712);
Check(LyricsAnchor.IsCenteredDialog(new(241, 696, 979, 2101), parentWindow)); // Xiaomi Store
Check(LyricsAnchor.IsCenteredDialog(new(207, 1207, 1012, 1861), parentWindow)); // Baidu
Check(!LyricsAnchor.IsCenteredDialog(new(610, 0, 1220, 2712), parentWindow));
Check(!LyricsAnchor.IsCenteredDialog(new(20, 300, 740, 1500), parentWindow));
Check(!LyricsAnchor.IsCenteredDialog(parentWindow, parentWindow));
var appContent = new AnchorObstacle(0, 138, 1220, 2660);
Check(LyricsAnchor.IsIsolatedDialog(new(241, 696, 979, 2101), appContent, 5));
Check(!LyricsAnchor.IsIsolatedDialog(new(241, 696, 979, 2101), parentWindow, 5));
Check(!LyricsAnchor.IsIsolatedDialog(new(241, 450, 979, 1855), appContent, 5));
Check(!LyricsAnchor.IsIsolatedDialog(new(610, 138, 1220, 2660), appContent, 5));
Check(!transition.ShouldDefer(61, 136, 1098, 2440, 1220, 2712)); // fully on-screen
Check(LyricsAnchor.IsPageBody(0, 277, 1220, 2435, 1220, 2712, 468));
Check(!LyricsAnchor.IsPageBody(207, 1207, 805, 654, 1220, 2712, 468));
Check(!LyricsAnchor.IsPageBody(0, 833, 1220, 1879, 1220, 2712, 468));
Check(!LyricsAnchor.IsPageBody(0, 277, 610, 2435, 1220, 2712, 468));
var weatherArea = area with { Header = 277, HasHeader = false };
AnchorObstacle[] weatherControls = [new(94, 278, 289, 345), new(65, 833, 313, 952)];
Check(weatherArea.Choose(weatherControls, null, true, status, Height)
    == new SmartPlacement(SmartStage.Bilingual, 142, 355, 936, 138));
Console.WriteLine("PASS: scaled app switches, weather scroll body, labels and modal bounds");

// The overlay moves from its actual on-screen position, even when an earlier
// animation hasn't reached the old target yet.
var openArea = area with { Header = 138, HasHeader = false };
var clockTarget = new SmartPlacement(SmartStage.Bilingual, 142, 402, 936, 133);
var slide = AnchorMotion.Plan(148, clockTarget, openArea, [], true);
Check(!slide.Reveal && slide.From == 148 && slide.DurationMs is >= 170 and <= 280);
var reverse = AnchorMotion.Plan(278.5f, expanded, openArea, [], true);
Check(!reverse.Reveal && reverse.From == 278.5f && reverse.DurationMs < slide.DurationMs);
Check(AnchorMotion.Plan(148, clockTarget, openArea, [], false) == new AnchorMotion(402, 0, false));
Check(AnchorMotion.Plan(398, clockTarget, openArea, [], true).DurationMs == 0);
Check(AnchorMotion.Plan(402, clockTarget, openArea, [], true).DurationMs == 0);
Check(AnchorMotion.Plan(148, default, openArea, [], true).DurationMs == 0);
var blocked = AnchorMotion.Plan(148, clockTarget, openArea, [new(145, 295, 950, 360)], true);
Check(blocked.Reveal && blocked.From is > 370 and < 402 && blocked.DurationMs == 200);
Check(AnchorMotion.Plan(148, clockTarget, openArea, [new(0, 295, 110, 360)], true) == slide);
Check(AnchorMotion.Plan(148, clockTarget, openArea with { Header = 392 }, [], true).Reveal);
var backToStrip = AnchorMotion.Plan(402, dense, area, feed, true);
Check(backToStrip.Reveal && backToStrip.From > dense.Y && backToStrip.From <= dense.Y + dense.Height / 4);
Check(AnchorMotion.Plan(1150, expanded, openArea, [], true).Reveal);
Console.WriteLine("PASS: anchor motion, interrupted travel, blocked paths, fallback and disabled animations");
// Genuine split screen, floating windows, and persistent offsets must still settle.
Check(!transition.ShouldDefer(610, 0, 610, 2712, 1220, 2712));
Check(!transition.ShouldDefer(0, 1300, 1220, 1412, 1220, 2712));
Check(!transition.ShouldDefer(100, 350, 800, 1350, 1220, 2712));
Check(transition.ShouldDefer(0, 800, 1220, 2712, 1220, 2712));
transition.Reset();
for (var i = 0; i < 3; i++) Check(transition.ShouldDefer(822, 0, 1220, 2712, 1220, 2712));
Check(!transition.ShouldDefer(822, 0, 1220, 2712, 1220, 2712));
Check(!transition.ShouldDefer(822, 0, 1220, 2712, 1220, 2712));
// At ~550 ms per launch, consecutive apps can supply the very same scaled
// bounds. No intermediate frame should spend the next window's retry budget.
for (var id = 1; id <= 21; id++)
{
    for (var sample = 0; sample < 3; sample++)
        Check(transition.ShouldDefer(1159, 136, 1098, 2440, 1220, 2712, id));
}
foreach (var x in new[] { 1044, 1044, 1205, 1205, 1159, 1159, 800, 800, 745, 745 })
    Check(transition.ShouldDefer(x, 136, 1098, 2440, 1220, 2712, 21));
Check(!transition.ShouldDefer(0, 0, 1220, 2712, 1220, 2712, 21));
Console.WriteLine("PASS: WeChat Moments entry and return, split screen, floating windows and bounded rechecks");

// Switching widths while a line plays must preserve elapsed time, including after a seek.
Check(StatusBarLine.Original(state) == line);
Check(StatusBarTimeline.LineTranslation(0, 8, 500, false) == 0);
Check(StatusBarTimeline.LineTranslation(4, 8, 500, false) == -250);
Check(StatusBarTimeline.LineTranslation(4, 8, 200, false) == -100);
Check(StatusBarTimeline.LineTranslation(8, 8, 500, false) == -500);
Check(StatusBarTimeline.LineTranslation(2, 8, 500, false) == -93.75f);
Check(StatusBarTimeline.LineTranslation(2, 8, 500, true) == -406.25f);
Check(StatusBarTimeline.LineTranslation(4, 8, 0, true) == 0);
Check(StatusBarTimeline.Translation(timeline.PositionAt(3), 20, 48) == -28);
Check(StatusBarTimeline.Translation(timeline.PositionAt(.5), 20, 48) == 0);
Console.WriteLine("PASS: word and line scrolling, resized viewport, backward seeks and RTL");

// Stress changing pages with sorted obstacles, variable font metrics and a prior anchor.
var random = new Random(1217);
int? last = null;
for (int i = 0; i < 2000; ++i)
{
    var screen = area with { Header = random.Next(140, 510), HasHeader = i % 2 == 0 };
    var boxes = Enumerable.Range(0, random.Next(20)).Select(_ =>
    {
        var left = random.Next(900);
        var top = random.Next(1200);
        return new AnchorObstacle(left, top, left + random.Next(1, 1221 - left), top + random.Next(1, 500));
    }).OrderBy(r => r.Top).ToArray();
    int extra = random.Next(60);
    int MeasureRow(SmartStage s, int w) => Height(s, w) + extra;
    var result = screen.Choose(boxes, last, i % 3 != 0, null, MeasureRow);
    if (result.Stage == SmartStage.Hidden) { last = null; continue; }
    Check(result.Stage != SmartStage.StatusBar);
    Check(result.Stage != SmartStage.Bilingual || i % 3 != 0);
    Check(result.X >= screen.Left && result.X + result.Width <= screen.Right);
    Check(result.Y >= screen.Top + 10 && result.Y + result.Height <= screen.Limit);
    Check(!boxes.Any(r => r.Overlaps(result.X, result.Width, 10)
        && r.Top - 10 < result.Y + result.Height && r.Bottom + 10 > result.Y));
    Check(screen.Choose(boxes, result.Y, i % 3 != 0, null, MeasureRow) == result);
    last = result.Y;
}
Console.WriteLine("PASS: 2000 simulated page changes, bounds, obstacle clearance and placement stability");
