namespace Musebase.Android.Services;

internal enum FloatingMode { Free, Smart, StatusBar }

public sealed record FloatingLyricsStyle
{
    public bool Capsule { get; set; }
    public string TextSize { get; set; } = "normal";
    public bool? ShowTranslation { get; set; }
    public bool HideInLandscape { get; set; }

    internal (float Original, float Translation) FontSizes => TextSize switch
    {
        "compact" => (14, 11),
        "large" => (19, 15),
        _ => (16, 13),
    };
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

    internal string ModeName => Mode switch
    {
        FloatingMode.Smart => "智能吸附",
        FloatingMode.StatusBar => "状态栏歌词",
        _ => "自由悬浮",
    };

    internal void NormalizeFloatingLyrics()
    {
        // Old status-bar profiles could still carry the old auto-anchor bit.
        if (StatusBarLyrics) DesktopLyricsAutoAnchor = false;
        SmartLyricsStyle ??= FreeStyle with { };
        StatusBarStyle ??= new();
        StatusBarStyle.Normalize();
    }
}
