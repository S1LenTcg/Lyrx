namespace Musebase.Android.Services;

internal enum FloatingMode { Free, Smart, StatusBar }

internal static class SmartAccess
{
    internal static bool ContainsService(string? list, string package, string service)
    {
        if (string.IsNullOrEmpty(list)) return false;
        var full = $"{package}/{service}";
        var shortName = service.StartsWith(package + ".", StringComparison.Ordinal)
            ? $"{package}/{service[package.Length..]}" : null;
        return list.Split(':').Any(id => id == full || id == shortName);
    }
}

public sealed record FloatingLyricsStyle : LyricsAppearance
{
    public FloatingLyricsStyle() => Weight = 600;

    // Retain the old JSON field, including preset names for the original sizes.
    public string TextSize
    {
        get => FontSp switch { 14 => "compact", 16 => "normal", 19 => "large", _ => FontSp.ToString() };
        set => FontSp = value switch
        {
            "compact" => 14, "large" => 19,
            _ => int.TryParse(value, out var sp) ? sp : 16,
        };
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public override int FontSp { get; set; } = 16;
    public bool? ShowTranslation { get; set; }

    internal (float Original, float Translation) FontSizes => (FontSp, MathF.Round(FontSp * .8f));
}

public sealed partial class AndroidAppSettings
{
    public bool DesktopLyricsEnabled { get; set; }
    public bool DesktopLyricsPositionLocked { get; set; }
    public float DesktopLyricsVerticalPosition { get; set; } = 0.75f;
    public bool DesktopLyricsAutoAnchor { get; set; }
    public bool StatusBarLyrics { get; set; }
    public StatusBarLyricsOptions StatusBarStyle { get; set; } = new();

    // Keep the original JSON keys for free mode. Before profiles, both modes used these.
    internal FloatingLyricsStyle FreeStyle { get; } = new();
    public bool DesktopLyricsCapsule { get => FreeStyle.Capsule; set => FreeStyle.Capsule = value; }
    public string DesktopLyricsTextSize { get => FreeStyle.TextSize; set => FreeStyle.TextSize = value; }
    public int DesktopLyricsWeight { get => FreeStyle.Weight; set => FreeStyle.Weight = value; }
    public int DesktopLyricsOpacity { get => FreeStyle.Opacity; set => FreeStyle.Opacity = value; }
    public bool DesktopLyricsKaraoke { get => FreeStyle.Karaoke; set => FreeStyle.Karaoke = value; }
    public string? DesktopLyricsHighlightMode { get => FreeStyle.HighlightMode; set => FreeStyle.HighlightMode = value; }
    public int DesktopLyricsUnsungBrightness { get => FreeStyle.UnsungBrightness; set => FreeStyle.UnsungBrightness = value; }
    public int DesktopLyricsHighlightRgb { get => FreeStyle.HighlightRgb; set => FreeStyle.HighlightRgb = value; }
    public bool? DesktopLyricsShowTranslation { get => FreeStyle.ShowTranslation; set => FreeStyle.ShowTranslation = value; }
    public bool DesktopLyricsHideInLandscape { get => FreeStyle.HideInLandscape; set => FreeStyle.HideInLandscape = value; }
    public FloatingLyricsStyle? SmartLyricsStyle { get; set; }
    public bool SmartStatusBarFallback { get; set; } = true;

    internal StatusBarLyricsOptions? SmartFallbackFor(bool atScreenTop, bool landscape) =>
        SmartStatusBarFallback && atScreenTop && !(landscape && StatusBarStyle.HideInLandscape)
            ? StatusBarStyle : null;

    internal FloatingLyricsStyle SmartStyle => SmartLyricsStyle ??= FreeStyle with { };
    internal FloatingLyricsStyle DesktopStyle => Mode == FloatingMode.Smart ? SmartStyle : FreeStyle;
    internal FloatingMode Mode
    {
        get => StatusBarLyrics ? FloatingMode.StatusBar :
            DesktopLyricsAutoAnchor ? FloatingMode.Smart : FloatingMode.Free;
        set
        {
            StatusBarLyrics = value == FloatingMode.StatusBar;
            DesktopLyricsAutoAnchor = value == FloatingMode.Smart;
        }
    }

    internal LyricsAppearance AppearanceFor(FloatingMode mode) => mode switch
    {
        FloatingMode.Smart => SmartStyle,
        FloatingMode.StatusBar => StatusBarStyle,
        _ => FreeStyle,
    };

    internal string ModeName => NameFor(Mode);
    internal static string NameFor(FloatingMode mode) => mode switch
    {
        FloatingMode.Smart => "智能吸附",
        FloatingMode.StatusBar => "状态栏歌词",
        _ => "自由悬浮",
    };

    internal void NormalizeFloatingLyrics()
    {
        // Old status-bar profiles could still carry the old auto-anchor bit.
        if (StatusBarLyrics) DesktopLyricsAutoAnchor = false;
        FreeStyle.NormalizeAppearance();
        SmartStyle.NormalizeAppearance();
        StatusBarStyle ??= new();
        StatusBarStyle.Normalize();
    }
}
