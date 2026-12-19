using Musebase.Core.Palette;

namespace Musebase.Android.Services;

// Accessed on the activity thread. Only the small pixel snapshot crosses to the worker.
internal sealed class ReadingPalettePreview
{
    internal const string Mode = "dynamic-v24";
    internal static bool IsSelected(string? mode) => string.Equals(mode, Mode, StringComparison.OrdinalIgnoreCase);

    private readonly Func<int[], CancellationToken, Task<CoverReadingPalette>> _extract;
    private int[] _pixels = [];
    private CoverReadingPalette? _cached;
    private CancellationTokenSource? _pending;

    public ReadingPalettePreview() : this((pixels, ct) => Task.Run(
        () => CoverPaletteExtractor.ExtractFromArgb32(pixels, cancellationToken: ct), ct)) { }

    internal ReadingPalettePreview(Func<int[], CancellationToken, Task<CoverReadingPalette>> extract) =>
        _extract = extract;

    public void SetPixels(int[] pixels)
    {
        Cancel();
        _pixels = pixels;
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
        if (_pixels.Length == 0)
            return new(CoverPaletteExtractor.DefaultBackground, CoverPaletteExtractor.DefaultSubdued);
        if (_cached.HasValue) return _cached;
        if (_pending != null) return null;
        using var request = new CancellationTokenSource();
        _pending = request;
        try
        {
            var result = await _extract(_pixels, request.Token);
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
