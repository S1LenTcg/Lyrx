using Android.AccessibilityServices;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Views.Accessibility;
using Musebase.Android.UI;

namespace Musebase.Android.Services;

internal sealed record DesktopLyricsPage(int WindowId, Rect Bounds, int HeaderBottom,
    IReadOnlyList<AnchorObstacle> Obstacles, bool HasHeader, bool IsolatedWindow);

[Service(Name = DesktopLyricsAccessibilityService.ServiceClass, Exported = true,
    Permission = "android.permission.BIND_ACCESSIBILITY_SERVICE")]
public sealed class DesktopLyricsAccessibilityService : AccessibilityService
{
    internal const string ServiceClass = "app.lyrx.android.DesktopLyricsAccessibilityService";

    // Grant and binding are different: after an update Android may reconnect later.
    // Preview and release share the class name, but have different package names.
    internal static bool IsEnabled(Context context)
    {
        if (IsConnected) return true;
        try
        {
            var services = global::Android.Provider.Settings.Secure.GetString(
                context.ContentResolver, "enabled_accessibility_services");
            return SmartAccess.ContainsService(services, context.PackageName!, ServiceClass);
        }
        catch (Java.Lang.SecurityException) { return false; }
    }

    private const int WindowSettleMs = 140;
    private const int MaxWindowSettleMs = 300;
    private const int ContentReadIntervalMs = 250;
    private static DesktopLyricsAccessibilityService? _instance;
    private static bool _observing;
    private readonly Handler _handler = new(Looper.MainLooper!);
    private Java.Lang.Runnable? _pending;
    private long _lastPageRead;
    private int _scrollWindowId = -1;
    private int _listWindowId = -1;
    private long _lastScroll;
    private long? _windowBurstStarted;
    private int _missingReads;
    private bool _confirmPlacement;
    private readonly AnchorWindowTransition _transition = new();

    internal static bool IsConnected => _instance is not null;
    internal static DesktopLyricsPage? Page { get; private set; }
    internal static long? LastScrollIn(int windowId) =>
        _instance is { } service && service._scrollWindowId == windowId ? service._lastScroll : null;
    internal static bool IsListWindow(int windowId) => _instance?._listWindowId == windowId;
    internal static event System.Action? PageChanged;
    internal static event System.Action? ConnectionChanged;

    // A timer can fire while the next scroll snapshot is still queued. Confirm
    // against the actual page before restoring a larger overlay.
    internal static void ConfirmPlacement()
    {
        if (!_observing || _instance is not { } service) return;
        service._confirmPlacement = true;
        service.ScheduleRead(windowChanged: false);
    }

    internal static void Observe(bool observe)
    {
        if (_observing == observe) return;
        _observing = observe;
        if (observe)
            _instance?.ScheduleRead();
        else
        {
            _instance?.CancelRead();
            Page = null;
        }
    }

    protected override void OnServiceConnected()
    {
        base.OnServiceConnected();
        _instance = this;
        ConnectionChanged?.Invoke();
        ScheduleRead();
    }

    public override void OnAccessibilityEvent(AccessibilityEvent? e)
    {
        if (!_observing || e is null || e.PackageName?.ToString() == PackageName) return;
        if (e.EventType == EventTypes.ViewScrolled)
        {
            _scrollWindowId = e.WindowId;
            _lastScroll = SystemClock.UptimeMillis();
        }
        // Scroll events share the rate limit for content changes. Collapsing toolbars
        // often emit no window or content events when the list moves.
        var windowChanged = e.EventType is EventTypes.WindowStateChanged or EventTypes.WindowsChanged;
        ScheduleRead(windowChanged);
    }

    public override void OnInterrupt()
    {
        Invalidate();
        ScheduleRead();
    }

    public override void OnDestroy()
    {
        if (_instance == this)
        {
            _instance = null;
            Invalidate();
            ConnectionChanged?.Invoke();
        }
        else CancelRead();
        _handler.Dispose();
        base.OnDestroy();
    }

    private void ScheduleRead(bool windowChanged = true)
    {
        if (!_observing) return;
        var now = SystemClock.UptimeMillis();
        if (!windowChanged && _pending is not null) return;

        // Wait for a window transition to settle without starving reads during continuous updates.
        var delay = Math.Max(35, ContentReadIntervalMs - (now - _lastPageRead));
        if (windowChanged)
        {
            _windowBurstStarted ??= now;
            delay = Math.Max(0, Math.Min(WindowSettleMs, _windowBurstStarted.Value + MaxWindowSettleMs - now));
            RemovePendingRead();
        }

        _pending = new Java.Lang.Runnable(() =>
        {
            var callback = _pending;
            _pending = null;
            _windowBurstStarted = null;
            try
            {
                if (_observing)
                {
                    _lastPageRead = SystemClock.UptimeMillis();
                    ReadAndPublish();
                }
            }
            finally
            {
                callback?.Dispose();
            }
        });
        _handler.PostDelayed(_pending, delay);
    }

    private void CancelRead()
    {
        RemovePendingRead();
        _windowBurstStarted = null;
        _scrollWindowId = -1;
        _listWindowId = -1;
        _missingReads = 0;
        _confirmPlacement = false;
        _transition.Reset();
    }

    private void RemovePendingRead()
    {
        if (_pending is not { } callback) return;
        _handler.RemoveCallbacks(callback);
        _pending = null;
        callback.Dispose();
    }

    private void ReadAndPublish()
    {
        DesktopLyricsPage? page;
        bool transient;
        try
        {
            page = ReadPage(out transient, out var sliding);
            if (sliding)
            {
                // Keep the last stable layout, including its current lyric progress.
                // Android need not send another event when the animation finishes.
                _missingReads = 0;
                ScheduleRead(windowChanged: false);
                return;
            }
        }
        catch (Java.Lang.RuntimeException)
        {
            // The active window may disappear before Android returns its root.
            page = null;
            transient = true;
        }

        // A static screen may deliver no further events after the first read.
        // Only retry missing window data, never an intentionally excluded page.
        if (transient && _missingReads < 2)
        {
            _missingReads++;
            ScheduleRead(windowChanged: false);
            if (Page is not null) return;
        }
        else _missingReads = 0;
        if (page is null && global::Android.Util.Log.IsLoggable("LyrxAnchor", global::Android.Util.LogPriority.Debug))
            global::Android.Util.Log.Debug("LyrxAnchor", $"no page transient={transient} missing={_missingReads}");
        var confirm = _confirmPlacement;
        _confirmPlacement = false;
        Publish(page, confirm);
    }

    private void Invalidate()
    {
        CancelRead();
        Publish(null);
    }

    private static void Publish(DesktopLyricsPage? page, bool confirm = false)
    {
        if (page is null ? Page is null : Page is { } previous
            && page.WindowId == previous.WindowId
            && SameBounds(page.Bounds, previous.Bounds)
            && page.HeaderBottom == previous.HeaderBottom
            && page.HasHeader == previous.HasHeader
            && page.IsolatedWindow == previous.IsolatedWindow
            && page.Obstacles.SequenceEqual(previous.Obstacles))
        {
            if (confirm && page is not null) PageChanged?.Invoke();
            return;
        }

        Page = page;
        PageChanged?.Invoke();
    }

    private static bool SameBounds(Rect a, Rect b) =>
        a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;

    private DesktopLyricsPage? ReadPage(out bool transient, out bool sliding)
    {
        transient = true;
        sliding = false;
        var windows = Windows;
        try
        {
            var window = windows?.FirstOrDefault(item =>
                item.Type == AccessibilityWindowType.Application && item.IsActive);
            using var root = window?.Root;
            var owner = root?.PackageName?.ToString();
            if (root is null || string.IsNullOrEmpty(owner)) return null;
            transient = false;
            if (owner == PackageName
                || owner is "com.miui.securitycenter" or "com.android.permissioncontroller"
                    or "com.google.android.permissioncontroller" or "com.android.systemui") return null;
            using var bounds = new Rect();
            window!.GetBoundsInScreen(bounds);
            if (bounds.IsEmpty)
            {
                transient = true;
                return null;
            }

            var display = Resources?.DisplayMetrics;
            if (display != null && _transition.ShouldDefer(bounds.Left, bounds.Top, bounds.Width(),
                    bounds.Height(), display.WidthPixels, display.HeightPixels, window.Id))
            {
                sliding = true;
                if (global::Android.Util.Log.IsLoggable("LyrxAnchor", global::Android.Util.LogPriority.Debug))
                    global::Android.Util.Log.Debug("LyrxAnchor", $"defer bounds={bounds}");
                return null;
            }

            bool isolated = false;
            if (bounds.Left > 0 && bounds.Top > 0)
            {
                var child = new AnchorObstacle(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
                isolated = !window.IsInPictureInPictureMode
                    && windows!.Count(w => w.Type == AccessibilityWindowType.Application) == 1;
                using var behind = new Rect();
                foreach (var candidate in windows!)
                {
                    if (candidate.Type != AccessibilityWindowType.Application || candidate.Layer >= window.Layer)
                        continue;
                    candidate.GetBoundsInScreen(behind);
                    if (!LyricsAnchor.IsCenteredDialog(child,
                            new(behind.Left, behind.Top, behind.Right, behind.Bottom))) continue;
                    using var background = candidate.Root;
                    if (background?.PackageName?.ToString() == owner) return null;
                }
            }

            var obstacles = new List<AnchorObstacle>();
            var headerBottom = FindObstacles(root, bounds, obstacles, out var bodyTop);
            // The list itself may translate past the header during pull-to-refresh.
            // Remember it until the foreground window changes.
            if (bodyTop.HasValue) _listWindowId = window.Id;
            else if (window.Id != _listWindowId) _listWindowId = -1;
            obstacles.Sort((a, b) => a.Top.CompareTo(b.Top));
            var hasHeader = headerBottom > bounds.Top;
            if (!hasHeader)
            {
                // Apps like WeChat restrict their accessibility tree; fall back to a standard
                // status bar + ActionBar height so lyrics sit cleanly below the app title bar.
                if (!IsLauncherPackage(owner))
                {
                    // A centered modal can be the only visible subtree, with no
                    // geometry for the controls behind its transparent backdrop.
                    if (bodyTop is null && obstacles.Count > 0 && obstacles[0].Top > bounds.Top + UiHelpers.Dp(this, 180))
                        return null;
                    headerBottom = bounds.Top + GetStatusBarHeight() + UiHelpers.Dp(this, 52);
                    if (bodyTop is { } start) headerBottom = Math.Max(headerBottom, start);
                }
            }
            return new DesktopLyricsPage(window.Id, new Rect(bounds), headerBottom, obstacles, hasHeader, isolated);
        }
        finally
        {
            if (windows is not null)
                foreach (var window in windows) window.Dispose();
        }
    }

    private int GetStatusBarHeight()
    {
        var resources = Resources;
        var id = resources?.GetIdentifier("status_bar_height", "dimen", "android") ?? 0;
        return id != 0 ? resources!.GetDimensionPixelSize(id) : UiHelpers.Dp(this, 28);
    }

    private bool IsLauncherPackage(string packageName)
    {
        try
        {
            using var intent = new Intent(Intent.ActionMain);
            intent.AddCategory(Intent.CategoryHome);
            var resolved = PackageManager?.ResolveActivity(intent, PackageInfoFlags.MatchDefaultOnly);
            if (string.Equals(resolved?.ActivityInfo?.PackageName, packageName, StringComparison.Ordinal))
                return true;
        }
        catch { }

        return packageName.Contains("launcher", StringComparison.OrdinalIgnoreCase);
    }

    private int FindObstacles(AccessibilityNodeInfo root, Rect window, List<AnchorObstacle> obstacles, out int? bodyTop)
    {
        bodyTop = null;
        var headerBottom = window.Top;
        var headerBand = window.Top + UiHelpers.Dp(this, 136);
        var headerMaxHeight = UiHelpers.Dp(this, 148);
        var headerMaxBottom = window.Top + UiHelpers.Dp(this, 180);
        var compactTopLimit = window.Top + UiHelpers.Dp(this, 84);
        var compactMaxHeight = UiHelpers.Dp(this, 80);
        var scanBottom = window.Top + (int)(window.Height() * .44);
        var remainingNodes = 600;
        using var bounds = new Rect();
        void Block(bool isTextInput = false) =>
            obstacles.Add(new(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom, isTextInput));

        // BFS ensures top-level toolbars/headers are inspected before deep list/feed subtrees.
        var queue = new Queue<(AccessibilityNodeInfo Node, int Depth, bool InList)>();
        queue.Enqueue((root, 0, false));

        try
        {
            while (queue.Count > 0 && remainingNodes-- > 0)
            {
                var (node, depth, inList) = queue.Dequeue();
                try
                {
                    if (depth > 24 || !node.VisibleToUser) continue;
                    node.GetBoundsInScreen(bounds);
                    if (!bounds.Intersect(window) || bounds.Top >= scanBottom) continue;

                    var kind = node.ClassName?.ToString() ?? "";
                    // Only the editor's geometry is needed. Never query its contents.
                    var isTextInput = node.Editable || kind.EndsWith("EditText", StringComparison.Ordinal);
                    var id = node.ViewIdResourceName ?? "";
                    var childCount = node.ChildCount;
                    var denseGrid = kind.EndsWith("GridLayout", StringComparison.Ordinal)
                        || kind.EndsWith("GridView", StringComparison.Ordinal)
                        || (kind == "android.view.View" && childCount == 0 && node.Clickable
                            && bounds.Width() >= window.Width() / 2 && bounds.Height() > headerMaxHeight);
                    if (depth > 0 && denseGrid)
                    {
                        Block(isTextInput);
                        continue;
                    }

                    // Visible list rows occupy space, but must never move the fixed header.
                    // Stop at the row instead of walking its entire icon/text subtree.
                    var scroll = IsScrollContainer(node, kind) && bounds.Height() > headerMaxHeight;
                    if (scroll)
                    {
                        if (LyricsAnchor.IsPageBody(bounds.Left - window.Left, bounds.Top - window.Top,
                                bounds.Width(), bounds.Height(), window.Width(), window.Height(), headerMaxBottom - window.Top))
                        {
                            bodyTop = Math.Min(bodyTop ?? bounds.Top, bounds.Top);
                            if (LyricsAnchor.ReserveListViewport(kind, node.Scrollable)) Block();
                        }
                    }
                    if (inList && !scroll && (bounds.Height() <= headerMaxHeight || childCount == 0))
                    {
                        Block(isTextInput);
                        continue;
                    }

                    var toolbar = (IsAppBar(kind) || IsAppBar(id))
                        && bounds.Height() <= headerMaxHeight
                        && bounds.Bottom <= headerMaxBottom;
                    var compactControl = bounds.Height() <= compactMaxHeight
                        && (node.Clickable || kind.EndsWith("TextView", StringComparison.Ordinal));
                    // Custom renderers may expose the top labels as generic leaf views.
                    if (kind == "android.view.View" && depth > 0 && childCount == 0
                        && bounds.Top < headerBand && bounds.Height() <= compactMaxHeight
                        && !compactControl && !isTextInput && bounds.Width() < window.Width())
                        Block();
                    var foregroundText = bounds.Height() <= headerMaxHeight
                        && (kind.EndsWith("EditText", StringComparison.Ordinal)
                            || kind.EndsWith("TextView", StringComparison.Ordinal)
                            || kind.EndsWith("Button", StringComparison.Ordinal)
                            || (childCount == 0 && id.Contains("header", StringComparison.OrdinalIgnoreCase)));
                    var image = kind.EndsWith("ImageView", StringComparison.Ordinal)
                        && (bounds.Height() <= headerMaxHeight || bounds.Width() < window.Width());
                    if (depth > 0 && (toolbar || compactControl || foregroundText || image || isTextInput))
                    {
                        if (!toolbar || childCount == 0 || isTextInput) Block(isTextInput);
                        if (!inList && bounds.Top < headerBand && bounds.Bottom <= headerMaxBottom
                            && (toolbar || bounds.Top < compactTopLimit))
                        {
                            headerBottom = Math.Max(headerBottom, bounds.Bottom);
                        }
                    }

                    for (var index = 0; index < childCount && queue.Count < remainingNodes; index++)
                    {
                        var child = node.GetChild(index);
                        if (child is not null) queue.Enqueue((child, depth + 1, inList || scroll));
                    }
                }
                finally
                {
                    if (depth > 0) node.Dispose();
                }
            }
        }
        finally
        {
            while (queue.Count > 0)
            {
                var (node, depth, _) = queue.Dequeue();
                if (depth > 0) node.Dispose();
            }
        }

        return headerBottom;
    }

    private static bool IsScrollContainer(AccessibilityNodeInfo node, string className) =>
        // A pager wraps an entire screen, including static controls and empty space.
        (node.Scrollable && !className.Contains("ViewPager", StringComparison.OrdinalIgnoreCase))
        || className.Contains("RecyclerView", StringComparison.OrdinalIgnoreCase)
        || className.Contains("ListView", StringComparison.OrdinalIgnoreCase)
        || className.Contains("GridView", StringComparison.OrdinalIgnoreCase)
        || className.Contains("ScrollView", StringComparison.OrdinalIgnoreCase)
        || className.Contains("WebView", StringComparison.OrdinalIgnoreCase);

    private static bool IsAppBar(string name)
    {
        if (name.Contains("action_bar_root", StringComparison.OrdinalIgnoreCase)
            || name.Contains("action_bar_activity_content", StringComparison.OrdinalIgnoreCase))
            return false;

        return name.Contains("toolbar", StringComparison.OrdinalIgnoreCase)
            || name.Contains("action_bar", StringComparison.OrdinalIgnoreCase)
            || name.Contains("appbar", StringComparison.OrdinalIgnoreCase)
            || name.Contains("search_bar", StringComparison.OrdinalIgnoreCase)
            || name.Contains("tab_layout", StringComparison.OrdinalIgnoreCase);
    }
}
