using Android.App;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Runtime;
using Android.Widget;
using System.Diagnostics.CodeAnalysis;
using Musebase.Android.Services;
using Musebase.Android.UI;
using Musebase.Core.Palette;
using Stopwatch = System.Diagnostics.Stopwatch;
using System.Text;

namespace Lyrx.DeviceChecks;

// Keep the benchmark visible on devices that suspend background tests.
[Activity(Name = "app.lyrx.palettetest.Progress", Exported = false)]
public sealed class ProgressActivity : Activity
{
    protected override void OnCreate(Bundle? state)
    {
        base.OnCreate(state);
        var label = new TextView(this)
        {
            Text = "Lyrx · 正在本机验证封面取色",
            Gravity = Android.Views.GravityFlags.Center,
            KeepScreenOn = true,
            TextSize = 18
        };
        SetContentView(label);
    }
}

// Self-targeting instrumentation. Does not start the player or read external storage.
[Instrumentation(Name = "app.lyrx.palettetest.Checks", TargetPackage = "app.lyrx.palettetest", FunctionalTest = true)]
public sealed class PaletteChecks : Instrumentation
{
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors, typeof(PaletteChecks))]
    public PaletteChecks() { }

    public PaletteChecks(IntPtr handle, JniHandleOwnership transfer) : base(handle, transfer) { }

    public override void OnCreate(Bundle? arguments)
    {
        base.OnCreate(arguments);
        Start();
    }

    private static void CheckSampler()
    {
        // Every output pixel contains two opaque red and two transparent pixels.
        using var stripes = Bitmap.CreateBitmap(256, 1, Bitmap.Config.Argb8888!);
        var input = Enumerable.Range(0, 256).Select(i => i % 4 < 2 ? Color.Red.ToArgb() : 0).ToArray();
        stripes.SetPixels(input, 0, 256, 0, 0, 256, 1);
        var row = LyricsPalette.SampleReadingPixels(stripes, default);
        if (row.Length != 64 || row.Any(p => p != unchecked((int)0x80ff0000)))
            throw new InvalidDataException("Transparent stripes");

        using var tall = Bitmap.CreateBitmap(1, 2049, Bitmap.Config.Argb8888!);
        tall.EraseColor(Color.Blue);
        var column = LyricsPalette.SampleReadingPixels(tall, default);
        if (column.Length != 64 || column.Any(p => p != Color.Blue.ToArgb()))
            throw new InvalidDataException("Oversized portrait cover");
    }

    public override void OnStart()
    {
        using var result = new Bundle();
        try
        {
            using var intent = new Intent(TargetContext!, typeof(ProgressActivity));
            intent.AddFlags(ActivityFlags.NewTask);
            using var activity = StartActivitySync(intent);
            CheckSampler();
            var assets = TargetContext!.Assets!;
            var files = assets.List("checks")!.Order(StringComparer.Ordinal).ToArray();
            if (files.Count(f => f.EndsWith(".png", StringComparison.Ordinal)) != 13)
                throw new InvalidDataException("Missing synthetic covers");
            var report = new StringBuilder("id,background,subdued,legacy,ms\n");
            var preview = new ReadingPalettePreview();
            var neutral = preview.ResolveAsync().GetAwaiter().GetResult();
            if (neutral?.Background.ToHex() != "#1C1C1E" || neutral?.Subdued.ToHex() != "#A4A4A5")
                throw new InvalidDataException("Missing cover did not use the neutral palette");
            int completed = 0;
            foreach (var file in files)
            {
                using var stream = assets.Open("checks/" + file);
                using var cover = BitmapFactory.DecodeStream(stream) ?? throw new InvalidDataException(file);
                var pixels = LyricsPalette.SamplePixels(cover);
                if (pixels.Length is 0 or > 4096) throw new InvalidDataException(file);
                var legacy = LyricsPalette.FromPixels(pixels);
                preview.SetArtwork(ct => LyricsPalette.SampleReadingPixels(cover, ct));
                var start = Stopwatch.GetTimestamp();
                var palette = preview.ResolveAsync().WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult()
                    ?? throw new InvalidDataException(file);
                var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                var wc = CoverPaletteExtractor.WhiteContrast(palette.Background);
                var sc = CoverPaletteExtractor.PairContrast(palette.Subdued, palette.Background);
                if (wc < 4.5 || sc < (wc >= 5.5 ? 4.5 : 3.8)) throw new InvalidDataException("Contrast " + file);
                if (file.StartsWith('T') && file[..3] is "T01" or "T02" or "T03" or "T09" or "T11" or "T12"
                    && palette != neutral) throw new InvalidDataException("Neutral " + file);
                if (LyricsPalette.FromCover(cover) != legacy) throw new InvalidDataException("Share palette " + file);
                report.AppendLine(FormattableString.Invariant($"{System.IO.Path.GetFileNameWithoutExtension(file)},{palette.Background.ToHex()},{palette.Subdued.ToHex()},#{legacy.Background.ToArgb() & 0xffffff:X6},{elapsed:F2}"));
                if (++completed % 25 == 0)
                {
                    using var status = new Bundle();
                    status.PutString("stream", $"Checked {completed}/{files.Length}\n");
                    SendStatus(Result.FirstUser, status);
                }
            }
            result.PutString("stream", "\n" + report + "PASS " + files.Length + " covers, missing cover and sampler checks\n");
            Finish(Result.Ok, result);
        }
        catch (Exception ex)
        {
            result.PutString("stream", ex.ToString());
            Finish(Result.Canceled, result);
        }
    }
}
