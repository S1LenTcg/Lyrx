using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Hardware.Display;
using Android.Hardware.Input;
using Android.Runtime;
using Android.Text;
using Android.Util;
using Android.Views;
using Android.Views.Animations;
using Android.Widget;
using Musebase.Android.Services;
using Musebase.Engine;
using ColorStateList = Android.Content.Res.ColorStateList;

namespace Musebase.Android.UI;

internal sealed class DesktopLyricsOverlay
{
    private const WindowManagerFlags BaseWindowFlags = WindowManagerFlags.NotFocusable | WindowManagerFlags.NotTouchModal;

    private static readonly ITimeInterpolator AnchorInterpolator = new PathInterpolator(0.25f, 0.1f, 0.25f, 1f);

    private readonly Context _context;
    private readonly AndroidAppSettings _settings;
    private readonly IWindowManager _windows;
    private readonly FrameLayout _host;
    private readonly LinearLayout _panel;
    private readonly DesktopLyricsTextView _original;
    private readonly DesktopLyricsTextView _translation;
    private readonly StatusBarLyricsView _smartOriginal;
    private readonly StatusBarLyricsView _smartTranslation;
    private DateTimeOffset? _lineStart;
    private double _elapsed;
    private SmartStage _stage;
    private SmartPlacement _placement;
    private readonly SmartPlacementStability _stability = new();
    private readonly Java.Lang.Runnable _recheck;
    private readonly PopupWindow _menu;
    private readonly WindowManagerLayoutParams _layout;
    private readonly Action<Exception> _onError;
    private readonly int _touchSlop;
    private readonly float _lockedWindowAlpha;
    private readonly int _manualFitInsets;

    private bool _attached;
    private bool _autoAnchored;
    private bool _dragging;
    private bool _longPressHandled;
    private int _maxY;
    private int _positionRangeY;
    private float _downX;
    private float _downY;
    private int _startY;
    private int? _anchorTargetY;
    private int? _anchorWindowId;
    private readonly ValueAnimator _anchorAnimator = ValueAnimator.OfFloat(0f, 1f)!;
    private AnchorMotion _motion;
    private float _motionAlpha;
    private bool _traceMotion;
    private (bool AutoAnchor, bool Capsule, int FontSize, int Weight)? _lastAppearance;
    private string? _renderedOriginal;
    private Action? _pendingFrame;
    private readonly Java.Lang.Runnable _finishLineFade;

    public DesktopLyricsOverlay(Context service, AndroidAppSettings settings,
        Action onLock, Action onClose, Action<Exception> onError, Action confirmPlacement)
    {
        _context = CreateOverlayContext(service);
        _settings = settings;
        _recheck = new Java.Lang.Runnable(confirmPlacement);
        _onError = onError;
        _windows = _context.GetSystemService(Context.WindowService)!.JavaCast<IWindowManager>();
        _touchSlop = ViewConfiguration.Get(_context)?.ScaledTouchSlop ?? Dp(6);
        // Android 12+ blocks touches through application overlays above this opacity.
        _lockedWindowAlpha = TouchThroughAlpha(_context);

        _layout = new WindowManagerLayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent,
            WindowManagerTypes.ApplicationOverlay, BaseWindowFlags, Format.Translucent)
        {
            Gravity = GravityFlags.Top | GravityFlags.Left,
        };
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
            _manualFitInsets = _layout.FitInsetsTypes;

        _host = new FrameLayout(_context);
        _host.SetClipChildren(false);
        _host.SetClipToPadding(false);

        _panel = new LinearLayout(_context)
        {
            Orientation = Orientation.Vertical,
            LayoutDirection = global::Android.Views.LayoutDirection.Ltr,
        };
        _panel.SetGravity(GravityFlags.CenterVertical);
        _panel.SetMinimumHeight(Dp(44));
        _panel.SetPadding(Dp(44), Dp(6), Dp(44), Dp(6));
        _panel.SetClipChildren(false);
        _panel.SetClipToPadding(false);
        _host.AddView(_panel, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        _original = CreateLine(16, Color.White);
        UiHelpers.SetFontWeight(_original, UiHelpers.FontWeightSemiBold);
        _panel.AddView(_original);
        _translation = CreateLine(13, Color.Rgb(248, 248, 252));
        UiHelpers.SetFontWeight(_translation, UiHelpers.FontWeightRegular);
        _translation.SetPadding(0, Dp(3), 0, 0);
        _smartOriginal = new StatusBarLyricsView(_context) { Visibility = ViewStates.Gone };
        _smartTranslation = new StatusBarLyricsView(_context) { Visibility = ViewStates.Gone };
        _panel.AddView(_smartOriginal, ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        _panel.AddView(_translation);
        _panel.AddView(_smartTranslation, ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);

        var menuCard = new LinearLayout(_context) { Orientation = Orientation.Vertical };
        menuCard.SetPadding(Dp(4), Dp(3), Dp(4), Dp(3));
        menuCard.AddView(CreateMenuItem(Resource.String.desktop_lyrics_lock_position, onLock));
        menuCard.AddView(CreateMenuItem(Resource.String.desktop_lyrics_stop, onClose));
        _menu = new PopupWindow(menuCard, Dp(176), ViewGroup.LayoutParams.WrapContent, focusable: true)
        {
            WindowLayoutType = WindowManagerTypes.ApplicationOverlay,
            OutsideTouchable = true,
            Elevation = Dp(8),
        };
        _menu.SetBackgroundDrawable(UiHelpers.RoundedRect(_context,
            Color.Rgb(36, 35, 47), 14, Color.Rgb(66, 64, 82), 1));
        _panel.Touch += OnLyricsTouch;
        _panel.LongClick += (_, e) => e.Handled = ShowMenu();
        _finishLineFade = new Java.Lang.Runnable(FinishLineFade);
        _anchorAnimator.SetInterpolator(AnchorInterpolator);
        _anchorAnimator.Update += (_, _) => ApplyAnchorFrame(_anchorAnimator.AnimatedFraction);
    }

    internal static float TouchThroughAlpha(Context context) => OperatingSystem.IsAndroidVersionAtLeast(31)
        ? (context.GetSystemService(Context.InputService) as InputManager)?.MaximumObscuringOpacityForTouch ?? 0.8f
        : 1f;

    internal static Context CreateOverlayContext(Context service)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(30)) return service;

        var displayManager = (DisplayManager?)service.GetSystemService(Context.DisplayService);
        var display = displayManager?.GetDisplay(Display.DefaultDisplay)
            ?? throw new InvalidOperationException("The default display is unavailable.");
        return service.CreateDisplayContext(display)?.CreateWindowContext((int)WindowManagerTypes.ApplicationOverlay, null)
            ?? throw new InvalidOperationException("The overlay window context could not be created.");
    }

    internal void UpdateProgress(double seconds)
    {
        if (!double.IsFinite(seconds)) return;
        _elapsed = seconds;
        if (!_attached || _pendingFrame != null || (!_autoAnchored && !_settings.FreeStyle.Karaoke)) return;
        _smartOriginal.UpdateProgress(seconds);
        if (_autoAnchored && _stage == SmartStage.Bilingual) _smartTranslation.UpdateProgress(seconds);
    }

    public void Render(PlaybackViewState state, string original, string? translation, DesktopLyricsPage? page)
    {
        var autoAnchor = _settings.DesktopLyricsAutoAnchor;
        if (state.LineStartedAt != _lineStart)
        {
            _lineStart = state.LineStartedAt;
            _elapsed = 0;
        }
        void Draw()
        {
            if (!autoAnchor)
                Show(state, original, translation);
            else if (!TryShowAnchored(state, translation, page))
                Hide();
            if (_attached) _renderedOriginal = original;
        }

        if (!_attached || !ValueAnimator.AreAnimatorsEnabled()
            || _autoAnchored != autoAnchor || _renderedOriginal == original
            || (autoAnchor && page?.WindowId != _anchorWindowId))
        {
            if (_pendingFrame is not null) CancelLineFade();
            Draw();
            return;
        }

        var alreadyFading = _pendingFrame is not null;
        _pendingFrame = Draw;
        if (alreadyFading) return;
        AnimateTextTo(0.25f, 45);
        _panel.PostDelayed(_finishLineFade, 45);
    }

    private void FinishLineFade()
    {
        var draw = _pendingFrame;
        _pendingFrame = null;
        try
        {
            draw?.Invoke();
            if (_attached) AnimateTextTo(1f, 75);
        }
        catch (Exception ex) { _onError(ex); }
    }

    private void AnimateTextTo(float alpha, long duration)
    {
        for (var i = 0; i < _panel.ChildCount; i++)
        {
            var view = _panel.GetChildAt(i)!;
            view.Animate()?.Cancel();
            view.Animate()?.Alpha(alpha).SetDuration(duration).Start();
        }
    }

    private void CancelLineFade()
    {
        _panel.RemoveCallbacks(_finishLineFade);
        _pendingFrame = null;
        for (var i = 0; i < _panel.ChildCount; i++)
        {
            var view = _panel.GetChildAt(i)!;
            view.Animate()?.Cancel();
            view.Alpha = 1f;
        }
    }

    private void ApplyAppearance(bool autoAnchor)
    {
        var style = _settings.DesktopStyle;
        _host.Alpha = style.Opacity / 100f;
        var appearance = (autoAnchor, style.Capsule, style.FontSp, style.Weight);
        if (_lastAppearance == appearance) return;
        _lastAppearance = appearance;
        var (original, translation) = style.FontSizes;
        UiHelpers.SetFontWeight(_original, style.Weight);
        _original.SetTextSize(ComplexUnitType.Sp, original);
        _translation.SetTextSize(ComplexUnitType.Sp, translation);
        _original.OutlineEnabled = _translation.OutlineEnabled = !style.Capsule;
        _panel.Background = style.Capsule
            ? new InsetDrawable(UiHelpers.RoundedRect(_context, Color.Argb(200, 20, 21, 25), 18),
                Dp(autoAnchor ? 2 : 30), 0, Dp(autoAnchor ? 2 : 30), 0)
            : null;
        var padding = Dp(autoAnchor ? 12 : 44);
        _panel.SetPadding(padding, Dp(6), padding, Dp(6));
    }

    private void Show(PlaybackViewState state, string original, string? translation)
    {
        SetAnchorMode(false);
        ApplyAppearance(false);
        SetText(original, translation);
        var style = _settings.FreeStyle;
        _original.Visibility = style.Karaoke ? ViewStates.Gone : ViewStates.Visible;
        _smartOriginal.Visibility = style.Karaoke ? ViewStates.Visible : ViewStates.Gone;
        if (style.Karaoke)
        {
            _smartOriginal.ApplyRowStyle(style.FontSp, style, false);
            _smartOriginal.SetLine(StatusBarLine.Original(state) with { EstimateHighlight = true }, _elapsed);
        }
        var locked = _settings.DesktopLyricsPositionLocked;
        _panel.LongClickable = !locked;
        _layout.Flags = locked ? BaseWindowFlags | WindowManagerFlags.NotTouchable : BaseWindowFlags;
        _layout.Alpha = locked ? _lockedWindowAlpha : 1f;

        var config = _context.Resources!.Configuration!;
        var screenWidth = Dp(config.ScreenWidthDp);
        var screenHeight = Dp(config.ScreenHeightDp);
        var margin = Dp(12);
        _panel.Measure(View.MeasureSpec.MakeMeasureSpec(screenWidth, MeasureSpecMode.Exactly),
            View.MeasureSpec.MakeMeasureSpec(0, MeasureSpecMode.Unspecified));
        _maxY = Math.Max(0, screenHeight - _panel.MeasuredHeight - 2 * margin);
        // Each new line can change the panel height. Keep the same top anchor while it fits.
        _positionRangeY = Math.Max(0, screenHeight - Dp(44) - 2 * margin);
        if (locked)
        {
            _panel.CancelLongPress();
            _menu.Dismiss();
            _dragging = false;
        }

        if (!_dragging)
        {
            _layout.Y = margin + Math.Min(_maxY, (int)MathF.Round(
                _positionRangeY * Math.Clamp(_settings.DesktopLyricsVerticalPosition, 0, 1)));
        }

        if (_attached)
            _windows.UpdateViewLayout(_host, _layout);
        else
        {
            _windows.AddView(_host, _layout);
            _attached = true;
        }
    }

    private bool TryShowAnchored(PlaybackViewState state, string? translation, DesktopLyricsPage? page)
    {
        if (page is null) return false;
        using var area = new Rect(page.Bounds);
        bool atScreenTop;
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            using var metrics = _windows.CurrentWindowMetrics;
            using var bounds = metrics.Bounds;
            using var insets = metrics.WindowInsets.GetInsetsIgnoringVisibility(
                WindowInsets.Type.SystemBars() | WindowInsets.Type.DisplayCutout());
            if (page.IsolatedWindow)
            {
                var content = new AnchorObstacle(bounds.Left + insets.Left, bounds.Top + insets.Top,
                    bounds.Right - insets.Right, bounds.Bottom - insets.Bottom);
                var child = new AnchorObstacle(area.Left, area.Top, area.Right, area.Bottom);
                var dialog = LyricsAnchor.IsIsolatedDialog(child, content, Dp(2));
                if (global::Android.Util.Log.IsLoggable("LyrxAnchor", LogPriority.Debug))
                    global::Android.Util.Log.Debug("LyrxAnchor", $"isolated bounds={area} content={content} dialog={dialog}");
                if (dialog) return false;
            }
            atScreenTop = area.Top <= bounds.Top + insets.Top;
            if (!area.Intersect(bounds.Left + insets.Left, bounds.Top + insets.Top,
                    bounds.Right - insets.Right, bounds.Bottom - insets.Bottom))
                return false;
        }
        else
        {
            var resources = _context.Resources!;
            var statusBar = resources.GetIdentifier("status_bar_height", "dimen", "android");
            var top = statusBar != 0 ? resources.GetDimensionPixelSize(statusBar) : 0;
            atScreenTop = area.Top <= top;
            area.Top = Math.Max(area.Top, top);
        }

        var gap = Dp(4);
        SetAnchorMode(true);
        var limit = Math.Min(area.Bottom - gap, page.Bounds.Top + (int)(page.Bounds.Height() * .44));
        var sameWindow = _anchorWindowId == page.WindowId;
        var resourcesForWindow = _context.Resources!;
        var layoutArea = new SmartArea(area.Left, area.Top, area.Right, area.Bottom,
            page.HeaderBottom, page.HasHeader, limit, resourcesForWindow.DisplayMetrics!.Density);
        var status = _settings.StatusBarStyle;
        var landscape = resourcesForWindow.Configuration!.Orientation == global::Android.Content.Res.Orientation.Landscape;
        var fallback = _settings.SmartFallbackFor(atScreenTop, landscape);
        var style = _settings.SmartStyle;
        var (primary, secondary) = style.FontSizes;
        var line = StatusBarLine.Original(state) with { EstimateHighlight = style.Karaoke };
        if (!string.IsNullOrWhiteSpace(translation))
        {
            _smartTranslation.ApplyRowStyle(secondary, style, true);
            _smartTranslation.SetLine(new StatusBarLine(translation, state.LineSpanSeconds), _elapsed);
        }

        int Measure(SmartStage stage, int candidateWidth)
        {
            _smartTranslation.Visibility = stage == SmartStage.Bilingual ? ViewStates.Visible : ViewStates.Gone;
            if (stage == SmartStage.StatusBar)
            {
                _host.Alpha = 1f;
                _lastAppearance = null;
                _panel.Background = null;
                _panel.SetPadding(0, 0, 0, 0);
                _panel.SetMinimumHeight(0);
                _smartOriginal.ApplyStyle(status);
                _smartOriginal.SetLine(StatusBarLine.From(state, status), _elapsed);
            }
            else
            {
                ApplyAppearance(true);
                bool compact = stage == SmartStage.Compact;
                int v = Dp(compact ? 2 : 6);
                _panel.SetPadding(Dp(12), v, Dp(12), v);
                _panel.SetMinimumHeight(Dp(compact ? 20 : 30));
                _smartOriginal.ApplyRowStyle(compact ? Math.Clamp(primary - 3, 10, 14) : primary, style, false);
                _smartOriginal.SetLine(line, _elapsed);
            }
            return MeasureHeight(candidateWidth);
        }

        var bilingual = !string.IsNullOrWhiteSpace(translation);
        var candidate = layoutArea.Choose(page.Obstacles,
            sameWindow && _stage != SmartStage.StatusBar ? _anchorTargetY : null,
            bilingual, fallback, Measure);
        var retain = sameWindow && candidate != _placement && candidate.Stage != SmartStage.Hidden
            && layoutArea.CanRetain(_placement, page.Obstacles, bilingual, fallback);
        var placement = _stability.Resolve(_placement, candidate, retain, global::Android.OS.SystemClock.UptimeMillis(),
            DesktopLyricsAccessibilityService.LastScrollIn(page.WindowId),
            DesktopLyricsAccessibilityService.IsListWindow(page.WindowId));
        _panel.RemoveCallbacks(_recheck);
        if (_stability.DelayMs > 0)
        {
            // Choose measured the proposed style. Restore the still-visible one.
            Measure(placement.Stage, placement.Width);
            _panel.PostDelayed(_recheck, _stability.DelayMs);
        }
        _placement = placement;
        var (stage, x, y, width, height) = placement;
        if (global::Android.Util.Log.IsLoggable("LyrxAnchor", LogPriority.Debug))
            global::Android.Util.Log.Debug("LyrxAnchor", $"place stage={stage} x={x} y={y} w={width} height={height}");
        if (stage == SmartStage.Hidden) return false;
        var changedStage = _stage != stage;
        _stage = stage;

        var flags = BaseWindowFlags | WindowManagerFlags.LayoutInScreen | WindowManagerFlags.NotTouchable;
        var containerHeight = Math.Max(y + height + Dp(32), area.Top + area.Height() / 2);
        var frameChanged = _layout.Flags != flags || _layout.Width != width
            || _layout.Height != containerHeight || _layout.X != x || _layout.Y != 0;
        _layout.Flags = flags;
        _layout.Alpha = _lockedWindowAlpha;
        _layout.Width = width;
        _layout.Height = containerHeight;
        _layout.X = x;
        _layout.Y = 0;

        if (!_attached)
        {
            CancelAnchorAnimation();
            _panel.TranslationY = y;
            _anchorTargetY = y;
            _anchorWindowId = page.WindowId;
            _windows.AddView(_host, _layout);
            _attached = true;
            return true;
        }

        if (frameChanged)
            _windows.UpdateViewLayout(_host, _layout);

        _anchorWindowId = page.WindowId;
        var motion = AnchorMotion.Plan(_panel.TranslationY, placement, layoutArea,
            page.Obstacles, ValueAnimator.AreAnimatorsEnabled());
        // A line change or a second accessibility snapshot must not restart an
        // in-flight move. Recheck a slide if a new obstacle appears in its path.
        if (_anchorTargetY == y && !frameChanged && !changedStage
            && (_motion.Reveal || !motion.Reveal)) return true;

        _anchorAnimator.Cancel();
        _anchorTargetY = y;
        _motion = motion;
        _motionAlpha = motion.Reveal ? Math.Min(.65f, _panel.Alpha) : _panel.Alpha;
        _traceMotion = motion.DurationMs > 0 &&
            global::Android.Util.Log.IsLoggable("LyrxAnchor", LogPriority.Debug);
        if (motion.DurationMs > 0)
        {
            using var clip = motion.Reveal ? new Rect(0, y, width, y + height) : null;
            _host.ClipBounds = clip;
            _anchorAnimator.SetDuration(motion.DurationMs);
            _anchorAnimator.Start();
        }
        else ApplyAnchorFrame(1f);
        return true;
    }

    private void ApplyAnchorFrame(float fraction)
    {
        if (_anchorTargetY is not { } y) return;
        _panel.TranslationY = _motion.From + (y - _motion.From) * fraction;
        _panel.Alpha = _motionAlpha + (1f - _motionAlpha) * fraction;
        if (fraction >= 1f) _host.ClipBounds = null;
        if (_traceMotion)
            global::Android.Util.Log.Debug("LyrxAnchor",
                $"move y={_panel.TranslationY:F1} to={y} reveal={_motion.Reveal} done={fraction >= 1f}");
    }

    private void CancelAnchorAnimation()
    {
        _panel.RemoveCallbacks(_recheck);
        _stability.Reset();
        _anchorAnimator.Cancel();
        _anchorTargetY = null;
        _anchorWindowId = null;
        _host.ClipBounds = null;
        _panel.Alpha = 1f;
    }

    private void SetAnchorMode(bool autoAnchored)
    {
        if (_autoAnchored == autoAnchored) return;
        CancelAnchorAnimation();
        _autoAnchored = autoAnchored;
        _original.Visibility = autoAnchored ? ViewStates.Gone : ViewStates.Visible;
        _translation.Visibility = ViewStates.Gone;
        _smartOriginal.Visibility = autoAnchored ? ViewStates.Visible : ViewStates.Gone;
        _smartTranslation.Visibility = ViewStates.Gone;
        _dragging = false;
        _panel.CancelLongPress();
        _menu.Dismiss();
        _panel.LongClickable = !autoAnchored;
        _panel.SetMinimumHeight(Dp(autoAnchored ? 30 : 44));
        var padding = Dp(autoAnchored ? 12 : 44);
        _panel.SetPadding(padding, Dp(6), padding, Dp(6));
        _panel.TranslationY = 0;
        _layout.Width = ViewGroup.LayoutParams.MatchParent;
        _layout.Height = ViewGroup.LayoutParams.WrapContent;
        _layout.X = 0;
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
            _layout.FitInsetsTypes = autoAnchored ? 0 : _manualFitInsets;
        if (OperatingSystem.IsAndroidVersionAtLeast(28))
            _layout.LayoutInDisplayCutoutMode = autoAnchored
                ? LayoutInDisplayCutoutMode.ShortEdges : LayoutInDisplayCutoutMode.Default;
    }

    private void SetText(string original, string? translation)
    {
        if (_original.Text != original) _original.Text = original;
        var secondary = translation ?? "";
        if (_translation.Text != secondary) _translation.Text = secondary;
        var visibility = string.IsNullOrWhiteSpace(secondary) ? ViewStates.Gone : ViewStates.Visible;
        if (_translation.Visibility != visibility) _translation.Visibility = visibility;
    }

    private int MeasureHeight(int width)
    {
        _panel.Measure(View.MeasureSpec.MakeMeasureSpec(width, MeasureSpecMode.Exactly),
            View.MeasureSpec.MakeMeasureSpec(0, MeasureSpecMode.Unspecified));
        return _panel.MeasuredHeight;
    }

    public void Hide()
    {
        if (_attached && global::Android.Util.Log.IsLoggable("LyrxAnchor", LogPriority.Debug))
            global::Android.Util.Log.Debug("LyrxAnchor", "hide");
        CancelAnchorAnimation();
        CancelLineFade();
        _renderedOriginal = null;
        if (!_attached) return;
        _panel.CancelLongPress();
        _menu.Dismiss();
        _attached = false;
        _dragging = false;
        _windows.RemoveViewImmediate(_host);
    }

    private TextView CreateMenuItem(int label, Action action)
    {
        var item = new TextView(_context)
        {
            Text = _context.GetString(label),
            Gravity = GravityFlags.CenterVertical | GravityFlags.Start,
            Focusable = true,
        };
        item.SetMinimumHeight(Dp(44));
        item.SetPadding(Dp(12), Dp(7), Dp(12), Dp(7));
        item.SetTextSize(ComplexUnitType.Sp, 14);
        item.SetTextColor(Color.Rgb(242, 239, 250));
        item.Background = new RippleDrawable(ColorStateList.ValueOf(Color.Argb(42, 255, 255, 255)),
            null, UiHelpers.RoundedRect(_context, Color.White, 10));
        item.Click += (_, _) =>
        {
            _menu.Dismiss();
            action();
        };
        return item;
    }

    private bool ShowMenu()
    {
        if (!_attached || _settings.DesktopLyricsPositionLocked || _dragging || _menu.IsShowing) return false;
        _longPressHandled = true;
        try
        {
            _menu.Width = Math.Min(Dp(176), _panel.Width);
            var content = _menu.ContentView!;
            content.Measure(View.MeasureSpec.MakeMeasureSpec(_menu.Width, MeasureSpecMode.Exactly),
                View.MeasureSpec.MakeMeasureSpec(0, MeasureSpecMode.Unspecified));
            var margin = Dp(12);
            var gap = Dp(6);
            var bottom = Dp(_context.Resources!.Configuration!.ScreenHeightDp) - margin;
            var y = _layout.Y + _panel.Height + gap;
            if (y + content.MeasuredHeight > bottom)
                y = Math.Max(margin, _layout.Y - gap - content.MeasuredHeight);

            // Attached popup windows can be clipped to the height of the lyrics window.
            _menu.ShowAtLocation(_panel, GravityFlags.Top | GravityFlags.CenterHorizontal, 0, y);
        }
        catch (WindowManagerBadTokenException ex)
        {
            _menu.Dismiss();
            AndroidLog.Write($"[desktop-lyrics] 无法打开长按菜单: {ex}");
        }
        return true;
    }

    private DesktopLyricsTextView CreateLine(float sp, Color color)
    {
        var text = new DesktopLyricsTextView(_context)
        {
            Ellipsize = TextUtils.TruncateAt.End,
            TextDirection = TextDirection.FirstStrong,
            Gravity = GravityFlags.CenterHorizontal,
        };
        text.SetTextColor(color);
        text.SetShadowLayer(Dp(2), 0, Dp(1), Color.Argb(200, 5, 4, 12));
        text.SetTextSize(ComplexUnitType.Sp, sp);
        text.SetMaxLines(2);
        text.SetIncludeFontPadding(false);
        return text;
    }

    private void OnLyricsTouch(object? sender, View.TouchEventArgs e)
    {
        // Let the view handle the event as well so Android can recognize a native long press.
        e.Handled = false;
        if (_autoAnchored || _settings.DesktopLyricsPositionLocked) return;
        if (e.Event is not { } motion) return;

        var y = motion.RawY;
        switch (motion.ActionMasked)
        {
            case MotionEventActions.Down:
                _downX = motion.RawX;
                _downY = y;
                _startY = _layout.Y;
                _dragging = false;
                _longPressHandled = false;
                break;
            case MotionEventActions.Move:
                if (_longPressHandled) break;
                var dy = y - _downY;
                if (Math.Abs(dy) >= _touchSlop || Math.Abs(motion.RawX - _downX) >= _touchSlop)
                    _panel.CancelLongPress();
                if (!_dragging && Math.Abs(dy) < _touchSlop) break;
                _dragging = true;
                var margin = Dp(12);
                _layout.Y = Math.Clamp(_startY + (int)MathF.Round(dy), margin, margin + _maxY);
                try
                {
                    _windows.UpdateViewLayout(_host, _layout);
                }
                catch (Exception ex)
                {
                    _onError(ex);
                }
                break;
            case MotionEventActions.Up:
            case MotionEventActions.Cancel:
                if (!_dragging) break;
                _dragging = false;
                if (_positionRangeY > 0)
                    _settings.DesktopLyricsVerticalPosition = (_layout.Y - Dp(12)) / (float)_positionRangeY;
                _settings.Save();
                break;
        }
    }

    private int Dp(float value) => UiHelpers.Dp(_context, value);
}
