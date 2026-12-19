using Musebase.Core.Palette;

namespace Musebase.Android.Services;

// Request ownership stays on the activity thread. Sample the captured artwork on demand.
internal sealed class ReadingPalettePreview
{
    internal const string Mode = "dynamic-v24";
    internal static bool IsSelected(string? mode) => string.Equals(mode, Mode, StringComparison.OrdinalIgnoreCase);

    internal delegate Task<CoverReadingPalette> Extract(Func<CancellationToken, int[]> sample, CancellationToken ct);
    private readonly Extract _extract;
    private Func<CancellationToken, int[]>? _sample;
    private CoverReadingPalette? _cached;
    private CancellationTokenSource? _pending;

    public ReadingPalettePreview() : this((sample, ct) => Task.Run(
        () => CoverPaletteExtractor.ExtractFromArgb32(sample(ct), cancellationToken: ct), ct)) { }

    internal ReadingPalettePreview(Extract extract) =>
        _extract = extract;

    public void SetPixels(int[] pixels) => SetArtwork(pixels.Length == 0 ? null : _ => pixels);

    public void SetArtwork(Func<CancellationToken, int[]>? sample)
    {
        Cancel();
        _sample = sample;
        _cached = null;
    }

    public void Cancel()
    {
        var old = _pending;
        _pending = null;
        old?.Cancel();
    }

    // A null result means another request now owns the UI update.
    public async Task<CoverReadingPalette?> ResolveAsync()
    {
        if (_sample is not { } sample)
            return new(CoverPaletteExtractor.DefaultBackground, CoverPaletteExtractor.DefaultSubdued);
        if (_cached.HasValue) return _cached;
        if (_pending != null) return null;
        using var request = new CancellationTokenSource();
        _pending = request;
        try
        {
            var result = await _extract(sample, request.Token);
            if (request != _pending) return null;
            return _cached = result;
        }
        // A superseded worker may also fault after cancellation. Neither result may repaint.
        catch (Exception) when (request.IsCancellationRequested) { return null; }
        finally
        {
            if (_pending == request) _pending = null;
        }
    }
}
