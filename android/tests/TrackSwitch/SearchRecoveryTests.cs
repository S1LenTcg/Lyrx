using Musebase.Core;
using Musebase.Core.Search;

internal static class SearchRecoveryTests
{
    internal static async Task RunAsync()
    {
        var request = LyricsSearchRequest.ByInfo("Song", "Artist");
        async Task Check(FakeProvider provider, int calls, int results, bool otherSource = false)
        {
            var search = otherSource ? new LyricsSearchService(provider, new TestLyrics())
                : new LyricsSearchService(provider);
            var found = await search.SearchAllAsync(request);
            if (found.Count != results || provider.Calls != calls)
                throw new Exception($"{provider.Failure}: {provider.Calls} calls, {found.Count} results");
        }

        await Task.WhenAll(
            Check(new("offline"), 2, 1),
            Check(new("fetch timeout"), 2, 1),
            Check(new("always offline"), 2, 0),
            Check(new("not found"), 1, 0),
            Check(new("rate limited"), 1, 0),
            Check(new("offline"), 1, 1, otherSource: true));

        using var cts = new CancellationTokenSource();
        var interrupted = new FakeProvider("offline");
        var pending = new LyricsSearchService(interrupted).SearchAllAsync(request, cts.Token);
        cts.Cancel();
        try { await pending; }
        catch (OperationCanceledException) { }
        if (interrupted.Calls != 1 || !pending.IsCanceled)
            throw new Exception("Track change did not cancel the pending retry");
        Console.WriteLine("PASS: network recovery, timeout, retry limit, empty response, rate limit, other source and cancellation");
    }

    private sealed class FakeProvider(string failure) : LyricsProviderBase<int>
    {
        internal string Failure => failure;
        internal int Calls { get; private set; }
        public override string ServiceName => "OfflineTest";

        protected override Task<IReadOnlyList<int>> SearchAsync(LyricsSearchRequest request, CancellationToken ct)
        {
            Calls++;
            if (failure == "always offline" || (failure == "offline" && Calls == 1))
                throw new HttpRequestException("Disconnected");
            if (failure == "rate limited")
                throw new HttpRequestException("Rate limited", null, System.Net.HttpStatusCode.TooManyRequests);
            return Task.FromResult<IReadOnlyList<int>>(failure == "not found" ? [] : [1]);
        }

        protected override Task<Lyrics?> FetchAsync(int token, CancellationToken ct) =>
            failure == "fetch timeout" && Calls == 1
                ? Task.FromException<Lyrics?>(new TaskCanceledException("Timeout"))
                : Task.FromResult<Lyrics?>(new Lyrics([new("Song", 0)]));
    }
}
