using System.Runtime.CompilerServices;
using Musebase.Android.Services;
using Musebase.Core;
using Musebase.Core.Search;
using Musebase.Core.Translation;
using Musebase.Engine;

var player = new Player();
var dispatcher = new ManualDispatcher();
using var engine = new LyricsCoordinator(player, dispatcher, new LyricsSearchService(new TestLyrics()));
engine.Start();

void ExpectLine(string expected)
{
    dispatcher.Tick();
    var line = StatusBarLine.From(engine.CurrentState, new StatusBarLyricsOptions());
    if (line.Text != expected)
        throw new Exception($"At {player.Now}: expected '{expected}', got '{line.Text}'");
}

// The raw report from the long track is already past the shorter track's blank outro.
player.Report(100_000, "Long", 90_000, 99_000);
ExpectLine("Long verse");
player.Report(101_000, "Short", 90_000, 99_000);
ExpectLine("");
player.Report(103_500, "Short", 90_000, 99_000);
ExpectLine("Short intro");
player.Report(106_000, "Short", 90_000, 99_000);
ExpectLine("Short verse");
player.Report(106_500, "Short", 2_000, 106_500);
ExpectLine("Short intro");
if (player.Clock.Estimating) throw new Exception("Seek did not replace the estimate");

// Missing progress, pause during the intro, resume, then skip twice in quick succession.
player.Report(107_000, "Next", -1, 0);
player.Report(108_000, "Next", -1, 0, playing: false);
player.Report(128_000, "Next", -1, 0, playing: true);
ExpectLine("");
player.Report(129_500, "Next", -1, 0);
ExpectLine("Next intro");
player.Report(130_000, "Skipped", -1, 0);
player.Report(130_500, "Final", -1, 0);
ExpectLine("");
player.Report(133_000, "Final", -1, 0);
ExpectLine("Final intro");
player.Report(135_500, "Final", 10_000, 135_500);
ExpectLine("Final verse");
player.Report(136_000, "Instrumental", -1, 0);
player.Report(155_000, "Instrumental", -1, 0);
ExpectLine("");
player.Report(160_000, "Long", 125_000, 160_000);
ExpectLine("Long verse");
player.Report(161_000, "Clamped", 60_000, 161_000);
player.Report(163_500, "Clamped", 60_000, 163_500);
ExpectLine("Clamped intro");
player.Report(166_000, "Clamped", 5_000, 166_000);
ExpectLine("Clamped verse");

var clock = new MediaSessionClock();
void Check(long expected, string title, long now, long position, long timestamp, float speed = 1)
{
    var anchor = clock.Observe(title, position, timestamp, true, speed, now);
    var actual = anchor.Position < 0 ? -1 : anchor.Position + (long)((now - anchor.Clock) * speed);
    if (actual != expected) throw new Exception($"{title} at {now}: {actual} != {expected}");
}
Check(-1, "A", 1000, -1, 0); // initial attach at an unknown position
Check(31000, "A", 2000, 30000, 1000);
Check(0, "A", 3000, 0, 3000);
Check(500, "B", 3500, 0, 3000); // position reset before metadata
Check(3000, "B", 6000, 0, 3000);
Check(0, "C", 6500, 0, 3000, 2);
Check(5000, "C", 9000, 0, 3000, 2);
Check(25000, "C", 9500, 25000, 0);
Check(27500, "C", 12000, 25000, 0);
Check(0, "D", 12500, 25000, 0);
Check(2500, "D", 15000, 25000, 0);
Check(91000, "D", 15500, 91000, 15500);
Check(0, "E", 16000, 91500, 16000); // old timeline extrapolated by the session
Check(2500, "E", 18500, 94000, 18500);
Check(5000, "E", 21000, 94000, 21000); // refreshed timestamp, position stuck
Check(5500, "E", 21500, 5500, 21500);
Check(0, "F", 22000, 0, 22000);
Check(2500, "F", 24500, 0, 24500);
Check(5000, "F", 27000, 0, 27000);
Check(30000, "F", 27500, 30000, 27500);
Check(0, "F", 28000, 0, 28000); // explicit seek to the start

var failures = new List<string>();
void Verify(bool condition, string scenario)
{
    Console.WriteLine($"{(condition ? "PASS" : "FAIL")}: {scenario}");
    if (!condition) failures.Add(scenario);
}
void VerifyIntro(string scenario)
{
    dispatcher.Tick();
    Verify(engine.CurrentState.LineContent == $"{player.CurrentTrack!.Title} intro", scenario);
}

player.Report(200_000, "Cover", 58_000, 200_000);
player.Report(201_000, "Cover", 58_000, 200_000, artist: "Other");
player.Report(203_500, "Cover", 58_000, 200_000, artist: "Other");
VerifyIntro("same title, different singer");
player.Report(210_000, "Metadata", 18_000, 210_000, artist: "");
player.Report(211_000, "Metadata", 18_000, 210_000);
Verify(player.GetEstimatedPosition()?.TotalSeconds == 19, "artist metadata filled late");
player.Report(300_000, "Reset", 0, 210_000);
player.Report(302_500, "Reset", 0, 210_000);
VerifyIntro("position reset with previous timestamp");
player.Report(310_000, "Repeat", 0, 310_000);
player.Report(370_000, "Repeat", 0, 370_000);
player.Report(372_500, "Repeat", 0, 370_000);
VerifyIntro("repeat from zero after the track ends");
player.Report(373_000, "Long", 0, 373_000);
player.Report(404_000, "Fresh", 31_000, 404_000);
player.Report(406_500, "Fresh", 33_500, 406_500);
VerifyIntro("old timeline extrapolated from zero after metadata changed");
player.Report(407_000, "Fresh", 42_000, 407_000);
player.Report(408_000, "Missing", -1, 0);
player.Report(408_300, "Missing", 0, 407_000);
player.Report(409_200, "Missing", 0, 407_000);
Verify(player.GetEstimatedPosition()?.TotalMilliseconds == 900, "reset ignores previous timestamp after unknown position");
var session = new MediaSessionClock();
session.Observe("Alpha", 126000, 1000, true, 1, 1000, 600000);
var stale = session.Observe("Beta", 128000, 3000, true, 1, 3000, 600000);
Verify(stale == (0, 3000) && session.Estimating, "metadata first rejects previous Android session progress");
Verify(session.Observe("Beta", 130000, 5000, true, 1, 5000, 600000) == (2000, 5000),
    "polling old extrapolated time cannot overwrite the intro");
Verify(session.Observe("Beta", 25000, 6000, true, 1, 6000, 600000) == (25000, 6000) && !session.Estimating,
    "real player position takes over after a handover");
session.Observe("Gamma", -1, 0, true, 1, 7000, 600000);
Verify(session.Observe("Gamma", -1, 0, true, 1, 10500, 600000) == (3500, 10500),
    "missing position and timestamp after a skip use local elapsed time");
session.Observe("Gamma", 28000, 11000, true, 1, 11000, 600000, "Artist", "Studio");
Verify(session.Observe("Gamma", 29000, 12000, true, 1, 12000, 600000, "Artist", "Live") == (0, 12000),
    "same title on different albums does not reuse the previous timeline");
var initial = new MediaSessionClock();
Verify(initial.Observe("Unknown", -1, 0, true, 1, 100).Position < 0,
    "initial attach with no position does not invent an intro");

// A player can resume the next track before publishing its title. Android may
// project that position on each read or return the original sample unchanged.
foreach (var projected in new[] { false, true })
{
    var resume = new MediaSessionClock();
    resume.Observe("A", 126000, 1000, true, 1, 1000);
    resume.Observe("A", 37577, 5000, true, 1, 5000);
    if (projected) resume.Observe("A", 38077, 5500, true, 1, 5500);
    var anchor = projected
        ? resume.Observe("B", 38577, 6000, true, 1, 6000)
        : resume.Observe("B", 37577, 5000, true, 1, 6000);
    Verify(!resume.Estimating && anchor.Position + 20423 - anchor.Clock == 53000,
        $"resume before metadata stays synchronized at 53s (projected={projected})");
    Verify(resume.Observe("C", 39077, 6500, true, 1, 6500).Position == 0,
        $"a second skip cannot reuse the resume (projected={projected})");
}
var delayed = new MediaSessionClock();
delayed.Observe("A", 90000, 1000, true, 1, 1000);
delayed.Observe("A", 0, 2000, true, 1, 2000);
Verify(delayed.Observe("B", 1900, 3900, true, 1, 3900).Position == 1900,
    "late title keeps elapsed time after an intro reset");
delayed.Observe("B", 35000, 5000, true, 1, 5000);
Verify(delayed.Observe("C", 40000, 10000, true, 1, 10000).Position == 0,
    "an older seek cannot carry over to another song");

var endClock = new MediaSessionClock();
// AQM-AL10 reported 97 ms at the start, then retained Playing well past 03:44.
endClock.Observe("A", 97, 1_000, true, 1, 1_000, 224_000);
endClock.Observe("A", 97, 1_000, true, 1, 224_800, 224_000);
endClock.Observe("A", 97, 1_000, true, 1, 225_000, 224_000);
endClock.Observe("A", 97, 1_000, true, 1, 234_999, 224_000);
Verify(!endClock.WaitingAtEnd, "normal gap before the next track");
endClock.Observe("A", 97, 1_000, true, 1, 235_000, 224_000);
Verify(endClock.WaitingAtEnd, "stale playing session after the outro");
var restarted = endClock.Observe("A", 97, 236_000, true, 1, 236_500, 224_000);
Verify(!endClock.WaitingAtEnd && restarted == (97, 236_000), "nonzero loop restart clears the warning");
endClock.Observe("A", 224_000, 460_000, true, 1, 460_000, 224_000);
endClock.Observe("A", 224_000, 470_000, true, 1, 470_000, 224_000);
Verify(endClock.WaitingAtEnd, "fresh timestamps on clamped end positions");
endClock.Observe("A", 18_000, 471_000, true, 1, 471_000, 224_000);
Verify(!endClock.WaitingAtEnd, "seek away from the end");
endClock.Observe("A", 224_000, 472_000, true, 1, 472_000, 224_000);
endClock.Observe("A", 224_000, 483_000, false, 1, 483_000, 224_000);
Verify(!endClock.WaitingAtEnd, "paused outro never warns");
endClock.Observe("A", 224_000, 483_000, true, 1, 494_000, null);
endClock.Observe("A", 224_000, 483_000, true, 1, 505_000, null);
Verify(!endClock.WaitingAtEnd, "unknown duration never warns");
endClock.Observe("A", 224_000, 483_000, true, 1, 506_000, 224_000);
Verify(!endClock.WaitingAtEnd, "late duration gets its own grace period");
endClock.Observe("A", 224_000, 483_000, true, 1, 516_000, 224_000);
Verify(endClock.WaitingAtEnd, "late duration eventually detects stalled progress");
var switched = endClock.Observe("B", 224_000, 483_000, true, 1, 517_000, 60_000);
Verify(!endClock.WaitingAtEnd && switched.Position == 0, "new track with old end sample");
endClock.Observe("B", 30_000, 518_000, true, 2, 518_000, 60_000);
endClock.Observe("B", 30_000, 518_000, true, 2, 533_000, 60_000);
endClock.Observe("B", 30_000, 518_000, true, 2, 543_000, 60_000);
Verify(endClock.WaitingAtEnd, "speed changes affect projected end, not grace period");
player.Report(380_000, "Blank", 2_500, 380_000);
VerifyIntro("ignore blank high-scoring candidate");
player.Report(390_000, "Empty", 2_500, 390_000);
Verify(engine.CurrentStatus?.Kind == LyricsStatusKind.NotFound, "only blank or disabled lines");

engine.SuppressedTrackKeys.Add(LyricsCacheStore.MakeKey("Hidden", "Artist"));
engine.Translation = new LyricsTranslationService(new SwitchingTranslator(
    () => player.Report(401_000, "Hidden", 0, 401_000)));
player.Report(400_000, "Before", 3_000, 400_000);
Verify(engine.CurrentStatus?.Kind == LyricsStatusKind.HiddenByUser &&
    engine.CurrentTranslationStatus == TranslationDisplayStatus.None, "late translation cannot overwrite the new status");
if (failures.Count != 0) throw new Exception(string.Join(", ", failures));
await SearchRecoveryTests.RunAsync();
await LyricsSafetyTests.RunAsync();
await ReadingPaletteTests.RunAsync();
Console.WriteLine("Track switch and status bar line checks passed.");

sealed class SwitchingTranslator(Action switchTrack) : ITranslator
{
    public Task<IReadOnlyList<string?>> TranslateAsync(IReadOnlyList<string> texts,
        string targetLang, CancellationToken ct = default)
    {
        switchTrack();
        return Task.FromResult<IReadOnlyList<string?>>(texts);
    }
}

sealed class TestLyrics : ILyricsProvider
{
    public string ServiceName => "Test";
    public async IAsyncEnumerable<Lyrics> GetLyricsAsync(LyricsSearchRequest request,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        await Task.CompletedTask;
        var title = request.Term.Title;
        if (title == "Instrumental") yield break;
        if (title is "Blank" or "Empty")
        {
            yield return new Lyrics([new(" ", 0), new("disabled", 1) { Enabled = false }])
                { Metadata = { ServiceName = "NetEase" } };
            if (title == "Empty") yield break;
        }
        yield return new Lyrics([new($"{title} intro", 2), new($"{title} verse", 5),
            new("", request.Duration - 5)]) { IdTags = { [Lyrics.TagTitle] = title! } };
    }
}

sealed class ManualDispatcher : IEngineDispatcher, IEngineTimer
{
    private Action? _tick;
    private bool _running;
    public void Post(Action action) => action();
    public IEngineTimer CreateTimer(TimeSpan interval, Action tick) { _tick = tick; return this; }
    public void Start() => _running = true;
    public void Stop() => _running = false;
    public void Tick() { if (_running) _tick!(); }
}

sealed class Player : INowPlayingSource
{
    public TrackInfo? CurrentTrack { get; private set; }
    public bool IsPlaying { get; private set; }
    public event Action<TrackInfo?>? TrackChanged;
    public event Action<bool>? IsPlayingChanged;
    internal MediaSessionClock Clock { get; } = new();
    internal long Now { get; private set; }
    private (long Position, long Clock) _anchor;

    internal void Report(long now, string title, long position, long timestamp, bool playing = true,
        string artist = "Artist", string album = "", int? durationSeconds = null)
    {
        Now = now;
        var previous = CurrentTrack;
        var wasPlaying = IsPlaying;
        CurrentTrack = new(title, artist, album, TimeSpan.FromSeconds(durationSeconds ?? (title == "Long" ? 180 : 60)),
            "com.netease.cloudmusic");
        IsPlaying = playing;
        _anchor = Clock.Observe(title, position, timestamp, playing, 1, now,
            (long?)CurrentTrack.Duration?.TotalMilliseconds, artist, album);
        if (CurrentTrack != previous) TrackChanged?.Invoke(CurrentTrack);
        if (playing != wasPlaying) IsPlayingChanged?.Invoke(playing);
    }

    public TimeSpan? GetEstimatedPosition() => _anchor.Position < 0 ? null :
        TimeSpan.FromMilliseconds(_anchor.Position + (IsPlaying ? Now - _anchor.Clock : 0));
    public PlaybackControls GetControls() => PlaybackControls.None;
    public Task<bool> TogglePlayPauseAsync() => throw new NotSupportedException();
    public Task<bool> SkipNextAsync() => throw new NotSupportedException();
    public Task<bool> SkipPreviousAsync() => throw new NotSupportedException();
    public Task<bool> SeekAsync(TimeSpan position) => throw new NotSupportedException();
}
