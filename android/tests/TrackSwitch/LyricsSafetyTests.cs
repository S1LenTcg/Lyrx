using System.Runtime.CompilerServices;
using Microsoft.Data.Sqlite;
using Musebase.Core;
using Musebase.Core.Search;
using Musebase.Engine;

internal static class LyricsSafetyTests
{
    private static void Check(bool ok, string scenario)
    {
        if (!ok) throw new InvalidOperationException(scenario);
        Console.WriteLine($"PASS: {scenario}");
    }

    public static async Task RunAsync()
    {
        var path = Path.Combine(Path.GetTempPath(), $"lyrx-safety-{Guid.NewGuid():N}.db");
        try
        {
            // Same schema and key format as the release before versioned cache entries.
            using (var original = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
            {
                original.Open();
                using var cmd = original.CreateCommand();
                cmd.CommandText = """
                    CREATE TABLE lyrics_cache (key TEXT PRIMARY KEY, lrc TEXT NOT NULL, service TEXT,
                        is_manual INTEGER NOT NULL, checked_sources TEXT, updated_at TEXT);
                    INSERT INTO lyrics_cache VALUES('legacy|artist', '[00:01.00]older edit', '用户编辑', 1, NULL, datetime('now'));
                    """;
                cmd.ExecuteNonQuery();
            }
            using var cache = new LyricsCacheStore(path);
            var player = new Player();
            var dispatcher = new ManualDispatcher();
            var provider = new Provider();
            using var engine = new LyricsCoordinator(player, dispatcher, new LyricsSearchService(provider)) { Cache = cache };
            engine.Start();
            void Play(string title, string album = "", int duration = 60) =>
                player.Report(player.Now + 1000, title, 3000, player.Now + 1000, album: album, durationSeconds: duration);
            string? Current() => engine.LyricsFor(player.CurrentTrack)?.Lines[0].Content;
            string? Cached(string title) => cache.Get(title, "Artist")?.Lines[0].Content;

            Play("Legacy");
            Check(Current() == "older edit" && provider.Calls == 0, "pre-upgrade edits survive migration");
            engine.ReloadCurrentTrackLyrics();
            Check(Current() == "older edit" && Cached("Legacy") == "older edit" &&
                engine.CurrentStatus?.Kind == LyricsStatusKind.Edited, "empty refresh preserves edits and status");

            Play("One");
            var target = player.CurrentTrack!;
            var selected = new Lyrics([new("hand picked", 1)]);
            Check(await engine.UseLyricsAsync(target, selected), "manual selection for the active track");
            engine.ReloadCurrentTrackLyrics();
            Check(Current() == "hand picked" && Cached("One") == "hand picked", "empty refresh preserves manual choice");
            Play("Two");
            engine.SaveEditedLyrics(player.CurrentTrack!, new Lyrics([new("second edit", 1)]));
            Check(!await engine.UseLyricsAsync(target, selected) && Current() == "second edit" && Cached("Two") == "second edit",
                "stale manual result cannot change the next track or its cache");

            var enabled = new Provider { Text = "enabled" };
            engine.SetSearchService(new LyricsSearchService(enabled));
            var before = provider.Calls;
            var results = await engine.SearchCandidatesAsync(LyricsSearchRequest.ByInfo("Two", "Artist"), default);
            Check(results.Single().Lines[0].Content == "enabled" && before == provider.Calls && enabled.Calls == 1,
                "manual search uses only currently enabled providers");
            Play("One");
            engine.ReloadCurrentTrackLyrics();
            Check(Current() == "enabled" && Cached("One") == "enabled", "successful refresh replaces previous lyrics");

            Play("Versions", "Studio");
            var studio = player.CurrentTrack!;
            engine.SaveEditedLyrics(studio, new Lyrics([new("studio edit", 1)]));
            before = enabled.Calls;
            Play("Versions", "Studio", 62);
            Check(enabled.Calls == before && Current() == "studio edit", "duration rounding keeps the same version");
            Play("Versions", "Live");
            Check(Current() == "enabled" && !await engine.UseLyricsAsync(studio, selected), "different album rejects studio selection");
            engine.SaveEditedLyrics(player.CurrentTrack!, new Lyrics([new("live edit", 1)]));
            Play("Versions", "Live", 180);
            Check(Current() == "enabled", "large duration change selects a separate version");
            Play("Versions", "Studio");
            Check(Current() == "studio edit", "studio cache remains accessible");
            Play("Versions", "Live");
            Check(Current() == "live edit", "live cache remains accessible");
            Play("Two");
            Play("Versions", duration: 0);
            Check(Current() == "enabled", "ambiguous metadata never guesses an edited recording");
            Check(!engine.SaveEditedLyrics(player.CurrentTrack!, new Lyrics([new("uncertain", 1)])),
                "ambiguous edit reports failure instead of overwriting another version");
            Play("Versions", "Studio");
            Check(Current() == "studio edit", "late metadata resolves an ambiguous cache hit");
            Play("Later", duration: 0);
            before = enabled.Calls;
            Play("Later", "First", 60);
            Check(enabled.Calls == before, "late album and duration do not repeat the lookup");
            Play("Different");
            enabled.Text = "other recording";
            Play("Later", "Second", 150);
            Check(Current() == "other recording", "late metadata separates subsequent recordings");

            Play("Delayed");
            var pendingTarget = player.CurrentTrack!;
            enabled.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
            engine.ReloadCurrentTrackLyrics();
            Check(Current() == "other recording" && Cached("Delayed") == "other recording", "in-flight refresh keeps old lyrics");
            Play("Two");
            enabled.Gate.SetResult();
            await enabled.Finished.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Check(Current() == "second edit" && Cached("Delayed") == "other recording" &&
                !await engine.UseLyricsAsync(pendingTarget, selected), "cancelled refresh does not remove or misapply lyrics");

            var slow = new Provider { Gate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
            engine.TargetLanguage = "ZH";
            engine.SetSearchService(new LyricsSearchService(slow));
            cache.Set("Cached intro", "Artist", new Lyrics([new("cached original", 1)]));
            Play("Cached intro");
            // Advance to a real position after the repeated 3000 ms handover sample.
            player.Report(player.Now + 2000, "Cached intro", 2100, player.Now + 2000);
            dispatcher.Tick();
            Check(slow.Calls == 1 && Current() == "cached original", "bilingual lookup keeps the cached recording");
            Check(engine.CurrentState.LineContent == "cached original",
                "cached original is visible while waiting for a bilingual result");
            Play("Two");
            slow.Gate.SetResult();
            await slow.Finished.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Check(Current() == "second edit", "cancelled bilingual recheck never replaces the new track");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }

    private sealed class Provider : ILyricsProvider
    {
        public string ServiceName => "EnabledTest";
        public int Calls;
        public string? Text;
        public TaskCompletionSource? Gate;
        public TaskCompletionSource Finished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async IAsyncEnumerable<Lyrics> GetLyricsAsync(LyricsSearchRequest request,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            Calls++;
            if (Gate is not null)
            {
                await Gate.Task;
                Finished.TrySetResult();
                ct.ThrowIfCancellationRequested();
            }
            if (Text is not null)
                yield return new Lyrics([new(Text, 1)]) { IdTags = { [Lyrics.TagTitle] = request.Term.Title! } };
        }
    }
}
