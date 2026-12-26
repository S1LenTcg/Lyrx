namespace Musebase.Core.Palette;

public static class CoverPixelSampler
{
    // Both platforms supply straight-alpha ARGB pixels in row-major order.
    public static int[] Sample(int[] input, int w, int h, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (w <= 0 || h <= 0 || (long)w * h != input.Length)
            throw new ArgumentException("Pixel count must match the cover dimensions.", nameof(input));
        if (Math.Max(w, h) <= 64) return input;
        var scale = 64d / Math.Max(w, h);
        int tw = Math.Max(1, (int)Math.Round(w * scale));
        int th = Math.Max(1, (int)Math.Round(h * scale));
        int area = input.Length;
        var output = new int[tw * th];
        // Integer grid: each input pixel spans tw x th units, each output spans w x h.
        for (int y = 0; y < th; y++)
        {
            ct.ThrowIfCancellationRequested();
            int top = y * h, bottom = top + h;
            for (int x = 0; x < tw; x++)
            {
                int left = x * w, right = left + w;
                long a = 0, r = 0, g = 0, b = 0;
                for (int sy = top / th; sy * th < bottom; sy++)
                {
                    int dy = Math.Min(bottom, (sy + 1) * th) - Math.Max(top, sy * th);
                    for (int sx = left / tw; sx * tw < right; sx++)
                    {
                        int dx = Math.Min(right, (sx + 1) * tw) - Math.Max(left, sx * tw);
                        int pixel = input[sy * w + sx];
                        long weight = (long)dx * dy * (pixel >>> 24);
                        a += weight;
                        r += weight * ((pixel >> 16) & 255);
                        g += weight * ((pixel >> 8) & 255);
                        b += weight * (pixel & 255);
                    }
                }
                if (a == 0) continue;
                output[y * tw + x] = (int)((a + area / 2) / area) << 24
                    | (int)((r + a / 2) / a) << 16 | (int)((g + a / 2) / a) << 8 | (int)((b + a / 2) / a);
            }
        }
        return output;
    }
}
