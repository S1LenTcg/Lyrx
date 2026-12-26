using Android.App;
using Android.Content;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Text;
using Android.Views;
using Android.Widget;
using Musebase.Android.Services;
using Musebase.Core.Search;
using Musebase.Engine;

namespace Musebase.Android.UI;

internal static partial class SettingsSheetDialog
{
    private static readonly Color BgWindow = Color.Rgb(18, 18, 18);          // #121212
    private static readonly Color BgElevated = Color.Rgb(36, 36, 40);        // #242428
    private static readonly Color BgSegTrack = Color.Rgb(36, 36, 37);
    private static readonly Color BgSegActive = Color.Rgb(72, 72, 75);
    private static readonly Color BorderSubtle = Color.Rgb(42, 42, 46);      // #2A2A2E
    private static readonly Color BorderPopup = Color.Rgb(64, 64, 68);       // #404044
    private static readonly Color TextPrimary = Color.White;
    private static readonly Color TextMuted = Color.Rgb(168, 168, 174);      // #A8A8AE
    private static readonly Color TextSubtle = Color.Rgb(169, 169, 172);
    private static readonly Color AccentGreen = Color.Rgb(30, 215, 96);      // #1ED760
    private static readonly Color AccentAmber = Color.Rgb(255, 196, 96);     // #FFC460
    private static readonly Color SwitchOff = Color.Rgb(116, 116, 117);
    private static readonly Color DangerRed = Color.Rgb(255, 118, 126);      // #FF767E

    private enum SubPage
    {
        Home,
        Floating,
        Display,
        AudioAndSync,
        Sources,
        Translation,
        Diagnostics,
        Background,
        Font,
        Position,
        Highlight,
    }

    private static readonly (string Id, string Title, string Description)[] SourceDefinitions =
    [
        ("netease", "网易云音乐", "官方时间轴歌词，内置优质中译"),
        ("qqmusic", "QQ 音乐", "官方时间轴歌词，内置双语翻译"),
        ("kugou", "酷狗音乐", "海量华语与日韩曲库时间轴歌词"),
        ("lrclib", "LRCLIB", "欧美与全球曲目同步歌词库"),
    ];

    private static readonly (string Id, string Label)[] SpacingModes =
    [
        ("compact", "紧凑"),
        ("normal", "标准"),
        ("loose", "宽松"),
    ];

    private static readonly (string Id, string Label)[] OrientationModes =
    [
        ("sensor", "随重力"),
        ("auto", "随系统"),
        ("landscape", "横屏"),
        ("portrait", "竖屏"),
    ];

    private static readonly (string Id, string Label)[] AutoSyncOptions =
    [
        ("0", "关闭"),
        ("3", "3 秒"),
        ("5", "5 秒"),
        ("10", "10 秒"),
    ];

    private static readonly (string Id, string Label, string ShortLabel)[] TranslationEngines =
    [
        ("none", "仅自带译文", "仅自带"),
        ("mymemory", "MyMemory (免费)", "MyMemory"),
        ("deepl", "DeepL API", "DeepL"),
        ("google", "Google API", "Google"),
        ("openrouter", "OpenRouter AI", "OpenRouter"),
    ];

    private static readonly (string Id, string Label)[] TargetLanguages =
    [
        ("ZH", "简体中文"),
        ("ZH-HANT", "繁体中文"),
        ("EN", "英语"),
        ("JA", "日语"),
        ("KO", "韩语"),
    ];

    private static WeakReference<Dialog>? _activeSettingsDialog;
    private static WeakReference<Dialog>? _activeTrackDialog;
    internal static bool IsShowing => VisibleDialog(_activeSettingsDialog) != null;

    // A managed wrapper can outlive its native window during a configuration change.
    private static Dialog? VisibleDialog(WeakReference<Dialog>? reference) =>
        reference?.TryGetTarget(out var dialog) == true && dialog.Handle != IntPtr.Zero && dialog.IsShowing
            ? dialog : null;

    public static void RefreshWindowBounds(Activity activity)
    {
        VisibleDialog(_activeSettingsDialog)?.Window?.SetLayout(Fill, Fill);
        VisibleDialog(_activeTrackDialog)?.Window?.SetLayout(Fill, Fill);
    }

    // ════════════════════════════════════════════════════════════════
    // L1 + L2：全屏设置页（Spotify 原生分组）
    // ════════════════════════════════════════════════════════════════
    public static void Show(
        Activity activity,
        Action onAppearanceOrLayoutChanged,
        Action openNotificationSettings,
        Action<bool> onDesktopLyricsChanged,
        Action? onOrientationChanged = null)
    {
        if (activity.IsFinishing || activity.IsDestroyed) return;

        var app = LyrxApp.Instance;
        var dialog = new Dialog(activity, global::Android.Resource.Style.ThemeBlackNoTitleBarFullScreen);
        dialog.RequestWindowFeature((int)WindowFeatures.NoTitle);
        var current = new WeakReference<Dialog>(dialog);
        _activeSettingsDialog = current;
        dialog.DismissEvent += (_, _) =>
        {
            if (ReferenceEquals(_activeSettingsDialog, current)) _activeSettingsDialog = null;
        };

        var root = new LinearLayout(activity)
        {
            Orientation = global::Android.Widget.Orientation.Vertical,
        };
        root.SetBackgroundColor(BgWindow);


        var calibration = new FrameLayout(activity) { Visibility = ViewStates.Gone };


        // ── 顶部导航栏 ──
        var topBar = new LinearLayout(activity)
        {
            Orientation = global::Android.Widget.Orientation.Horizontal,
        };
        topBar.SetBackgroundColor(BgWindow);
        topBar.SetGravity(GravityFlags.CenterVertical);
        topBar.SetPadding(UiHelpers.Dp(activity, 8), 0, UiHelpers.Dp(activity, 14), 0);

        SubPage currentPage = SubPage.Home;
        Action<SubPage>? navigateTo = null;

        void Back()
        {
            if (currentPage == SubPage.Home) dialog.Dismiss();
            else navigateTo?.Invoke(currentPage switch
            {
                SubPage.Background => SubPage.Display,
                SubPage.Font or SubPage.Position or SubPage.Highlight => SubPage.Floating,
                _ => SubPage.Home,
            });
        }
        var backBtn = UiHelpers.IconButton(activity, ClassicIconKind.ArrowLeft, TextPrimary, Back,
            sizeDp: 40, iconFraction: 0.60f);
        backBtn.ContentDescription = "返回";
        topBar.AddView(backBtn, new LinearLayout.LayoutParams(UiHelpers.Dp(activity, 40), UiHelpers.Dp(activity, 40))
        {
            RightMargin = UiHelpers.Dp(activity, 4),
        });

        var titleTv = new TextView(activity) { Text = "设置" };
        titleTv.SetIncludeFontPadding(false);
        titleTv.SetTextColor(TextPrimary);
        titleTv.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 18f);
        UiHelpers.SetFontWeight(titleTv, UiHelpers.FontWeightBold);
        topBar.AddView(titleTv, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        var close = UiHelpers.IconButton(activity, ClassicIconKind.Close, TextPrimary, dialog.Dismiss,
            sizeDp: 44, iconFraction: 0.56f);
        close.ContentDescription = "关闭设置";
        topBar.AddView(close, new LinearLayout.LayoutParams(UiHelpers.Dp(activity, 44), UiHelpers.Dp(activity, 44)));
        root.AddView(topBar, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiHelpers.Dp(activity, 64)));
        root.AddView(calibration, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        // ── 内容滚动区（大屏居中限宽 640dp）──
        var scroll = new ScrollView(activity)
        {
            VerticalScrollBarEnabled = false,
            FillViewport = true,
        };
        scroll.SetBackgroundColor(BgWindow);

        var centerWrapper = new FrameLayout(activity);
        var pageHost = new FrameLayout(activity);
        var hPad = UiHelpers.Dp(activity, 21);
        pageHost.SetPadding(hPad, UiHelpers.Dp(activity, 6), hPad, UiHelpers.Dp(activity, 32));

        var maxW = UiHelpers.Dp(activity, 640);
        centerWrapper.LayoutChange += (_, e) =>
        {
            if (e.Right - e.Left == e.OldRight - e.OldLeft) return;
            var lp = pageHost.LayoutParameters!;
            var width = e.Right - e.Left > maxW ? maxW : Fill;
            if (lp.Width == width) return;
            lp.Width = width;
            pageHost.LayoutParameters = lp;
        };
        centerWrapper.AddView(pageHost, new FrameLayout.LayoutParams(
            Fill, Wrap, GravityFlags.CenterHorizontal));
        scroll.AddView(centerWrapper, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        root.AddView(scroll, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, 0, 1f));

        // 构建首页与二级设置页
        Action? refreshHomeSummaries = null;
        var fontPage = CreateSection(activity, 0);
        var positionPage = CreateSection(activity, 0);
        var highlightPage = CreateSection(activity, 0);
        var backgroundPage = CreateSection(activity, 0);
        void SyncCalibration()
        {
            // 位置校准沿用真机屏幕坐标，预览置于标题上方且不受内容滚动影响。
            var calibrating = currentPage == SubPage.Position;
            if (root.IndexOfChild(calibration) != (calibrating ? 0 : 1))
            {
                root.RemoveView(calibration);
                root.AddView(calibration, calibrating ? 0 : 1);
            }
            calibration.Visibility = currentPage is SubPage.Floating or SubPage.Font or SubPage.Position or SubPage.Highlight
                ? ViewStates.Visible : ViewStates.Gone;
            ApplySafeTop(activity, root, calibrating);
        }
        root.LayoutChange += (_, _) => ApplySafeTop(activity, root, currentPage == SubPage.Position);
        var (floatingHome, floatingPage, refreshDesktopPreview) = BuildFloatingLyrics(activity, app, dialog,
            onDesktopLyricsChanged, sub => navigateTo?.Invoke(sub), calibration, SyncCalibration,
            fontPage, positionPage, highlightPage);

        var homeView = BuildHomePage(
            activity,
            app,
            dialog,
            onAppearanceOrLayoutChanged,
            floatingHome, backgroundPage,
            onOrientationChanged,
            sub => navigateTo?.Invoke(sub),
            out var displayPage, out refreshHomeSummaries);

        var audioView = BuildAudioAndSyncPage(activity, app, openNotificationSettings, onAppearanceOrLayoutChanged);
        var sourcesView = BuildSourcesPage(activity, app, dialog);
        var translationView = BuildTranslationPage(activity, app, () =>
        {
            refreshDesktopPreview?.Invoke();
            onAppearanceOrLayoutChanged();
        });
        var devView = BuildDiagnosticsPage(activity, app);

        var pages = new Dictionary<SubPage, View>
        {
            [SubPage.Home] = homeView,
            [SubPage.Font] = fontPage,
            [SubPage.Position] = positionPage,
            [SubPage.Highlight] = highlightPage,
            [SubPage.Background] = backgroundPage,
            [SubPage.Display] = displayPage,
            [SubPage.Floating] = floatingPage,
            [SubPage.AudioAndSync] = audioView,
            [SubPage.Sources] = sourcesView,
            [SubPage.Translation] = translationView,
            [SubPage.Diagnostics] = devView,
        };

        foreach (var (key, view) in pages)
        {
            view.Visibility = key == SubPage.Home ? ViewStates.Visible : ViewStates.Gone;
            pageHost.AddView(view, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }

        navigateTo = target =>
        {
            currentPage = target;
            SyncCalibration();
            foreach (var (key, view) in pages)
            {
                view.Visibility = key == target ? ViewStates.Visible : ViewStates.Gone;
            }

            titleTv.Text = target switch
            {
                SubPage.Floating => app.Settings.ModeName,
                SubPage.Highlight => "高亮配色",
                SubPage.Position => "状态栏位置",
                SubPage.Font => "字体与背景",
                SubPage.Background => "应用内背景",
                SubPage.Display => "应用内歌词",
                SubPage.AudioAndSync => "音源与同步",
                SubPage.Sources => "歌词来源",
                SubPage.Translation => "双语与翻译",
                SubPage.Diagnostics => "诊断与日志",
                _ => "设置",
            };
            var home = target == SubPage.Home;
            backBtn.Visibility = home ? ViewStates.Gone : ViewStates.Visible;
            titleTv.SetTextSize(global::Android.Util.ComplexUnitType.Sp, home ? 29 : 24);
            topBar.SetPadding(UiHelpers.Dp(activity, home ? 21 : 9), 0, UiHelpers.Dp(activity, 9), 0);

            if (target == SubPage.Home)
            {
                refreshHomeSummaries?.Invoke();
                refreshDesktopPreview?.Invoke();
            }

            scroll.ScrollTo(0, 0);
        };

        navigateTo(SubPage.Home);

        // 拦截系统返回键：二级页先回首页，首页才关闭弹窗
        dialog.KeyPress += (_, e) =>
        {
            if (e.KeyCode == Keycode.Back && e.Event?.Action == KeyEventActions.Up)
            {
                if (currentPage != SubPage.Home)
                {
                    Back();
                    e.Handled = true;
                    return;
                }
            }
            e.Handled = false;
        };

        dialog.SetContentView(root);
        if (dialog.Window is { } settingsWin)
        {
            settingsWin.SetBackgroundDrawable(new ColorDrawable(BgWindow));
            settingsWin.SetSoftInputMode(SoftInput.AdjustResize);
            settingsWin.SetLayout(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);
            if (OperatingSystem.IsAndroidVersionAtLeast(28) && settingsWin.Attributes is { } lp)
            {
                lp.LayoutInDisplayCutoutMode = LayoutInDisplayCutoutMode.ShortEdges;
                settingsWin.Attributes = lp;
            }
        }
        UiHelpers.HideStatusBar(dialog.Window, hideNavigationBar: app.Settings.HideNavigationBar);
        dialog.SetCanceledOnTouchOutside(false);
        dialog.Show();
        UiHelpers.HideStatusBar(dialog.Window, hideNavigationBar: app.Settings.HideNavigationBar);
    }

    // ════════════════════════════════════════════════════════════════
    // 「当前歌曲」全屏页（主界面与设置页均可直达）
    // ════════════════════════════════════════════════════════════════
    private const string NetEasePackage = "com.netease.cloudmusic";

    internal static void OpenNetEase(Activity activity)
    {
        if (LyrxApp.Instance.NowPlaying.CurrentTrack?.SourceAppId != NetEasePackage) return;
        try
        {
            using var launch = activity.PackageManager?.GetLaunchIntentForPackage(NetEasePackage);
            if (launch is not null)
            {
                activity.StartActivity(launch);
                return;
            }
        }
        catch (Exception ex) { AndroidLog.Write($"[media] 无法打开网易云: {ex.Message}"); }
        Toast.MakeText(activity, "请从桌面打开网易云音乐", ToastLength.Short)?.Show();
    }

    public static void ShowCurrentTrack(Activity activity, Action onAppearanceOrLayoutChanged)
    {
        if (activity.IsFinishing || activity.IsDestroyed) return;

        var app = LyrxApp.Instance;
        var dialog = new Dialog(activity, global::Android.Resource.Style.ThemeBlackNoTitleBarFullScreen);
        dialog.RequestWindowFeature((int)WindowFeatures.NoTitle);
        var current = new WeakReference<Dialog>(dialog);
        _activeTrackDialog = current;
        dialog.DismissEvent += (_, _) =>
        {
            if (ReferenceEquals(_activeTrackDialog, current)) _activeTrackDialog = null;
        };

        var sheet = new LinearLayout(activity)
        {
            Orientation = global::Android.Widget.Orientation.Vertical,
        };
        var trackRoot = new LinearLayout(activity) { Orientation = global::Android.Widget.Orientation.Vertical };
        trackRoot.LayoutChange += (_, _) => ApplySafeTop(activity, trackRoot, false);
        trackRoot.SetBackgroundColor(BgWindow);
        var pad = UiHelpers.Dp(activity, 21);
        sheet.SetPadding(pad, 0, pad, UiHelpers.Dp(activity, 32));

        // 标题栏
        var headerRow = new LinearLayout(activity) { Orientation = global::Android.Widget.Orientation.Horizontal };
        headerRow.SetGravity(GravityFlags.CenterVertical);
        headerRow.SetPadding(UiHelpers.Dp(activity, 9), 0, UiHelpers.Dp(activity, 9), 0);
        var back = UiHelpers.IconButton(activity, ClassicIconKind.ArrowLeft, TextPrimary, dialog.Dismiss);
        back.ContentDescription = "返回";
        headerRow.AddView(back, new LinearLayout.LayoutParams(UiHelpers.Dp(activity, 44), UiHelpers.Dp(activity, 44)));
        var sheetTitle = new TextView(activity) { Text = "当前歌曲" };
        sheetTitle.SetTextColor(TextPrimary);
        sheetTitle.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 24f);
        UiHelpers.SetFontWeight(sheetTitle, UiHelpers.FontWeightBold);
        headerRow.AddView(sheetTitle, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        // The player can stop feeding audio without changing its reported playback state.
        // Keep manual recovery available even before the projected end of the track.
        if (app.NowPlaying.CurrentTrack?.SourceAppId == NetEasePackage)
        {
            var openPlayer = CreateDarkButton(activity, "打开网易云", AccentGreen, () =>
            {
                dialog.Dismiss();
                OpenNetEase(activity);
            }, fontWeight: UiHelpers.FontWeightSemiBold, radiusDp: 16);
            headerRow.AddView(openPlayer, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, UiHelpers.Dp(activity, 32))
            {
                RightMargin = UiHelpers.Dp(activity, 10),
            });
        }

        var closeBtn = UiHelpers.IconButton(activity, ClassicIconKind.Close, TextPrimary, () =>
        {
            dialog.Dismiss();
            VisibleDialog(_activeSettingsDialog)?.Dismiss();
        });
        closeBtn.ContentDescription = "关闭设置";
        headerRow.AddView(closeBtn, new LinearLayout.LayoutParams(UiHelpers.Dp(activity, 44), UiHelpers.Dp(activity, 44)));
        trackRoot.AddView(headerRow, new LinearLayout.LayoutParams(Fill, UiHelpers.Dp(activity, 64)));
        sheet.AddView(CreateTrackRow(activity, app, large: true));
        sheet.AddView(MakeHairline(activity, 10));

        // 单曲偏移卡（与全局偏移彻底隔离）
        var offsetCard = CreateSection(activity);
        var offsetTopRow = new LinearLayout(activity) { Orientation = global::Android.Widget.Orientation.Horizontal };
        offsetTopRow.SetGravity(GravityFlags.CenterVertical);
        var offsetTitle = new TextView(activity) { Text = "单曲偏移" };
        offsetTitle.SetTextColor(TextPrimary);
        offsetTitle.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 17f);
        UiHelpers.SetFontWeight(offsetTitle, UiHelpers.FontWeightSemiBold);
        offsetTopRow.AddView(offsetTitle, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        var offsetBadge = new TextView(activity);
        offsetBadge.SetTextColor(TextPrimary);
        offsetBadge.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 17f);
        UiHelpers.SetFontWeight(offsetBadge, UiHelpers.FontWeightBold);
        UiHelpers.SetTabularNumerals(offsetBadge);
        offsetTopRow.AddView(offsetBadge);
        offsetCard.AddView(offsetTopRow, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = UiHelpers.Dp(activity, 10),
        });

        var stepButtons = new List<Button>();
        var stepRow = new LinearLayout(activity) { Orientation = global::Android.Widget.Orientation.Horizontal };
        var offsetFootnote = new TextView(activity);
        offsetFootnote.SetTextColor(TextSubtle);
        offsetFootnote.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 11.5f);
        UiHelpers.SetFontWeight(offsetFootnote, UiHelpers.FontWeightRegular);
        offsetFootnote.SetLineSpacing(0f, 1.2f);

        var reloadBtn = CreateActionRowButton(activity, "重新搜索当前歌词", TextPrimary, () =>
        {
            app.Coordinator.ReloadCurrentTrackLyrics();
            Toast.MakeText(activity, "正在重新搜索歌词…", ToastLength.Short)?.Show();
            dialog.Dismiss();
        });
        var exportBtn = CreateActionRowButton(activity, "导出当前歌词 (.lrc)", TextPrimary, () => ExportCurrentLrc(activity, app));
        var wrongBtn = CreateActionRowButton(activity, "标记为错误歌词（跳过并隐藏）", DangerRed, () =>
        {
            app.Coordinator.MarkWrongLyrics();
            Toast.MakeText(activity, "已隐藏当前歌曲的错误歌词", ToastLength.Short)?.Show();
            dialog.Dismiss();
        });

        void RefreshTrackData()
        {
            var t = app.NowPlaying.CurrentTrack;
            var hasTrack = t is not null;
            app.EnsureTrackOffsetSynced(t);

            var trackVal = hasTrack ? app.Coordinator.TrackOffsetSeconds : 0.0;
            var globalVal = app.Settings.ManualOffsetSeconds;
            offsetBadge.Text = FormatSignedSeconds(trackVal);
            offsetBadge.Alpha = hasTrack ? 1f : 0.45f;

            offsetFootnote.Text = hasTrack
                ? $"已叠加全局偏移 {FormatSignedSeconds(globalVal)}（总计 {FormatSignedSeconds(trackVal + globalVal)}）"
                : $"当前无播放曲目，单曲偏移已锁定；全局偏移（{FormatSignedSeconds(globalVal)}）请前往 设置 → 音源与同步。";

            foreach (var b in stepButtons)
            {
                b.Enabled = hasTrack;
                b.Alpha = hasTrack ? 1f : 0.38f;
            }
            reloadBtn.Enabled = hasTrack;
            reloadBtn.Alpha = hasTrack ? 1f : 0.40f;
            exportBtn.Enabled = hasTrack;
            exportBtn.Alpha = hasTrack ? 1f : 0.40f;
            wrongBtn.Enabled = hasTrack;
            wrongBtn.Alpha = hasTrack ? 1f : 0.40f;
        }

        (string Label, double? Delta)[] steps =
        [
            ("-0.5s", -0.5),
            ("-0.1s", -0.1),
            ("归零", null),
            ("+0.1s", 0.1),
            ("+0.5s", 0.5),
        ];
        for (var i = 0; i < steps.Length; i++)
        {
            var (label, delta) = steps[i];
            var btn = CreateDarkButton(
                activity,
                label,
                TextPrimary,
                () =>
                {
                    if (app.NowPlaying.CurrentTrack is not { } tr) return;
                    app.AdjustTrackOffsetDelta(tr, delta);
                    RefreshTrackData();
                    onAppearanceOrLayoutChanged();
                },
                horizontalPadDp: 0,
                fontWeight: UiHelpers.FontWeightSemiBold,
                fontSizeSp: 12f,
                tabular: true,
                radiusDp: 9);
            stepButtons.Add(btn);
            var lp = new LinearLayout.LayoutParams(0, UiHelpers.Dp(activity, 43), 1f);
            if (i < steps.Length - 1) lp.RightMargin = UiHelpers.Dp(activity, 6);
            if (delta == null)
            {
                btn.Background = null;
                btn.SetTextColor(TextMuted);
                offsetTopRow.AddView(btn, new LinearLayout.LayoutParams(UiHelpers.Dp(activity, 48), UiHelpers.Dp(activity, 42)));
            }
            else stepRow.AddView(btn, lp);
        }
        offsetCard.AddView(stepRow, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = UiHelpers.Dp(activity, 8),
        });
        offsetCard.AddView(offsetFootnote);
        sheet.AddView(offsetCard);

        sheet.AddView(MakeHairline(activity, 8));
        sheet.AddView(CreateGroupHeader(activity, "歌词管理", 12));
        var opsCard = CreateSection(activity, verticalPadDp: 4);
        opsCard.AddView(reloadBtn);
        opsCard.AddView(MakeHairline(activity, 0));
        opsCard.AddView(exportBtn);
        opsCard.AddView(MakeHairline(activity, 0));
        opsCard.AddView(wrongBtn);
        sheet.AddView(opsCard);

        RefreshTrackData();
        BindPlayer(activity, sheet, _ => RefreshTrackData());

        var scroll = new ScrollView(activity) { VerticalScrollBarEnabled = false };
        scroll.AddView(sheet, new FrameLayout.LayoutParams(Fill, Wrap));
        trackRoot.AddView(scroll, new LinearLayout.LayoutParams(Fill, 0, 1));
        dialog.SetContentView(trackRoot);
        dialog.Window?.SetLayout(Fill, Fill);
        UiHelpers.HideStatusBar(dialog.Window, hideNavigationBar: app.Settings.HideNavigationBar);
        dialog.SetCanceledOnTouchOutside(false);
        dialog.Show();
        UiHelpers.HideStatusBar(dialog.Window, hideNavigationBar: app.Settings.HideNavigationBar);
    }

    // ════════════════════════════════════════════════════════════════
    // L1 首页构建：桌面悬浮歌词 + 显示与沉浸 + 4 个 L2 摘要入口
    // ════════════════════════════════════════════════════════════════
    private static LinearLayout BuildHomePage(
        Activity ctx,
        LyrxApp app,
        Dialog dialog,
        Action onAppearanceOrLayoutChanged,
        View floatingHome, LinearLayout backgroundPage,
        Action? onOrientationChanged,
        Action<SubPage> openSubPage,
        out View displayPage, out Action refreshSummaries)
    {
        var page = new LinearLayout(ctx) { Orientation = global::Android.Widget.Orientation.Vertical };

        page.AddView(CreateTrackRow(ctx, app, () => ShowCurrentTrack(ctx, onAppearanceOrLayoutChanged)));
        page.AddView(MakeHairline(ctx, 0));
        page.AddView(floatingHome);

        var displayCard = CreateSection(ctx, 0);
        displayCard.AddView(CreateLyricsSample(ctx, app, false));
        var (themeRow, themeActiveLabel) = ValueRow(ctx, "歌词背景", () => openSubPage(SubPage.Background));
        themeActiveLabel.Text = ResolvePresetShortName(app.Settings.BackgroundMode);
        displayCard.AddView(themeRow);
        displayCard.AddView(MakeHairline(ctx, 0));
        PopulateBackground(ctx, app, backgroundPage, id =>
        {
            app.Settings.BackgroundMode = id;
            app.SaveSettings();
            themeActiveLabel.Text = ResolvePresetShortName(id);
            onAppearanceOrLayoutChanged();
        });

        // 逐词高亮
        var (karaokeToggle, _) = CreateToggleSwitch(ctx, app.Settings.CharacterKaraoke, val =>
        {
            app.Settings.CharacterKaraoke = val;
            app.SaveSettings();
            onAppearanceOrLayoutChanged();
        });
        displayCard.AddView(CreateSettingRow(
            ctx,
            "逐字高亮",
            null,
            karaokeToggle));

        displayCard.AddView(MakeHairline(ctx, 12));

        // 歌词行距（三段胶囊）
        displayCard.AddView(CreateSubLabel(ctx, "行距"));
        var spacingSeg = CreateSegmentedControl(ctx, SpacingModes, app.Settings.LyricsLineSpacing, id =>
        {
            app.Settings.LyricsLineSpacing = id;
            app.SaveSettings();
            onAppearanceOrLayoutChanged();
        });
        displayCard.AddView(spacingSeg, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        displayCard.AddView(MakeHairline(ctx, 12));

        // 屏幕方向（四段胶囊）
        var currentOrientation = string.IsNullOrWhiteSpace(app.Settings.OrientationMode)
            ? "sensor"
            : app.Settings.OrientationMode.Trim().ToLowerInvariant();
        if (!OrientationModes.Any(o => o.Id == currentOrientation))
            currentOrientation = "sensor";

        displayCard.AddView(CreateGroupHeader(ctx, "屏幕显示", 8));
        displayCard.AddView(ChoiceRow(ctx, "屏幕方向", OrientationModes, currentOrientation, id =>
        {
            app.Settings.OrientationMode = id;
            app.SaveSettings();
            onOrientationChanged?.Invoke();
        }));
        displayCard.AddView(MakeHairline(ctx, 0));

        // 横屏常亮
        var (keepAwakeToggle, _) = CreateToggleSwitch(ctx, app.Settings.KeepScreenOnInLandscape, val =>
        {
            app.Settings.KeepScreenOnInLandscape = val;
            app.SaveSettings();
            onAppearanceOrLayoutChanged();
        });
        displayCard.AddView(CreateSettingRow(
            ctx,
            "横屏常亮",
            "横屏作为桌面歌词播放器时不自动熄屏",
            keepAwakeToggle));

        displayCard.AddView(MakeHairline(ctx, 12));

        // 隐藏导航栏
        var (hideNavToggle, _) = CreateToggleSwitch(ctx, app.Settings.HideNavigationBar, val =>
        {
            app.Settings.HideNavigationBar = val;
            app.SaveSettings();
            UiHelpers.HideStatusBar(dialog.Window, hideNavigationBar: val);
            onAppearanceOrLayoutChanged();
        });
        displayCard.AddView(CreateSettingRow(
            ctx,
            "隐藏导航栏",
            null,
            hideNavToggle));

        displayPage = displayCard;

        page.AddView(CreateGroupHeader(ctx, "更多设置", topMarginDp: 8));
        var navCard = CreateSection(ctx, verticalPadDp: 4);

        var (audioRow, audioSubTv) = CreateNavSummaryRow(ctx, "音源与同步", "", () => openSubPage(SubPage.AudioAndSync));
        var (sourcesRow, sourcesSubTv) = CreateNavSummaryRow(ctx, "歌词来源", "", () => openSubPage(SubPage.Sources));
        var (trRow, trSubTv) = CreateNavSummaryRow(ctx, "双语与翻译", "", () => openSubPage(SubPage.Translation));
        var (devRow, devSubTv) = CreateNavSummaryRow(ctx, "诊断与日志", "", () => openSubPage(SubPage.Diagnostics));

        var (displayRow, displaySub) = CreateNavSummaryRow(ctx, "应用内歌词", "",
            () => openSubPage(SubPage.Display));
        navCard.AddView(displayRow);
        navCard.AddView(MakeHairline(ctx, 0));
        navCard.AddView(audioRow);
        navCard.AddView(MakeHairline(ctx, 0));
        navCard.AddView(sourcesRow);
        navCard.AddView(MakeHairline(ctx, 0));
        navCard.AddView(trRow);
        navCard.AddView(MakeHairline(ctx, 0));
        navCard.AddView(devRow);
        page.AddView(navCard);

        void UpdateSummaries()
        {
            var spacing = SpacingModes.FirstOrDefault(o => o.Id == app.Settings.LyricsLineSpacing).Label ?? "标准";
            displaySub.Text = $"{ResolvePresetShortName(app.Settings.BackgroundMode)} · {spacing}行距";
            var srcLabel = string.Equals(app.Settings.PlaybackSource, "auto", StringComparison.OrdinalIgnoreCase)
                ? "自动识别"
                : app.Settings.PlaybackSource.Split('.').LastOrDefault() ?? app.Settings.PlaybackSource;
            var permText = app.NowPlaying.HasNotificationAccess() ? "通知已授权" : "未授权通知";
            audioSubTv.Text = $"{srcLabel} · {permText} · {FormatSignedSeconds(app.Settings.ManualOffsetSeconds)}";

            sourcesSubTv.Text = string.Join("、", SourceDefinitions
                .Where(s => app.Settings.EnabledLyricsSources.Count == 0 || app.Settings.EnabledLyricsSources.Contains(s.Id))
                .Select(s => s.Title));

            var engId = app.Settings.EffectiveTranslationEngine;
            var engShort = TranslationEngines.FirstOrDefault(e => string.Equals(e.Id, engId, StringComparison.OrdinalIgnoreCase)).ShortLabel ?? engId;
            var target = app.Settings.EffectiveTargetLanguage;
            var language = TargetLanguages.FirstOrDefault(x => x.Id == target).Label ?? target;
            trSubTv.Text = $"{(app.Settings.ShowTranslation ? language : "已关闭")} · {engShort}";

            devSubTv.Text = $"{(app.Settings.TimingDiagnosticsEnabled ? "采样记录中" : "未开启")} · lyrx.log";
        }

        UpdateSummaries();
        refreshSummaries = UpdateSummaries;
        return page;
    }

    // ════════════════════════════════════════════════════════════════
    // L2-1：音源与同步
    // ════════════════════════════════════════════════════════════════
    private static LinearLayout BuildAudioAndSyncPage(
        Activity ctx,
        LyrxApp app,
        Action openNotificationSettings,
        Action onAppearanceOrLayoutChanged)
    {
        var page = new LinearLayout(ctx) { Orientation = global::Android.Widget.Orientation.Vertical };

        // 卡片 1：监听音源与权限
        page.AddView(CreateGroupHeader(ctx, "音源监听"));
        var audioCard = CreateSection(ctx);

        var sourceOptions = new List<(string Id, string Label)>
        {
            ("auto", "自动识别活跃音乐"),
        };
        foreach (var pkg in app.NowPlaying.GetAvailableSources())
        {
            var shortName = pkg.Split('.').LastOrDefault() ?? pkg;
            sourceOptions.Add((pkg, $"{shortName} ({pkg})"));
        }
        if (!string.Equals(app.Settings.PlaybackSource, "auto", StringComparison.OrdinalIgnoreCase)
            && !sourceOptions.Any(o => string.Equals(o.Id, app.Settings.PlaybackSource, StringComparison.OrdinalIgnoreCase)))
        {
            sourceOptions.Add((app.Settings.PlaybackSource, app.Settings.PlaybackSource));
        }

        var sourceDropdown = ChoiceRow(ctx, "音源选择", sourceOptions, app.Settings.PlaybackSource, id =>
        {
            app.Settings.PlaybackSource = id;
            app.SaveSettings();
            app.NowPlaying.SetSource(app.Settings.PlaybackSource, app.Settings.IncludeBrowsers, app.Settings.PreferredSources);
        });
        audioCard.AddView(sourceDropdown);

        audioCard.AddView(MakeHairline(ctx, 4));

        var (browserToggle, _) = CreateToggleSwitch(ctx, app.Settings.IncludeBrowsers, val =>
        {
            app.Settings.IncludeBrowsers = val;
            app.SaveSettings();
            app.NowPlaying.SetSource(app.Settings.PlaybackSource, app.Settings.IncludeBrowsers, app.Settings.PreferredSources);
        });
        audioCard.AddView(CreateSettingRow(
            ctx,
            "包含浏览器音频",
            null,
            browserToggle));

        audioCard.AddView(MakeHairline(ctx, 4));

        var granted = app.NowPlaying.HasNotificationAccess();
        var permBtn = CreateDarkButton(
            ctx,
            granted ? "已授权" : "去开启",
            granted ? AccentGreen : AccentAmber,
            openNotificationSettings,
            horizontalPadDp: 12,
            fontWeight: UiHelpers.FontWeightSemiBold,
            radiusDp: 8);
        permBtn.LayoutParameters = new LinearLayout.LayoutParams(Wrap, UiHelpers.Dp(ctx, 38));
        audioCard.AddView(CreateSettingRow(
            ctx,
            "通知使用权",
            granted ? null : "需在系统设置授权后才能监听正在播放的歌曲",
            permBtn,
            wrapRightWidth: true));
        page.AddView(audioCard);

        // 卡片 2：偏好播放器
        page.AddView(CreateGroupHeader(ctx, "偏好播放器", topMarginDp: 8));
        var wlCard = CreateSection(ctx);

        var wlHeader = new LinearLayout(ctx) { Orientation = global::Android.Widget.Orientation.Horizontal };
        wlHeader.SetGravity(GravityFlags.CenterVertical);
        var wlDesc = new TextView(ctx) { Text = "开启后自动模式仅跟随勾选应用；全关则不限制" };
        wlDesc.SetTextColor(TextMuted);
        wlDesc.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 12f);
        UiHelpers.SetFontWeight(wlDesc, UiHelpers.FontWeightRegular);
        wlHeader.AddView(wlDesc, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f)
        {
            RightMargin = UiHelpers.Dp(ctx, 8),
        });

        var preferredToggles = new List<Action<bool>>();
        var clearPreferredBtn = CreateDarkButton(
            ctx,
            "清空限制",
            TextMuted,
            () =>
            {
                if (app.Settings.PreferredSources.Count == 0) return;
                app.Settings.PreferredSources = new List<string>();
                foreach (var setChecked in preferredToggles) setChecked(false);
                app.SaveSettings();
                app.NowPlaying.SetSource(app.Settings.PlaybackSource, app.Settings.IncludeBrowsers, app.Settings.PreferredSources);
            },
            horizontalPadDp: 10,
            fontSizeSp: 11.5f,
            radiusDp: 8);
        clearPreferredBtn.Enabled = app.Settings.PreferredSources.Count > 0;
        clearPreferredBtn.Alpha = app.Settings.PreferredSources.Count > 0 ? 1f : 0.42f;
        wlHeader.AddView(clearPreferredBtn, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, UiHelpers.Dp(ctx, 30)));
        wlCard.AddView(wlHeader, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = UiHelpers.Dp(ctx, 8),
        });

        var availableSources = app.NowPlaying.GetAvailableSources();
        var preferredCandidates = availableSources
            .Concat(app.Settings.PreferredSources)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (preferredCandidates.Count == 0)
        {
            var emptyTv = new TextView(ctx) { Text = "当前未检测到活跃媒体会话；播放音乐后重新进入即可勾选。" };
            emptyTv.SetTextColor(TextSubtle);
            emptyTv.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 12f);
            UiHelpers.SetFontWeight(emptyTv, UiHelpers.FontWeightRegular);
            wlCard.AddView(emptyTv);
        }
        else
        {
            var preferredSet = new HashSet<string>(app.Settings.PreferredSources, StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < preferredCandidates.Count; i++)
            {
                if (i > 0) wlCard.AddView(MakeHairline(ctx, 10));
                var capturedPkg = preferredCandidates[i];
                var shortName = capturedPkg.Split('.').LastOrDefault() ?? capturedPkg;
                var isRunning = availableSources.Contains(capturedPkg, StringComparer.OrdinalIgnoreCase);
                var (prefToggle, setPrefChecked) = CreateToggleSwitch(ctx, preferredSet.Contains(capturedPkg), val =>
                {
                    var next = app.Settings.PreferredSources
                        .Where(s => !string.IsNullOrWhiteSpace(s) && !string.Equals(s, capturedPkg, StringComparison.OrdinalIgnoreCase))
                        .ToList();
                    if (val) next.Add(capturedPkg);
                    app.Settings.PreferredSources = next;
                    clearPreferredBtn.Enabled = next.Count > 0;
                    clearPreferredBtn.Alpha = next.Count > 0 ? 1f : 0.42f;
                    app.SaveSettings();
                    app.NowPlaying.SetSource(app.Settings.PlaybackSource, app.Settings.IncludeBrowsers, app.Settings.PreferredSources);
                });
                preferredToggles.Add(setPrefChecked);
                wlCard.AddView(CreateSettingRow(
                    ctx,
                    shortName,
                    isRunning ? $"当前正在运行 · {capturedPkg}" : $"当前未运行 · {capturedPkg}",
                    prefToggle));
            }
        }
        page.AddView(wlCard);

        // 卡片 3：同步回中与全局默认偏移
        page.AddView(CreateGroupHeader(ctx, "歌词同步", topMarginDp: 8));
        var syncCard = CreateSection(ctx);

        var autoSyncId = app.Settings.AutoSyncSeconds.ToString();
        var autoSyncSeg = ChoiceRow(ctx, "滚动后恢复同步", AutoSyncOptions, autoSyncId, id =>
        {
            if (int.TryParse(id, out var sec))
            {
                app.Settings.AutoSyncSeconds = sec;
                app.SaveSettings();
            }
        });
        syncCard.AddView(autoSyncSeg, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        syncCard.AddView(MakeHairline(ctx, 12));

        var globalHeader = new LinearLayout(ctx) { Orientation = global::Android.Widget.Orientation.Horizontal };
        globalHeader.SetGravity(GravityFlags.CenterVertical);
        var globalTitle = new TextView(ctx) { Text = "全局偏移" };
        globalTitle.SetTextColor(TextPrimary);
        globalTitle.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 17f);
        UiHelpers.SetFontWeight(globalTitle, UiHelpers.FontWeightSemiBold);
        globalHeader.AddView(globalTitle, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        var globalBadge = new TextView(ctx) { Text = FormatSignedSeconds(app.Settings.ManualOffsetSeconds) };
        globalBadge.SetTextColor(TextPrimary);
        globalBadge.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 17f);
        UiHelpers.SetFontWeight(globalBadge, UiHelpers.FontWeightBold);
        UiHelpers.SetTabularNumerals(globalBadge);
        globalHeader.AddView(globalBadge);
        syncCard.AddView(globalHeader, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = UiHelpers.Dp(ctx, 10),
        });

        var globalStepRow = new LinearLayout(ctx) { Orientation = global::Android.Widget.Orientation.Horizontal };
        (string Label, double? Delta)[] steps =
        [
            ("-0.5s", -0.5),
            ("-0.1s", -0.1),
            ("归零", null),
            ("+0.1s", 0.1),
            ("+0.5s", 0.5),
        ];
        for (var i = 0; i < steps.Length; i++)
        {
            var (label, delta) = steps[i];
            var btn = CreateDarkButton(
                ctx,
                label,
                TextPrimary,
                () =>
                {
                    app.AdjustGlobalOffsetDelta(delta);
                    globalBadge.Text = FormatSignedSeconds(app.Settings.ManualOffsetSeconds);
                    onAppearanceOrLayoutChanged();
                },
                horizontalPadDp: 0,
                fontWeight: UiHelpers.FontWeightSemiBold,
                fontSizeSp: 12f,
                tabular: true,
                radiusDp: 9);
            var lp = new LinearLayout.LayoutParams(0, UiHelpers.Dp(ctx, 43), 1f);
            if (i < steps.Length - 1) lp.RightMargin = UiHelpers.Dp(ctx, 6);
            if (delta == null)
            {
                btn.Background = null;
                btn.SetTextColor(TextMuted);
                globalHeader.AddView(btn, new LinearLayout.LayoutParams(UiHelpers.Dp(ctx, 48), UiHelpers.Dp(ctx, 42)));
            }
            else globalStepRow.AddView(btn, lp);
        }
        syncCard.AddView(globalStepRow, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = UiHelpers.Dp(ctx, 6),
        });

        var globalHint = new TextView(ctx) { Text = "应用于所有歌曲，可在「当前歌曲」中单独微调。" };
        globalHint.SetTextColor(TextSubtle);
        globalHint.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 11.5f);
        UiHelpers.SetFontWeight(globalHint, UiHelpers.FontWeightRegular);
        syncCard.AddView(globalHint);
        page.AddView(syncCard);

        return page;
    }

    // ════════════════════════════════════════════════════════════════
    // L2-2：歌词来源
    // ════════════════════════════════════════════════════════════════
    private static LinearLayout BuildSourcesPage(Activity ctx, LyrxApp app, Dialog dialog)
    {
        var page = new LinearLayout(ctx) { Orientation = global::Android.Widget.Orientation.Vertical };

        page.AddView(CreateGroupHeader(ctx, "搜索平台"));
        var card = CreateSection(ctx);

        var note = new TextView(ctx)
        {
            Text = "同时从已开启的平台查找歌词，至少保留一个来源。",
        };
        note.SetTextColor(TextMuted);
        note.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 12f);
        UiHelpers.SetFontWeight(note, UiHelpers.FontWeightRegular);
        note.SetLineSpacing(0f, 1.2f);
        card.AddView(note, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = UiHelpers.Dp(ctx, 12),
        });

        var enabledSet = new HashSet<string>(
            app.Settings.EnabledLyricsSources.Count > 0
                ? app.Settings.EnabledLyricsSources
                : LyricsSourceRegistry.AllIds,
            StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < SourceDefinitions.Length; i++)
        {
            if (i > 0) card.AddView(MakeHairline(ctx, 5));
            var (id, title, desc) = SourceDefinitions[i];
            Action<bool>? setChecked = null;
            var (toggleView, setCheckedFn) = CreateToggleSwitch(ctx, enabledSet.Contains(id), val =>
            {
                if (!val && enabledSet.Count <= 1 && enabledSet.Contains(id))
                {
                    setChecked?.Invoke(true);
                    Toast.MakeText(ctx, "至少保留一个启用的歌词源", ToastLength.Short)?.Show();
                    return;
                }
                if (val) enabledSet.Add(id);
                else enabledSet.Remove(id);

                app.Settings.EnabledLyricsSources = SourceDefinitions
                    .Select(s => s.Id)
                    .Where(enabledSet.Contains)
                    .ToList();
                app.SaveSettings();
                app.SyncLyricsSources();
            });
            setChecked = setCheckedFn;
            card.AddView(CreateSettingRow(ctx, title, desc, toggleView));
        }
        page.AddView(card);
        page.AddView(MakeHairline(ctx, 10));
        page.AddView(CreateTrackRow(ctx, app));

        var reloadBtn = CreateDarkButton(
            ctx,
            "重新搜索当前歌曲",
            TextPrimary,
            () =>
            {
                app.Coordinator.ReloadCurrentTrackLyrics();
                Toast.MakeText(ctx, "正在按最新词库重新搜索歌词…", ToastLength.Short)?.Show();
                dialog.Dismiss();
            },
            fontWeight: UiHelpers.FontWeightSemiBold,
            fontSizeSp: 13f,
            radiusDp: 22);
        page.AddView(reloadBtn, new LinearLayout.LayoutParams(
            Wrap, UiHelpers.Dp(ctx, 44))
        {
            TopMargin = UiHelpers.Dp(ctx, 6), BottomMargin = UiHelpers.Dp(ctx, 10),
        });
        page.AddView(Label(ctx, "未找到新结果时，将保留现有歌词。", 13, TextMuted));
        return page;
    }

    // ════════════════════════════════════════════════════════════════
    // L2-3：双语与翻译
    // ════════════════════════════════════════════════════════════════
    private static LinearLayout BuildTranslationPage(Activity ctx, LyrxApp app, Action onAppearanceOrLayoutChanged)
    {
        var page = new LinearLayout(ctx) { Orientation = global::Android.Widget.Orientation.Vertical };

        page.AddView(CreateLyricsSample(ctx, app, true));
        var displayCard = CreateSection(ctx);

        var (showTrToggle, _) = CreateToggleSwitch(ctx, app.Settings.ShowTranslation, val =>
        {
            app.Settings.ShowTranslation = val;
            app.SaveSettings();
            if (val && app.Settings.ApiTranslationEnabled)
                _ = app.Coordinator.RetranslateCurrentAsync();
            onAppearanceOrLayoutChanged();
        });
        displayCard.AddView(CreateSettingRow(
            ctx,
            "显示歌词译文",
            null,
            showTrToggle));

        displayCard.AddView(MakeHairline(ctx, 5));

        var (targetOnlyToggle, _) = CreateToggleSwitch(ctx, app.Settings.ShowOnlyTargetTranslation, val =>
        {
            app.Settings.ShowOnlyTargetTranslation = val;
            app.SaveSettings();
            app.SyncTranslationEngine();
            onAppearanceOrLayoutChanged();
        });
        displayCard.AddView(CreateSettingRow(
            ctx,
            "只显示目标语言译文",
            null,
            targetOnlyToggle));

        displayCard.AddView(MakeHairline(ctx, 5));

        var (hideSameToggle, _) = CreateToggleSwitch(ctx, app.Settings.HideSameTranslation, val =>
        {
            app.Settings.HideSameTranslation = val;
            app.SaveSettings();
            onAppearanceOrLayoutChanged();
        });
        displayCard.AddView(CreateSettingRow(
            ctx,
            "隐藏与原文相同的译文",
            null,
            hideSameToggle));
        page.AddView(displayCard);

        // 卡片 2：目标语言与翻译引擎
        page.AddView(CreateGroupHeader(ctx, "翻译设置", topMarginDp: 8));
        var engineCard = CreateSection(ctx);

        var rawLang = app.Settings.EffectiveTargetLanguage;
        var currentLang = rawLang.StartsWith("EN", StringComparison.OrdinalIgnoreCase) ? "EN" : rawLang;
        if (!TargetLanguages.Any(t => string.Equals(t.Id, currentLang, StringComparison.OrdinalIgnoreCase)))
            currentLang = "ZH";

        engineCard.AddView(ChoiceRow(ctx, "目标语言", TargetLanguages, currentLang, id =>
        {
            app.Settings.TargetLanguage = id;
            app.SaveSettings();
            app.SyncTranslationEngine();
            if (app.Settings.ApiTranslationEnabled)
                _ = app.Coordinator.RetranslateCurrentAsync();
            onAppearanceOrLayoutChanged();
        }));
        engineCard.AddView(MakeHairline(ctx, 0));

        // 条件 API Key 面板
        var keySection = new LinearLayout(ctx) { Orientation = global::Android.Widget.Orientation.Vertical };
        var keyTitle = new TextView(ctx);
        keyTitle.SetTextColor(TextMuted);
        keyTitle.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 12f);
        UiHelpers.SetFontWeight(keyTitle, UiHelpers.FontWeightRegular);
        keySection.AddView(keyTitle, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = UiHelpers.Dp(ctx, 12),
            BottomMargin = UiHelpers.Dp(ctx, 6),
        });

        var keyInput = CreateDarkEditText(ctx, "粘贴 API Key…", isSecret: true);
        keySection.AddView(keyInput, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiHelpers.Dp(ctx, 40)));

        var modelLabel = new TextView(ctx) { Text = "OpenRouter 模型（可选）：" };
        modelLabel.SetTextColor(TextMuted);
        modelLabel.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 12f);
        UiHelpers.SetFontWeight(modelLabel, UiHelpers.FontWeightRegular);
        keySection.AddView(modelLabel, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = UiHelpers.Dp(ctx, 10),
            BottomMargin = UiHelpers.Dp(ctx, 6),
        });

        var modelInput = CreateDarkEditText(ctx, "例如 openai/gpt-4o-mini", isSecret: false);
        modelInput.Text = app.Settings.OpenRouterModel ?? "";
        keySection.AddView(modelInput, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiHelpers.Dp(ctx, 40)));

        var activeEngine = app.Settings.EffectiveTranslationEngine;
        void RefreshKeySection(string engineId)
        {
            activeEngine = engineId;
            var needsKey = engineId is "deepl" or "google" or "openrouter";
            keySection.Visibility = needsKey ? ViewStates.Visible : ViewStates.Gone;
            if (!needsKey) return;

            keyTitle.Text = engineId switch
            {
                "deepl" => "DeepL API Key：",
                "google" => "Google Cloud Translation API Key：",
                _ => "OpenRouter API Key：",
            };
            keyInput.Text = engineId switch
            {
                "deepl" => app.Settings.DeeplApiKey ?? "",
                "google" => app.Settings.GoogleApiKey ?? "",
                "openrouter" => app.Settings.OpenRouterApiKey ?? "",
                _ => "",
            };
            var showModel = string.Equals(engineId, "openrouter", StringComparison.OrdinalIgnoreCase);
            modelLabel.Visibility = showModel ? ViewStates.Visible : ViewStates.Gone;
            modelInput.Visibility = showModel ? ViewStates.Visible : ViewStates.Gone;
        }

        var saveKeyBtn = new Button(ctx)
        {
            Text = "保存密钥并立即翻译",
            Background = UiHelpers.RoundedRect(ctx, AccentGreen, 10),
            Gravity = GravityFlags.Center,
        };
        saveKeyBtn.SetAllCaps(false);
        saveKeyBtn.SetTextColor(Color.Rgb(12, 22, 16));
        saveKeyBtn.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 13f);
        UiHelpers.SetFontWeight(saveKeyBtn, UiHelpers.FontWeightBold);
        saveKeyBtn.Click += (_, _) =>
        {
            var trimmed = keyInput.Text?.Trim();
            switch (activeEngine)
            {
                case "deepl":
                    app.Settings.DeeplApiKey = string.IsNullOrEmpty(trimmed) ? null : trimmed;
                    break;
                case "google":
                    app.Settings.GoogleApiKey = string.IsNullOrEmpty(trimmed) ? null : trimmed;
                    break;
                case "openrouter":
                    app.Settings.OpenRouterApiKey = string.IsNullOrEmpty(trimmed) ? null : trimmed;
                    var mod = modelInput.Text?.Trim();
                    app.Settings.OpenRouterModel = string.IsNullOrEmpty(mod) ? null : mod;
                    break;
            }
            app.Settings.ApiTranslationEnabled = true;
            app.SaveSettings();
            app.SyncTranslationEngine();
            _ = app.Coordinator.RetranslateCurrentAsync();
            onAppearanceOrLayoutChanged();
            Toast.MakeText(ctx, "已应用翻译密钥", ToastLength.Short)?.Show();
        };
        keySection.AddView(saveKeyBtn, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiHelpers.Dp(ctx, 40))
        {
            TopMargin = UiHelpers.Dp(ctx, 10),
        });

        engineCard.AddView(ChoiceRow(ctx, "翻译服务", TranslationEngines.Select(e => (e.Id, e.Label)).ToArray(), activeEngine, id =>
        {
            app.Settings.TranslationEngine = id;
            app.Settings.ApiTranslationEnabled = !string.Equals(id, "none", StringComparison.OrdinalIgnoreCase);
            app.SaveSettings();
            app.SyncTranslationEngine();
            RefreshKeySection(id);
            if (app.Settings.ApiTranslationEnabled)
                _ = app.Coordinator.RetranslateCurrentAsync();
            onAppearanceOrLayoutChanged();
        }));
        engineCard.AddView(Label(ctx, "歌曲没有自带译文时，可选择在线翻译服务。", 13, TextMuted));

        RefreshKeySection(activeEngine);
        engineCard.AddView(keySection);
        page.AddView(engineCard);

        return page;
    }

    // ════════════════════════════════════════════════════════════════
    // L2-4：诊断与日志
    // ════════════════════════════════════════════════════════════════
    private static LinearLayout BuildDiagnosticsPage(Activity ctx, LyrxApp app)
    {
        var page = new LinearLayout(ctx) { Orientation = global::Android.Widget.Orientation.Vertical };
        page.AddView(CreateGroupHeader(ctx, "播放同步"));
        var card = CreateSection(ctx);

        var (timingToggle, _) = CreateToggleSwitch(ctx, app.Settings.TimingDiagnosticsEnabled, val =>
        {
            app.Settings.TimingDiagnosticsEnabled = val;
            app.NowPlaying.TimingDiagnostics = val;
            app.SaveSettings();
        });
        card.AddView(CreateSettingRow(
            ctx,
            "记录同步诊断日志",
            "记录播放进度和歌词时间，用于排查延迟与跳行",
            timingToggle));

        card.AddView(MakeHairline(ctx, 12));

        card.AddView(CreateGroupHeader(ctx, "运行日志", 10));
        var logRow = new LinearLayout(ctx) { Orientation = global::Android.Widget.Orientation.Horizontal };
        logRow.SetGravity(GravityFlags.CenterVertical);
        var logHint = new TextView(ctx) { Text = "日志文件：lyrx.log", Ellipsize = TextUtils.TruncateAt.Middle };
        logHint.SetMaxLines(1);
        logHint.SetTextColor(TextMuted);
        logHint.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 12.5f);
        UiHelpers.SetFontWeight(logHint, UiHelpers.FontWeightRegular);
        logRow.AddView(logHint, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f)
        {
            RightMargin = UiHelpers.Dp(ctx, 8),
        });
        var shareBtn = CreateDarkButton(ctx, "分享最近日志", TextPrimary, () => ShareRecentLogs(ctx), horizontalPadDp: 14, fontWeight: UiHelpers.FontWeightSemiBold, radiusDp: 9);
        logRow.AddView(shareBtn, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, UiHelpers.Dp(ctx, 34)));
        card.AddView(logRow);

        page.AddView(card);
        return page;
    }

    // ════════════════════════════════════════════════════════════════
    // 悬浮预览与通用设置控件
    // ════════════════════════════════════════════════════════════════
    private static (FrameLayout Card, Action Refresh) BuildDesktopPreviewCard(Activity ctx, LyrxApp app)
    {
        var card = new FrameLayout(ctx);
        card.AddView(Artwork(ctx, 8, dim: true), new FrameLayout.LayoutParams(Fill, Fill));
        var panel = new LinearLayout(ctx) { Orientation = global::Android.Widget.Orientation.Vertical };
        var pad = UiHelpers.Dp(ctx, 7);
        panel.SetPadding(pad, pad, pad, pad);
        card.AddView(panel, new FrameLayout.LayoutParams(Wrap, Wrap, GravityFlags.Center));
        var main = new StatusBarLyricsView(ctx);
        var sub = new StatusBarLyricsView(ctx);
        panel.AddView(main, new LinearLayout.LayoutParams(Wrap, Wrap) { Gravity = GravityFlags.CenterHorizontal });
        panel.AddView(sub, new LinearLayout.LayoutParams(Wrap, Wrap) { Gravity = GravityFlags.CenterHorizontal });
        void Refresh()
        {
            var style = app.Settings.DesktopStyle;
            panel.Alpha = style.Opacity / 100f;
            panel.Background = style.Capsule ? UiHelpers.RoundedRect(ctx, Color.Argb(200, 20, 21, 25), 18) : null;
            main.ApplyRowStyle(style.FontSp, style, false);
            main.ShowSample("风把夜色吹向街口", style.Karaoke);
            sub.ApplyRowStyle(style.FontSizes.Translation, style, true);
            sub.ShowSample("Wind carries dusk to the corner", false);
            sub.Visibility = (style.ShowTranslation ?? app.Settings.ShowTranslation) ? ViewStates.Visible : ViewStates.Gone;
        }
        return (card, Refresh);
    }

    private static LinearLayout CreateSegmentedControl(
        Context ctx,
        IReadOnlyList<(string Id, string Label)> items,
        string initialId,
        Action<string> onSelected, bool desktopModes = false)
    {
        var track = new LinearLayout(ctx)
        {
            Orientation = global::Android.Widget.Orientation.Horizontal,
            Background = UiHelpers.RoundedRect(ctx, BgSegTrack, 7),
        };
        var pad = UiHelpers.Dp(ctx, 3);
        track.SetPadding(pad, pad, pad, pad);

        var buttons = new List<(string Id, LinearLayout Cell, TextView View)>();
        var currentId = initialId;

        void RefreshVisuals()
        {
            foreach (var (id, cell, tv) in buttons)
            {
                var active = string.Equals(id, currentId, StringComparison.OrdinalIgnoreCase);
                cell.Selected = active;
                cell.Background = active ? UiHelpers.RoundedRect(ctx, BgSegActive, 5) : null;
                tv.SetTextColor(active ? TextPrimary : TextMuted);
                UiHelpers.SetFontWeight(tv, active ? UiHelpers.FontWeightSemiBold : UiHelpers.FontWeightRegular);
            }
        }

        for (var i = 0; i < items.Count; i++)
        {
            var (id, label) = items[i];
            var tv = new TextView(ctx)
            {
                Text = label,
                Gravity = GravityFlags.Center,
                Clickable = true,
            };
            tv.SetMaxLines(1);
            tv.SetIncludeFontPadding(false);
            tv.SetTextSize(global::Android.Util.ComplexUnitType.Sp, desktopModes ? 13f : 14f);
            tv.Clickable = false;
            var cell = new LinearLayout(ctx) { Orientation = global::Android.Widget.Orientation.Vertical,
                ContentDescription = label, Focusable = true };
            cell.SetGravity(GravityFlags.Center);
            if (desktopModes)
            {
                var kind = i switch { 0 => ClassicIconKind.FloatMode, 1 => ClassicIconKind.SmartMode, _ => ClassicIconKind.BarMode };
                cell.AddView(Glyph(ctx, kind, TextPrimary), new LinearLayout.LayoutParams(
                    UiHelpers.Dp(ctx, 25), UiHelpers.Dp(ctx, 25)) { BottomMargin = UiHelpers.Dp(ctx, 4) });
            }
            cell.AddView(tv, new LinearLayout.LayoutParams(Fill, Wrap));
            cell.Click += (_, _) =>
            {
                if (string.Equals(currentId, id, StringComparison.OrdinalIgnoreCase)) return;
                currentId = id;
                RefreshVisuals();
                onSelected(id);
            };
            buttons.Add((id, cell, tv));
            var lp = new LinearLayout.LayoutParams(0, UiHelpers.Dp(ctx, desktopModes ? 64 : 38), 1f);
            if (i < items.Count - 1) lp.RightMargin = UiHelpers.Dp(ctx, 3);
            track.AddView(cell, lp);
        }

        RefreshVisuals();
        return track;
    }

    private static (LinearLayout Row, TextView Subtitle) CreateNavSummaryRow(
        Context ctx,
        string title,
        string initialSummary,
        Action onClick)
    {
        var row = new LinearLayout(ctx)
        {
            Orientation = global::Android.Widget.Orientation.Horizontal,
            Clickable = true,
        };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetMinimumHeight(UiHelpers.Dp(ctx, 66));
        row.SetPadding(0, UiHelpers.Dp(ctx, 9), 0, UiHelpers.Dp(ctx, 9));
        ClassicIconKind? icon = title switch
        {
            "应用内歌词" => ClassicIconKind.LyricsLines,
            "音源与同步" => ClassicIconKind.Waveform,
            "歌词来源" => ClassicIconKind.Search,
            "双语与翻译" => ClassicIconKind.Translate,
            "诊断与日志" => ClassicIconKind.Pulse,
            _ => null,
        };
        if (icon is { } kind)
            row.AddView(Glyph(ctx, kind, TextPrimary), new LinearLayout.LayoutParams(
                UiHelpers.Dp(ctx, 23), UiHelpers.Dp(ctx, 23)) { RightMargin = UiHelpers.Dp(ctx, 14) });

        var left = new LinearLayout(ctx) { Orientation = global::Android.Widget.Orientation.Vertical };
        var titleTv = new TextView(ctx) { Text = title };
        titleTv.SetTextColor(TextPrimary);
        titleTv.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 15.5f);
        UiHelpers.SetFontWeight(titleTv, title == "桌面歌词" ? UiHelpers.FontWeightBold : UiHelpers.FontWeightRegular);
        left.AddView(titleTv);

        var subTv = new TextView(ctx)
        {
            Text = initialSummary,
            Ellipsize = TextUtils.TruncateAt.End,
        };
        subTv.SetMaxLines(1);
        subTv.SetTextColor(TextMuted);
        subTv.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 12f);
        UiHelpers.SetFontWeight(subTv, UiHelpers.FontWeightRegular);
        left.AddView(subTv, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = UiHelpers.Dp(ctx, 2),
        });

        row.AddView(left, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f)
        {
            RightMargin = UiHelpers.Dp(ctx, 8),
        });

        var chevron = new TextView(ctx) { Text = "›" };
        chevron.SetTextColor(TextSubtle);
        chevron.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 20f);
        UiHelpers.SetFontWeight(chevron, UiHelpers.FontWeightRegular);
        row.AddView(chevron);

        row.Click += (_, _) => onClick();
        return (row, subTv);
    }

    private static TextView CreateActionRowButton(Context ctx, string label, Color textColor, Action onClick)
    {
        var tv = new TextView(ctx)
        {
            Text = label,
            Gravity = GravityFlags.CenterVertical | GravityFlags.Left,
            Clickable = true,
        };
        tv.SetTextColor(textColor);
        tv.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 15f);
        UiHelpers.SetFontWeight(tv, UiHelpers.FontWeightSemiBold);
        tv.SetPadding(0, UiHelpers.Dp(ctx, 12), 0, UiHelpers.Dp(ctx, 12));
        tv.SetMinimumHeight(UiHelpers.Dp(ctx, 50));
        tv.Click += (_, _) => onClick();
        return tv;
    }

    private static TextView CreateGroupHeader(Context ctx, string title, int topMarginDp = 0)
    {
        var tv = new TextView(ctx) { Text = title };
        var small = title == "更多设置";
        tv.SetTextColor(small ? TextMuted : TextPrimary);
        tv.SetTextSize(global::Android.Util.ComplexUnitType.Sp, small ? 13 : 18);
        UiHelpers.SetFontWeight(tv, small ? UiHelpers.FontWeightRegular : UiHelpers.FontWeightBold);
        tv.LayoutParameters = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = UiHelpers.Dp(ctx, topMarginDp),
            BottomMargin = UiHelpers.Dp(ctx, 8),
        };
        return tv;
    }

    private static TextView CreateSubLabel(Context ctx, string text)
    {
        var tv = new TextView(ctx) { Text = text };
        tv.SetTextColor(TextPrimary);
        tv.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 15f);
        UiHelpers.SetFontWeight(tv, UiHelpers.FontWeightSemiBold);
        tv.LayoutParameters = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = UiHelpers.Dp(ctx, 8),
        };
        return tv;
    }

    private static LinearLayout CreateSection(Context ctx, int verticalPadDp = 6)
    {
        var card = new LinearLayout(ctx)
        {
            Orientation = global::Android.Widget.Orientation.Vertical,
        };
        var vPad = UiHelpers.Dp(ctx, verticalPadDp);
        card.SetPadding(0, vPad, 0, vPad);
        card.LayoutParameters = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = UiHelpers.Dp(ctx, 10),
        };
        return card;
    }

    private static View MakeHairline(Context ctx, float verticalMarginDp)
    {
        var line = new View(ctx);
        line.SetBackgroundColor(BorderSubtle);
        var marginPx = UiHelpers.Dp(ctx, verticalMarginDp);
        line.LayoutParameters = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, Math.Max(1, UiHelpers.Dp(ctx, 0.8f)))
        {
            TopMargin = marginPx,
            BottomMargin = marginPx,
        };
        return line;
    }

    private static LinearLayout CreateSettingRow(
        Context ctx,
        string title,
        string? subtitle,
        View rightControl,
        bool wrapRightWidth = false)
    {
        var row = new LinearLayout(ctx) { Orientation = global::Android.Widget.Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);

        row.SetMinimumHeight(UiHelpers.Dp(ctx, subtitle == null ? 46 : 54));
        if (rightControl is FrameLayout toggle && toggle.Clickable)
        {
            toggle.ContentDescription ??= title;
            row.Click += (_, _) => { if (toggle.Enabled) toggle.PerformClick(); };
        }

        var leftCol = new LinearLayout(ctx) { Orientation = global::Android.Widget.Orientation.Vertical };
        var titleTv = new TextView(ctx) { Text = title };
        titleTv.SetTextColor(TextPrimary);
        titleTv.SetTextSize(global::Android.Util.ComplexUnitType.Sp, title == "桌面歌词" ? 19 : 15.5f);
        UiHelpers.SetFontWeight(titleTv, title == "桌面歌词" ? UiHelpers.FontWeightBold : UiHelpers.FontWeightRegular);
        leftCol.AddView(titleTv);

        if (!string.IsNullOrEmpty(subtitle))
        {
            var subTv = new TextView(ctx) { Text = subtitle };
            subTv.SetTextColor(TextMuted);
            subTv.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 12.5f);
            UiHelpers.SetFontWeight(subTv, UiHelpers.FontWeightRegular);
            subTv.SetLineSpacing(0f, 1.18f);
            leftCol.AddView(subTv, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
            {
                TopMargin = UiHelpers.Dp(ctx, 2),
            });
        }

        row.AddView(leftCol, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f)
        {
            RightMargin = UiHelpers.Dp(ctx, 12),
        });

        if (rightControl.LayoutParameters is not null)
            row.AddView(rightControl);
        else if (wrapRightWidth)
            row.AddView(rightControl, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        else
            row.AddView(rightControl);

        return row;
    }

    private static (FrameLayout View, Action<bool> SetChecked) CreateToggleSwitch(
        Context ctx,
        bool initial,
        Action<bool> onChanged)
    {
        var isChecked = initial;
        var w = UiHelpers.Dp(ctx, 41);
        var h = UiHelpers.Dp(ctx, 24);
        var thumbSize = UiHelpers.Dp(ctx, 18);
        var inset = UiHelpers.Dp(ctx, 3);
        var travelPx = w - thumbSize - inset * 2;

        var trackDrawable = UiHelpers.RoundedRect(ctx, isChecked ? AccentGreen : SwitchOff, 12);
        var host = new FrameLayout(ctx)
        {
            Background = trackDrawable,
            Selected = isChecked,
            Clickable = true,
            LayoutParameters = new LinearLayout.LayoutParams(w, h),
        };

        var thumb = new View(ctx)
        {
            Background = UiHelpers.RoundedRect(ctx, BgWindow, 9),
            TranslationX = isChecked ? travelPx : 0f,
        };
        host.AddView(thumb, new FrameLayout.LayoutParams(thumbSize, thumbSize)
        {
            Gravity = GravityFlags.CenterVertical | GravityFlags.Start,
            LeftMargin = inset,
        });

        void ApplyState(bool next, bool animate)
        {
            isChecked = next;
            host.Selected = next;
            trackDrawable.SetColor((isChecked ? AccentGreen : SwitchOff).ToArgb());
            var targetX = isChecked ? travelPx : 0f;
            if (animate)
            {
                thumb.Animate()?.TranslationX(targetX)?.SetDuration(150)?.Start();
            }
            else
            {
                thumb.Animate()?.Cancel();
                thumb.TranslationX = targetX;
            }
        }

        host.Click += (_, _) =>
        {
            if (!host.Enabled) return;
            var next = !isChecked;
            ApplyState(next, animate: true);
            onChanged(next);
        };

        return (host, next => ApplyState(next, animate: false));
    }

    private static Button CreateDarkButton(
        Context ctx,
        string label,
        Color textColor,
        Action onClick,
        int horizontalPadDp = 12,
        int fontWeight = UiHelpers.FontWeightRegular,
        float fontSizeSp = 12f,
        bool tabular = false,
        float radiusDp = 8f)
    {
        var btn = new Button(ctx)
        {
            Text = label,
            Background = UiHelpers.RoundedRect(ctx, BgWindow, radiusDp, BorderPopup, 1f),
            Gravity = GravityFlags.Center,
        };
        btn.SetAllCaps(false);
        btn.SetIncludeFontPadding(false);
        btn.SetTextColor(textColor);
        btn.SetTextSize(global::Android.Util.ComplexUnitType.Sp, fontSizeSp);
        UiHelpers.SetFontWeight(btn, fontWeight);
        if (tabular) UiHelpers.SetTabularNumerals(btn);
        var hPad = UiHelpers.Dp(ctx, horizontalPadDp);
        btn.SetPadding(hPad, 0, hPad, 0);
        btn.SetMinHeight(0);
        btn.SetMinimumHeight(0);
        btn.SetMinWidth(0);
        btn.SetMinimumWidth(0);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private static EditText CreateDarkEditText(Context ctx, string hint, bool isSecret)
    {
        var edit = new EditText(ctx)
        {
            Hint = hint,
            Background = UiHelpers.RoundedRect(ctx, BgElevated, 10, BorderSubtle, 1f),
            InputType = isSecret
                ? InputTypes.ClassText | InputTypes.TextVariationPassword
                : InputTypes.ClassText,
        };
        edit.SetSingleLine(true);
        edit.SetTextColor(TextPrimary);
        edit.SetHintTextColor(TextSubtle);
        edit.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 12.5f);
        UiHelpers.SetFontWeight(edit, UiHelpers.FontWeightRegular);
        edit.SetPadding(UiHelpers.Dp(ctx, 12), 0, UiHelpers.Dp(ctx, 12), 0);
        return edit;
    }

    private static string ResolvePresetShortName(string? presetId)
    {
        if (string.Equals(presetId, "black", StringComparison.OrdinalIgnoreCase)) presetId = "midnight";
        foreach (var preset in LyricsPalette.ThemePresets)
        {
            if (string.Equals(preset.Id, presetId, StringComparison.OrdinalIgnoreCase))
            {
                if (ReadingPalettePreview.IsSelected(preset.Id)) return "封面取色（预览）";
                if (preset.IsDynamic) return "原版动态取色";
                return preset.Label.Split('（')[0];
            }
        }
        return "原版动态取色";
    }

    private static string FormatSignedSeconds(double value) =>
        Math.Abs(value) < 0.005 ? "0.0s" : $"{value:+0.0;-0.0;0.0}s";

    // Some Android versions already inset the dialog below the cutout.
    private static void ApplySafeTop(Activity activity, View root, bool calibrating)
    {
        if (!root.IsAttachedToWindow) return;
        var safe = ResolveTopSafeInset(activity);
        if (calibrating) safe = StatusBarTopInset(activity, safe);
        var location = new int[2];
        root.GetLocationOnScreen(location);
        root.SetPadding(0, Math.Max(0, safe - location[1]), 0, 0);
    }

    private static int ResolveTopSafeInset(Activity activity)
    {
        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(28))
            {
                var cutout = activity.Window?.DecorView?.RootWindowInsets?.DisplayCutout;
                if (cutout is not null && cutout.SafeInsetTop > 0)
                    return cutout.SafeInsetTop;
            }
        }
        catch
        {
            // 忽略旧版 ROM 刘海读取异常
        }
        return UiHelpers.Dp(activity, 8);
    }

    private static void ExportCurrentLrc(Activity ctx, LyrxApp app)
    {
        var track = app.NowPlaying.CurrentTrack;
        var lyrics = app.Coordinator.LyricsFor(track);
        if (track is null || lyrics is null || lyrics.Lines.Count == 0)
        {
            Toast.MakeText(ctx, "当前暂无可导出的歌词", ToastLength.Short)?.Show();
            return;
        }

        var lrc = lyrics.ToLegacyString(app.Coordinator.TargetLanguage?.ToLowerInvariant());
        try
        {
            var share = new Intent(Intent.ActionSend);
            share.SetType("text/plain");
            share.PutExtra(Intent.ExtraSubject, $"{track.Artist} - {track.Title}.lrc");
            share.PutExtra(Intent.ExtraText, lrc);
            ctx.StartActivity(Intent.CreateChooser(share, $"导出歌词：{track.Title}"));
        }
        catch
        {
            CopyToClipboard(ctx, "LRC", lrc);
            Toast.MakeText(ctx, "已复制 LRC 歌词到剪贴板", ToastLength.Short)?.Show();
        }
    }

    private static void ShareRecentLogs(Activity ctx)
    {
        var lines = AndroidLog.SnapshotRecent();
        if (lines.Count == 0)
        {
            Toast.MakeText(ctx, "暂无可分享的日志记录", ToastLength.Short)?.Show();
            return;
        }

        var text = string.Join('\n', lines);
        try
        {
            var share = new Intent(Intent.ActionSend);
            share.SetType("text/plain");
            share.PutExtra(Intent.ExtraSubject, "Lyrx Android 诊断日志");
            share.PutExtra(Intent.ExtraText, text);
            ctx.StartActivity(Intent.CreateChooser(share, "分享最近日志"));
        }
        catch
        {
            CopyToClipboard(ctx, "LyrxLog", text);
            Toast.MakeText(ctx, "已复制最近诊断日志到剪贴板", ToastLength.Short)?.Show();
        }
    }

    private static void CopyToClipboard(Context ctx, string label, string text)
    {
        if (ctx.GetSystemService(Context.ClipboardService) is global::Android.Content.ClipboardManager cm)
            cm.PrimaryClip = ClipData.NewPlainText(label, text);
    }
}
