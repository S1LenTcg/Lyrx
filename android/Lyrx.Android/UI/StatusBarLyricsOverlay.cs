using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.Runtime;
using Android.Views;
using Musebase.Android.Services;
using Musebase.Engine;

namespace Musebase.Android.UI;

internal sealed class StatusBarLyricsOverlay
{
    private readonly Context _context;
    private readonly IWindowManager _windows;
    private readonly WindowManagerLayoutParams _layout;
    private readonly StatusBarLyricsView _view;
    private bool _attached;
    private DateTimeOffset? _lineStart;
    private StatusBarLine? _line;
    private readonly Java.Lang.Runnable _swap;
    private readonly Java.Lang.Runnable _expire;
    private double _elapsed;
    private bool _fading;

    internal StatusBarLyricsOverlay(Context service)
    {
        _context = DesktopLyricsOverlay.CreateOverlayContext(service);
        _windows = _context.GetSystemService(Context.WindowService)!.JavaCast<IWindowManager>();
        _view = new StatusBarLyricsView(_context);
        _swap = new Java.Lang.Runnable(FinishFade);
        _expire = new Java.Lang.Runnable(() =>
        {
            if (_line is not null) return;
            try { Hide(); }
            catch (Exception ex) { AndroidLog.Write($"[desktop-lyrics] 无法移除状态栏歌词: {ex}"); }
        });
        _layout = new WindowManagerLayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent,
            WindowManagerTypes.ApplicationOverlay,
            WindowManagerFlags.NotFocusable | WindowManagerFlags.NotTouchable,
            Format.Translucent)
        {
            Gravity = GravityFlags.Top | GravityFlags.Left,
            Alpha = DesktopLyricsOverlay.TouchThroughAlpha(_context),
        };
        // WindowManager already offsets the window below the bars. Y is only the user gap.
        // On older Android keep the default fitted frame (no LayoutInScreen).
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            _layout.FitInsetsTypes = WindowInsets.Type.SystemBars() | WindowInsets.Type.DisplayCutout();
            _layout.FitInsetsIgnoringVisibility = true;
        }
    }

    private int AvailableWidth()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(30))
            return Math.Max(1, _context.Resources!.DisplayMetrics!.WidthPixels);
        using var metrics = _windows.CurrentWindowMetrics;
        using var bounds = metrics.Bounds;
        using var insets = metrics.WindowInsets.GetInsetsIgnoringVisibility(_layout.FitInsetsTypes);
        return Math.Max(1, bounds.Width() - insets.Left - insets.Right);
    }

    internal void Render(PlaybackViewState state, StatusBarLyricsOptions style)
    {
        // Artwork can arrive after the line or change while the strip stays attached.
        if (_attached && style is { Karaoke: true, ColorMode: "cover" }) _view.ApplyColors(style);
        var line = StatusBarLine.From(state, style);
        if (_attached && line.Text == _line?.Text && _lineStart == state.LineStartedAt
            && line.Span == _line.Span && line.Duration == _line.Duration
            && line.LeadingSpaces == _line.LeadingSpaces && line.EstimateHighlight == _line.EstimateHighlight
            && (line.Marks == _line.Marks || (line.Marks is not null && _line.Marks is not null
                && line.Marks.SequenceEqual(_line.Marks)))) return;
        if (!_attached)
        {
            var placement = style.Place(AvailableWidth(), _context.Resources!.DisplayMetrics!.Density);
            _layout.X = placement.Left;
            _layout.Y = UiHelpers.Dp(_context, style.GapDp);
            _layout.Width = placement.Width;
            _view.ApplyStyle(style);
        }
        if (_attached && _line is null) _view.RemoveCallbacks(_expire);
        var fade = _attached && _line != null && _line.Text != line.Text && ValueAnimator.AreAnimatorsEnabled();
        _lineStart = state.LineStartedAt;
        _line = line;
        _elapsed = 0;
        if (_fading) return;
        if (fade)
        {
            _fading = true;
            _view.Animate()?.Cancel();
            _view.Animate()?.Alpha(0.25f).SetDuration(45).Start();
            _view.PostDelayed(_swap, 45);
            return;
        }
        _view.SetLine(line);
        _view.Visibility = ViewStates.Visible;
        if (!_attached)
        {
            _windows.AddView(_view, _layout);
            _attached = true;
        }
        if (LyrxApp.Instance.NowPlaying.TimingDiagnostics)
            AndroidLog.Write("[status-lyrics] 已显示歌词");
    }

    private void FinishFade()
    {
        _fading = false;
        if (!_attached || _line is null) return;
        _view.SetLine(_line, _elapsed);
        _view.Animate()?.Alpha(1f).SetDuration(85).Start();
    }

    internal void UpdateProgress(double seconds)
    {
        if (!_attached || _line is null) return;
        _elapsed = seconds;
        if (!_fading) _view.UpdateProgress(seconds);
    }

    // Keep the window through short pauses, intros and track changes. Never let
    // a pending crossfade put the previous song's text back on screen.
    internal void Suspend()
    {
        if (!_attached || _line is null) return;
        _view.Visibility = ViewStates.Invisible;
        ClearLine();
        _view.SetLine(new StatusBarLine("", 0));
        _view.PostDelayed(_expire, 30_000);
        if (LyrxApp.Instance.NowPlaying.TimingDiagnostics)
            AndroidLog.Write("[status-lyrics] 已清空歌词，等待下一句");
    }

    private void ClearLine()
    {
        _line = null;
        _lineStart = null;
        _view.RemoveCallbacks(_swap);
        _fading = false;
        _view.Animate()?.Cancel();
        _view.Alpha = 1f;
    }

    internal void Hide()
    {
        if (!_attached) return;
        _attached = false;
        _view.RemoveCallbacks(_expire);
        ClearLine();
        _windows.RemoveViewImmediate(_view);
    }
}
