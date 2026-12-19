using Musebase.Android.Services;
using Musebase.Core.Palette;

internal static class ReadingPaletteTests
{
    public static async Task RunAsync()
    {
        static void Require(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException(name);
        }
        Require(!ReadingPalettePreview.IsSelected(null) && !ReadingPalettePreview.IsSelected("dynamic")
            && !ReadingPalettePreview.IsSelected("midnight") && ReadingPalettePreview.IsSelected("dynamic-v24"),
            "Existing modes must not activate the preview");

        var real = new ReadingPalettePreview();
        var fallback = await real.ResolveAsync();
        Require(fallback?.Background.ToHex() == "#1C1C1E" && fallback?.Subdued.ToHex() == "#A4A4A5", "Missing cover");
        int[] pixels = [unchecked((int)0xFF086653), unchecked((int)0xFF086653), 0x00FF0000];
        real.SetPixels(pixels);
        var actual = await real.ResolveAsync();
        var expected = CoverPaletteExtractor.ExtractFromBgra32([83,102,8,255,83,102,8,255,0,0,255,0]);
        Require(actual == expected && actual != fallback, "Android worker differs from the Windows pixel path");
        real.SetPixels([]);
        Require(await real.ResolveAsync() == fallback, "Stale palette after clearing artwork");
        int samples = 0;
        real.SetArtwork(ct =>
        {
            ct.ThrowIfCancellationRequested();
            Interlocked.Increment(ref samples);
            return pixels;
        });
        Require(samples == 0, "Inactive preview sampled artwork");
        Require(await real.ResolveAsync() == expected && await real.ResolveAsync() == expected && samples == 1,
            "Preview must sample once and cache the palette");
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        real.SetArtwork(ct =>
        {
            started.SetResult();
            if (!ct.WaitHandle.WaitOne(TimeSpan.FromSeconds(5))) throw new TimeoutException();
            ct.ThrowIfCancellationRequested();
            return pixels;
        });
        var sampling = real.ResolveAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        real.SetArtwork(null);
        Require(await sampling == null && await real.ResolveAsync() == fallback, "Stale artwork during sampling");

        var jobs = new List<(TaskCompletionSource<CoverReadingPalette> Source, CancellationToken Token)>();
        var preview = new ReadingPalettePreview((_, token) =>
        {
            var source = new TaskCompletionSource<CoverReadingPalette>(TaskCreationOptions.RunContinuationsAsynchronously);
            jobs.Add((source, token));
            return source.Task;
        });
        preview.SetPixels([1]);
        var old = preview.ResolveAsync();
        Require(await preview.ResolveAsync() == null && jobs.Count == 1, "Duplicate work for the same cover");
        preview.SetPixels([2]);
        var next = preview.ResolveAsync();
        Require(jobs[0].Token.IsCancellationRequested, "Track switch did not cancel previous cover");
        jobs[1].Source.SetResult(expected);
        Require(await next == expected, "Latest result missing");
        jobs[0].Source.SetResult(fallback!.Value);
        Require(await old == null && await preview.ResolveAsync() == expected && jobs.Count == 2,
            "Late result overwrote current cover or invalidated the cache");

        preview.SetPixels([3]);
        var interrupted = preview.ResolveAsync();
        preview.Cancel();
        jobs[2].Source.SetCanceled(jobs[2].Token);
        Require(await interrupted == null, "Cancelled result escaped after changing mode");
        var retry = preview.ResolveAsync();
        jobs[3].Source.SetResult(expected);
        Require(await retry == expected, "Re-enabling preview did not recover");
        preview.SetPixels([4]);
        var superseded = preview.ResolveAsync();
        preview.SetPixels([5]);
        var current = preview.ResolveAsync();
        jobs[4].Source.SetException(new InvalidOperationException("Simulated late failure"));
        Require(await superseded == null && await preview.ResolveAsync() == null && jobs.Count == 6,
            "Late failure affected the replacement request");
        jobs[5].Source.SetResult(expected);
        Require(await current == expected, "Lost the current request after a late failure");
        Console.WriteLine("PASS: opt-in palette, cross-format parity, fallback, cancellation, stale results and cache");

        // Model a burst of artwork deliveries where decoding finishes in reverse order.
        var gates = Enumerable.Range(0, 20).Select(_ =>
            new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();
        int issued = 0;
        var burst = new ReadingPalettePreview(async (sample, token) =>
        {
            var gate = gates[issued++];
            await gate.Task;
            // Even a decoder ignoring cancellation must not be able to repaint the UI.
            return CoverPaletteExtractor.ExtractFromArgb32(sample(token));
        });
        var requests = new List<Task<CoverReadingPalette?>>();
        int[] latestPixels = [];
        for (int i = 0; i < gates.Length; i++)
        {
            var color = unchecked((int)0xFF174891) + i * 0x00090000;
            latestPixels = [color, color, 0];
            burst.SetPixels(latestPixels);
            requests.Add(burst.ResolveAsync());
        }
        var newest = CoverPaletteExtractor.ExtractFromArgb32(latestPixels);
        for (int i = gates.Length - 1; i >= 0; i--)
        {
            gates[i].SetResult();
            var result = await requests[i].WaitAsync(TimeSpan.FromSeconds(5));
            Require(i == gates.Length - 1 ? result == newest : result is null, "Out-of-order artwork result");
        }
        Require(await burst.ResolveAsync() == newest && issued == gates.Length, "Latest artwork cache lost");
        Console.WriteLine("PASS: 20 distinct synthetic covers completed in reverse order");
    }
}
