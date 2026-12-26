using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Media.Imaging;
using Musebase.Core.Palette;
using Musebase.Android.Services;
using Musebase.Windows;
using static Musebase.Core.Palette.CoverPaletteExtractor;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        CheckFixtures();
        CheckVividBackgrounds();
        CheckAreaSampling();
        if (args.Length == 0) return;
        if (args.Length != 2) throw new ArgumentException("Expected <manifest directory> <output.json>");

        var manifest = JsonNode.Parse(File.ReadAllBytes(Path.Combine(args[0], "manifest.json")))!;
        var samples = manifest["samples"]!.AsArray();
        if (samples.Count == 0 || samples.Count != (int)manifest["total_samples"]!)
            throw new InvalidDataException("Incomplete sample manifest");
        var rows = new List<object>();
        var timings = new List<double>();
        var ids = new HashSet<string>();
        var minWhite = double.MaxValue;
        var minSubdued = double.MaxValue;
        var android = new ReadingPalettePreview();
        foreach (var item in samples)
        {
            var id = (string)item!["id"]!;
            var bytes = File.ReadAllBytes(Path.Combine(args[0], (string)item["cover_file"]!));
            var hash = Convert.ToHexString(SHA256.HashData(bytes));
            if (!ids.Add(id) || !hash.Equals((string)item["cover_sha256"]!, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Duplicate id or wrong cover for {id}");

            // Preserve the full-resolution reference independently of the Windows decode cap.
            var full = Check(id, SampleOriginal(bytes));
            var bitmap = ClassicLyricsPalette.DecodeCover(bytes);
            var pixels = ClassicLyricsPalette.SampleReadingPixels(bitmap);
            var start = Stopwatch.GetTimestamp();
            var live = ExtractFromArgb32(pixels);
            var ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            timings.Add(ms);
            if (live != Check(id, pixels)) throw new InvalidOperationException($"Unstable thumbnail {id}");
            // Isolate app logic from platform-specific bitmap decoding.
            android.SetPixels(pixels);
            if (android.ResolveAsync().WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult() != live)
                throw new InvalidOperationException($"Android preview differs for {id}");
            if (Math.Max(bitmap.PixelWidth, bitmap.PixelHeight) < 1024 && live != full)
                throw new InvalidOperationException($"Unexpected decode mismatch for {id}");
            var wc = WhiteContrast(live.Background);
            var sc = PairContrast(live.Subdued, live.Background);
            minWhite = Math.Min(minWhite, wc);
            minSubdued = Math.Min(minSubdued, sc);
            rows.Add(new { id, full = full.Background.ToHex(), fullSubdued = full.Subdued.ToHex(),
                live = live.Background.ToHex(), liveSubdued = live.Subdued.ToHex(), ms, wc, sc });
        }
        timings.Sort();
        var stats = new { count = rows.Count, androidSamePixelsPassed = rows.Count, medianMs = timings[(rows.Count - 1) / 2],
            p90Ms = timings[(int)Math.Ceiling(rows.Count * .9) - 1], maxMs = timings[^1], minWhite, minSubdued };
        Console.WriteLine(JsonSerializer.Serialize(stats));
        using var report = File.Open(args[1], FileMode.CreateNew, FileAccess.Write);
        JsonSerializer.Serialize(report, new { stats, rows }, new JsonSerializerOptions { WriteIndented = true });
    }

    static int[] SampleOriginal(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.StreamSource = stream;
        bmp.EndInit();
        bmp.Freeze();
        return ClassicLyricsPalette.SampleReadingPixels(bmp);
    }

    static CoverReadingPalette Check(string id, int[] pixels)
    {
        var p = ExtractFromArgb32(pixels);
        if (p != ExtractFromArgb32(pixels) || p != ExtractFromBgra32(MemoryMarshal.AsBytes(pixels.AsSpan())))
            throw new InvalidOperationException($"Unstable or mismatched pixel formats for {id}");
        var wc = WhiteContrast(p.Background);
        var sc = PairContrast(p.Subdued, p.Background);
        if (wc < 5.5 || sc < 4.5)
            throw new InvalidOperationException($"Low contrast {id}: {wc:F3}, {sc:F3}");
        return p;
    }

    static void CheckVividBackgrounds()
    {
        RgbColor[] colors = [new(255, 0, 0), new(255, 180, 0), new(0, 255, 0),
            new(0, 255, 255), new(0, 0, 255), new(255, 0, 180)];
        foreach (var color in colors)
        {
            var palette = Check(color.ToHex(), [unchecked((int)0xff000000) | color.R << 16 | color.G << 8 | color.B]);
            var bg = palette.Background;
            var (hue, sat, _) = ToHsl(bg.R, bg.G, bg.B);
            var originalHue = ToHsl(color.R, color.G, color.B).Hue;
            var delta = Math.Abs(hue - originalHue);
            if (Math.Min(delta, 360 - delta) > 2 || sat is < 0.72 or > 0.90
                || RelativeLuminance(bg) > 0.13 || palette.Subdued != BuildSubdued(bg))
                throw new InvalidOperationException($"Unexpected reading palette for {color.ToHex()}: {bg.ToHex()}");
        }
        Console.WriteLine("PASS: 6 vivid cover checks");
    }

    static void CheckAreaSampling()
    {
        // Two opaque red pixels and two transparent pixels per output cell.
        var stripes = Enumerable.Range(0, 256)
            .Select(i => i % 4 < 2 ? unchecked((int)0xffff0000) : 0).ToArray();
        var bitmap = BitmapSource.Create(256, 1, 96, 96, System.Windows.Media.PixelFormats.Bgra32,
            null, stripes, 256 * 4);
        var samples = ClassicLyricsPalette.SampleReadingPixels(bitmap);
        if (samples.Length != 64 || samples.Any(p => p != unchecked((int)0x80ff0000)))
            throw new InvalidOperationException("Transparent stripes lost their area or color");
        Console.WriteLine("PASS: alpha-weighted area sampling");
    }

    static void CheckFixtures()
    {
        var neutral = Check("missing", []);
        if (neutral.Background.ToHex() != "#1C1C1E" || neutral.Subdued.ToHex() != "#A4A4A5")
            throw new InvalidOperationException("Missing cover fallback changed");
        var path = Path.Combine(AppContext.BaseDirectory, "synthetic");
        for (int n = 1; n <= 13; n++)
        {
            var file = Directory.GetFiles(path, $"T{n:D2}_*.png").Single();
            var p = Check(Path.GetFileName(file), ClassicLyricsPalette.SampleReadingPixels(
                ClassicLyricsPalette.DecodeCover(File.ReadAllBytes(file))));
            var c = p.Background;
            bool ok = n switch
            {
                1 or 2 or 3 or 9 or 11 or 12 => p == neutral,
                4 => c.G > c.R && c.G > c.B,
                7 => c.R > c.B,
                10 => p == ExtractFromBgra32([222, 154, 78, 255]),
                _ => c.B > c.R
            };
            if (!ok) throw new InvalidOperationException($"Unexpected color {c.ToHex()} for {file}");
        }
        Console.WriteLine("PASS: 14 synthetic cover checks");
    }
}
