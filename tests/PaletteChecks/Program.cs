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
            var pixels = ClassicLyricsPalette.SamplePixels(bitmap);
            var start = Stopwatch.GetTimestamp();
            var live = ExtractFromBgra32(pixels);
            var ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            timings.Add(ms);
            if (live != Check(id, pixels)) throw new InvalidOperationException($"Unstable thumbnail {id}");
            // Isolate app logic from platform-specific bitmap decoding.
            android.SetPixels(MemoryMarshal.Cast<byte, int>(pixels).ToArray());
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

    static byte[] SampleOriginal(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.StreamSource = stream;
        bmp.EndInit();
        bmp.Freeze();
        return ClassicLyricsPalette.SamplePixels(bmp);
    }

    static CoverReadingPalette Check(string id, byte[] pixels)
    {
        var p = ExtractFromBgra32(pixels);
        if (p != ExtractFromBgra32(pixels) || p != ExtractFromArgb32(MemoryMarshal.Cast<byte, int>(pixels)))
            throw new InvalidOperationException($"Unstable or mismatched pixel formats for {id}");
        var wc = WhiteContrast(p.Background);
        var sc = PairContrast(p.Subdued, p.Background);
        if (wc < 4.5 || sc < (wc >= 5.5 ? 4.5 : 3.8))
            throw new InvalidOperationException($"Low contrast {id}: {wc:F3}, {sc:F3}");
        return p;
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
            var p = Check(Path.GetFileName(file), ClassicLyricsPalette.SamplePixels(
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
