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

/// <summary>
/// Spotify 原生分组风格全屏设置页（L1 高频平铺 + L2 轻量二级页）
/// 以及独立剥离的「当前歌曲」Bottom Sheet（L0 曲目上下文层）。
/// </summary>
internal static partial class SettingsSheetDialog
{
    private static readonly Color BgWindow = Color.Rgb(18, 18, 18);          // #121212
    private static readonly Color BgCard = Color.Rgb(25, 25, 27);            // #19191B
    private static readonly Color BgElevated = Color.Rgb(36, 36, 40);        // #242428
    private static readonly Color BgSegTrack = Color.Rgb(32, 32, 36);        // #202024
    private static readonly Color BgSegActive = Color.Rgb(58, 58, 64);       // #3A3A40
    private static readonly Color BgPopup = Color.Rgb(32, 32, 34);           // #202022
    private static readonly Color BorderSubtle = Color.Rgb(42, 42, 46);      // #2A2A2E
    private static readonly Color BorderPopup = Color.Rgb(64, 64, 68);       // #404044
    private static readonly Color TextPrimary = Color.White;
    private static readonly Color TextMuted = Color.Rgb(168, 168, 174);      // #A8A8AE
    private static readonly Color TextSubtle = Color.Rgb(126, 126, 134);     // #7E7E86
    private static readonly Color AccentGreen = Color.Rgb(30, 215, 96);      // #1ED760
    private static readonly Color AccentAmber = Color.Rgb(255, 196, 96);     // #FFC460
    private static readonly Color SwitchOff = Color.Rgb(66, 66, 72);         // #424248
    private static readonly Color DangerRed = Color.Rgb(255, 118, 126);      // #FF767E

    private enum SubPage
    {
        Home,
        StatusBar,
        AudioAndSync,
        Sources,
        Translation,
        Diagnostics,
    }

    private static readonly (string Id, string Title, string Description)[] SourceDefinitions =
    [
        ("netease", "网易云音乐 (NetEase)", "官方时间轴歌词，内置优质中译"),
        ("qqmusic", "QQ 音乐 (QQMusic)", "官方时间轴歌词，内置双语翻译"),
        ("kugou", "酷狗音乐 (Kugou)", "海量华语与日韩曲库时间轴歌词"),
        ("lrclib", "LRCLIB (国际开源曲库)", "欧美与全球曲目同步歌词库"),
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
        ("ZH", "简中"),
        ("ZH-HANT", "繁中"),
        ("EN", "EN"),
        ("JA", "日"),
        ("KO", "韩"),
    ];

    private static WeakReference<Dialog>? _activeSettingsDialog;
    internal static bool IsShowing => _activeSettingsDialog?.TryGetTarget(out var dialog) == true && dialog.IsShowing;
    private static WeakReference<Dialog>? _activeTrackDialog;

    public static void RefreshWindowBounds(Activity activity)
    {
        if (_activeSettingsDialog is not null && _activeSettingsDialog.TryGetTarget(out var settingsDialog) && settingsDialog.IsShowing)
        {
            settingsDialog.Window?.SetLayout(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);
        }

        if (_activeTrackDialog is not null && _activeTrackDialog.TryGetTarget(out var trackDialog) && trackDialog.IsShowing)
        {
            var width = ComputeBottomSheetWidth(activity);
            trackDialog.Window?.SetLayout(width, ViewGroup.LayoutParams.WrapContent);
        }
    }

    private static int ComputeBottomSheetWidth(Activity activity)
    {
        var dm = activity.Resources?.DisplayMetrics;
        var screenW = dm?.WidthPixels ?? 1080;
        var isWide = screenW > (dm?.HeightPixels ?? 2200) || UiHelpers.IsTabletLayout(activity);
        return isWide
            ? Math.Min(UiHelpers.Dp(activity, 520), (int)(screenW * 0.86))
            : ViewGroup.LayoutParams.MatchParent;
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
        _activeSettingsDialog = new WeakReference<Dialog>(dialog);

        var root = new LinearLayout(activity)
        {
            Orientation = global::Android.Widget.Orientation.Vertical,
        };
        root.SetBackgroundColor(BgWindow);

        // 安全区顶部留白（避开状态栏/刘海）
        var topSafePad = ResolveTopSafeInset(activity);
        root.SetPadding(0, topSafePad, 0, 0);

        var calibration = new FrameLayout(activity) { Visibility = ViewStates.Gone };
        root.AddView(calibration, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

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

        var backBtn = UiHelpers.IconButton(
            activity,
            ClassicIconKind.ArrowLeft,
            TextPrimary,
            () =>
            {
                if (currentPage != SubPage.Home)
                    navigateTo?.Invoke(SubPage.Home);
                else
                    dialog.Dismiss();
            },
            sizeDp: 40,
            iconFraction: 0.54f);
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

        // 右上角「● 当前歌曲」直达胶囊（仅在首页显示）
        var trackPill = BuildCurrentTrackPill(activity, app, () =>
            ShowCurrentTrack(activity, onAppearanceOrLayoutChanged));
        topBar.AddView(trackPill, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, UiHelpers.Dp(activity, 30)));

        root.AddView(topBar, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiHelpers.Dp(activity, 52)));
        root.AddView(MakeHairline(activity, 0));

        // ── 内容滚动区（大屏居中限宽 640dp）──
        var scroll = new ScrollView(activity)
        {
            VerticalScrollBarEnabled = false,
            FillViewport = true,
        };
        scroll.SetBackgroundColor(BgWindow);

        var centerWrapper = new FrameLayout(activity);
        var pageHost = new FrameLayout(activity);
        var hPad = UiHelpers.Dp(activity, 16);
        pageHost.SetPadding(hPad, UiHelpers.Dp(activity, 14), hPad, UiHelpers.Dp(activity, 32));

        var maxW = UiHelpers.Dp(activity, 640);
        var screenW = activity.Resources?.DisplayMetrics?.WidthPixels ?? 1080;
        var hostWidth = screenW > maxW ? maxW : ViewGroup.LayoutParams.MatchParent;
        centerWrapper.AddView(pageHost, new FrameLayout.LayoutParams(
            hostWidth, ViewGroup.LayoutParams.WrapContent, GravityFlags.CenterHorizontal));
        scroll.AddView(centerWrapper, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        root.AddView(scroll, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, 0, 1f));

        // 构建首页与二级设置页
        Action? refreshHomeSummaries = null;
        Action? refreshDesktopPreview = null;

        var homeView = BuildHomePage(
            activity,
            app,
            dialog,
            onAppearanceOrLayoutChanged,
            onDesktopLyricsChanged,
            onOrientationChanged,
            sub => navigateTo?.Invoke(sub),
            out refreshHomeSummaries,
            out refreshDesktopPreview);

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
            [SubPage.StatusBar] = BuildStatusBarPage(activity, app, calibration),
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
            var calibrating = target == SubPage.StatusBar;
            calibration.Visibility = calibrating ? ViewStates.Visible : ViewStates.Gone;
            root.SetPadding(0, calibrating ? StatusBarTopInset(activity, topSafePad) : topSafePad, 0, 0);
            foreach (var (key, view) in pages)
            {
                view.Visibility = key == target ? ViewStates.Visible : ViewStates.Gone;
            }

            titleTv.Text = target switch
            {
                SubPage.StatusBar => "状态栏歌词",
                SubPage.AudioAndSync => "音源监听与全局同步",
                SubPage.Sources => "歌词搜索源",
                SubPage.Translation => "双语与翻译",
                SubPage.Diagnostics => "诊断与日志",
                _ => "设置",
            };
            trackPill.Visibility = target == SubPage.Home ? ViewStates.Visible : ViewStates.Gone;

            if (target == SubPage.Home)
            {
                refreshHomeSummaries?.Invoke();
                refreshDesktopPreview?.Invoke();
            }

            scroll.ScrollTo(0, 0);
        };

        // 拦截系统返回键：二级页先回首页，首页才关闭弹窗
        dialog.KeyPress += (_, e) =>
        {
            if (e.KeyCode == Keycode.Back && e.Event?.Action == KeyEventActions.Up)
            {
                if (currentPage != SubPage.Home)
                {
                    navigateTo(SubPage.Home);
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
    // L0：独立「当前歌曲」Bottom Sheet（主界面与设置页均可直达）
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
        var dialog = new Dialog(activity);
        dialog.RequestWindowFeature((int)WindowFeatures.NoTitle);
        _activeTrackDialog = new WeakReference<Dialog>(dialog);

        var sheet = new LinearLayout(activity)
        {
            Orientation = global::Android.Widget.Orientation.Vertical,
        };
        var sheetBg = new GradientDrawable();
        sheetBg.SetColor(Color.Rgb(22, 22, 24).ToArgb());
        var topRadius = UiHelpers.Dp(activity, 24);
        sheetBg.SetCornerRadii([topRadius, topRadius, topRadius, topRadius, 0, 0, 0, 0]);
        sheetBg.SetStroke(Math.Max(1, UiHelpers.Dp(activity, 1)), ColorStateList.ValueOf(BorderSubtle));
        sheet.Background = sheetBg;
        sheet.SetPadding(
            UiHelpers.Dp(activity, 16),
            UiHelpers.Dp(activity, 10),
            UiHelpers.Dp(activity, 16),
            UiHelpers.Dp(activity, 20));

        // 顶部拖拽条
        var grabber = new View(activity)
        {
            Background = UiHelpers.RoundedRect(activity, Color.Rgb(72, 72, 78), 2),
        };
        sheet.AddView(grabber, new LinearLayout.LayoutParams(UiHelpers.Dp(activity, 38), UiHelpers.Dp(activity, 4))
        {
            Gravity = GravityFlags.CenterHorizontal,
            BottomMargin = UiHelpers.Dp(activity, 12),
        });

        // 标题栏
        var headerRow = new LinearLayout(activity) { Orientation = global::Android.Widget.Orientation.Horizontal };
        headerRow.SetGravity(GravityFlags.CenterVertical);
        var sheetTitle = new TextView(activity) { Text = "当前歌曲" };
        sheetTitle.SetTextColor(TextPrimary);
        sheetTitle.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 16f);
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

        var closeBtn = UiHelpers.IconButton(activity, ClassicIconKind.Close, TextMuted, () => dialog.Dismiss(), sizeDp: 32, iconFraction: 0.48f, circleBackground: BgElevated);
        headerRow.AddView(closeBtn, new LinearLayout.LayoutParams(UiHelpers.Dp(activity, 32), UiHelpers.Dp(activity, 32)));
        sheet.AddView(headerRow, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = UiHelpers.Dp(activity, 12),
        });

        // 曲目与状态卡
        var infoCard = CreateCard(activity);
        var trackTitleTv = new TextView(activity) { Ellipsize = TextUtils.TruncateAt.End };
        trackTitleTv.SetMaxLines(1);
        trackTitleTv.SetTextColor(TextPrimary);
        trackTitleTv.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 14.5f);
        UiHelpers.SetFontWeight(trackTitleTv, UiHelpers.FontWeightBold);

        var trackStatusTv = new TextView(activity);
        trackStatusTv.SetTextColor(TextMuted);
        trackStatusTv.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 12f);
        UiHelpers.SetFontWeight(trackStatusTv, UiHelpers.FontWeightRegular);
        trackStatusTv.SetLineSpacing(0f, 1.25f);

        infoCard.AddView(trackTitleTv, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = UiHelpers.Dp(activity, 4),
        });
        infoCard.AddView(trackStatusTv);
        sheet.AddView(infoCard);

        // 仅此曲时间偏移卡（与全局偏移彻底隔离）
        var offsetCard = CreateCard(activity);
        var offsetTopRow = new LinearLayout(activity) { Orientation = global::Android.Widget.Orientation.Horizontal };
        offsetTopRow.SetGravity(GravityFlags.CenterVertical);
        var offsetTitle = new TextView(activity) { Text = "仅此曲时间偏移" };
        offsetTitle.SetTextColor(TextPrimary);
        offsetTitle.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 13.5f);
        UiHelpers.SetFontWeight(offsetTitle, UiHelpers.FontWeightSemiBold);
        offsetTopRow.AddView(offsetTitle, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        var offsetBadge = new TextView(activity);
        offsetBadge.SetTextColor(AccentGreen);
        offsetBadge.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 12.5f);
        UiHelpers.SetFontWeight(offsetBadge, UiHelpers.FontWeightBold);
        UiHelpers.SetTabularNumerals(offsetBadge);
        offsetBadge.Background = UiHelpers.RoundedRect(activity, Color.Rgb(24, 46, 32), 7);
        offsetBadge.SetPadding(UiHelpers.Dp(activity, 8), UiHelpers.Dp(activity, 3), UiHelpers.Dp(activity, 8), UiHelpers.Dp(activity, 3));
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

            trackTitleTv.Text = hasTrack ? $"{t!.Title} — {t.Artist}" : "当前未检测到播放曲目";
            trackStatusTv.Text = hasTrack
                ? app.GetTrackStatusSummary()
                : "请在音乐 App 开始播放后，再调整单曲偏移或执行歌词操作。";

            var trackVal = hasTrack ? app.Coordinator.TrackOffsetSeconds : 0.0;
            var globalVal = app.Settings.ManualOffsetSeconds;
            offsetBadge.Text = FormatSignedSeconds(trackVal);
            offsetBadge.Alpha = hasTrack ? 1f : 0.45f;

            offsetFootnote.Text = hasTrack
                ? $"已叠加全局偏移 {FormatSignedSeconds(globalVal)}（总计 {FormatSignedSeconds(trackVal + globalVal)}）"
                : $"当前无播放曲目，单曲偏移已锁定；全局偏移（{FormatSignedSeconds(globalVal)}）请前往 设置 → 音源监听与全局同步。";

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
            var lp = new LinearLayout.LayoutParams(0, UiHelpers.Dp(activity, 36), 1f);
            if (i < steps.Length - 1) lp.RightMargin = UiHelpers.Dp(activity, 6);
            stepRow.AddView(btn, lp);
        }
        offsetCard.AddView(stepRow, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = UiHelpers.Dp(activity, 8),
        });
        offsetCard.AddView(offsetFootnote);
        sheet.AddView(offsetCard);

        // 单曲操作卡
        var opsCard = CreateCard(activity, verticalPadDp: 4);
        opsCard.AddView(reloadBtn);
        opsCard.AddView(MakeHairline(activity, 0));
        opsCard.AddView(exportBtn);
        opsCard.AddView(MakeHairline(activity, 0));
        opsCard.AddView(wrongBtn);
        sheet.AddView(opsCard);

        RefreshTrackData();

        dialog.SetContentView(sheet);
        if (dialog.Window is { } win)
        {
            win.SetBackgroundDrawable(new ColorDrawable(Color.Transparent));
            win.SetGravity(GravityFlags.Bottom | GravityFlags.CenterHorizontal);
            win.SetLayout(ComputeBottomSheetWidth(activity), ViewGroup.LayoutParams.WrapContent);
            win.SetDimAmount(0.58f);
        }
        UiHelpers.HideStatusBar(dialog.Window, hideNavigationBar: app.Settings.HideNavigationBar);
        dialog.SetCanceledOnTouchOutside(true);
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
        Action<bool> onDesktopLyricsChanged,
        Action? onOrientationChanged,
        Action<SubPage> openSubPage,
        out Action refreshSummaries,
        out Action refreshDesktopPreview)
    {
        var page = new LinearLayout(ctx) { Orientation = global::Android.Widget.Orientation.Vertical };

        var (floating, updatePreviewCard) = BuildFloatingLyrics(ctx, app, dialog,
            onDesktopLyricsChanged, () => openSubPage(SubPage.StatusBar));
        page.AddView(floating);

        // ── 分组 2：显示与沉浸（首屏直达，消灭下拉框）──
        page.AddView(CreateGroupHeader(ctx, "显示与沉浸", topMarginDp: 8));
        var displayCard = CreateCard(ctx);

        // 背景配色色块条
        var currentPresetId = app.Settings.BackgroundMode?.Equals("black", StringComparison.OrdinalIgnoreCase) == true
            ? "midnight"
            : string.IsNullOrWhiteSpace(app.Settings.BackgroundMode)
                ? "dynamic"
                : app.Settings.BackgroundMode;

        var themeHeaderRow = new LinearLayout(ctx) { Orientation = global::Android.Widget.Orientation.Horizontal };
        themeHeaderRow.SetGravity(GravityFlags.CenterVertical);
        var themeTitle = new TextView(ctx) { Text = "背景配色" };
        themeTitle.SetTextColor(TextPrimary);
        themeTitle.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 13.5f);
        UiHelpers.SetFontWeight(themeTitle, UiHelpers.FontWeightSemiBold);
        themeHeaderRow.AddView(themeTitle, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        var themeActiveLabel = new TextView(ctx) { Text = ResolvePresetShortName(currentPresetId) };
        themeActiveLabel.SetTextColor(TextMuted);
        themeActiveLabel.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 12f);
        UiHelpers.SetFontWeight(themeActiveLabel, UiHelpers.FontWeightRegular);
        themeHeaderRow.AddView(themeActiveLabel);
        displayCard.AddView(themeHeaderRow, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = UiHelpers.Dp(ctx, 10),
        });

        var swatchStrip = BuildHorizontalSwatchStrip(ctx, currentPresetId, presetId =>
        {
            app.Settings.BackgroundMode = presetId;
            app.SaveSettings();
            themeActiveLabel.Text = ResolvePresetShortName(presetId);
            onAppearanceOrLayoutChanged();
        });
        displayCard.AddView(swatchStrip, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        displayCard.AddView(MakeHairline(ctx, 12));

        // 歌词行距（三段胶囊）
        displayCard.AddView(CreateSubLabel(ctx, "歌词行距"));
        var spacingSeg = CreateSegmentedControl(ctx, SpacingModes, app.Settings.LyricsLineSpacing, id =>
        {
            app.Settings.LyricsLineSpacing = id;
            app.SaveSettings();
            onAppearanceOrLayoutChanged();
        });
        displayCard.AddView(spacingSeg, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        displayCard.AddView(MakeHairline(ctx, 12));

        // 逐词高亮
        var (karaokeToggle, _) = CreateToggleSwitch(ctx, app.Settings.CharacterKaraoke, val =>
        {
            app.Settings.CharacterKaraoke = val;
            app.SaveSettings();
            onAppearanceOrLayoutChanged();
        });
        displayCard.AddView(CreateSettingRow(
            ctx,
            "逐词高亮",
            "支持逐字时间轴时显示平滑卡拉 OK 推进",
            karaokeToggle));

        displayCard.AddView(MakeHairline(ctx, 12));

        // 屏幕方向（四段胶囊）
        var currentOrientation = string.IsNullOrWhiteSpace(app.Settings.OrientationMode)
            ? "sensor"
            : app.Settings.OrientationMode.Trim().ToLowerInvariant();
        if (!OrientationModes.Any(o => o.Id == currentOrientation))
            currentOrientation = "sensor";

        displayCard.AddView(CreateSubLabel(ctx, "屏幕方向"));
        var orientationSeg = CreateSegmentedControl(ctx, OrientationModes, currentOrientation, id =>
        {
            app.Settings.OrientationMode = id;
            app.SaveSettings();
            onOrientationChanged?.Invoke();
        });
        displayCard.AddView(orientationSeg, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        displayCard.AddView(MakeHairline(ctx, 12));

        // 横屏常亮
        var (keepAwakeToggle, _) = CreateToggleSwitch(ctx, app.Settings.KeepScreenOnInLandscape, val =>
        {
            app.Settings.KeepScreenOnInLandscape = val;
            app.SaveSettings();
            onAppearanceOrLayoutChanged();
        });
        displayCard.AddView(CreateSettingRow(
            ctx,
            "横屏保持屏幕常亮",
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
            "隐藏底部导航栏与全面屏手势长条，实现沉浸效果",
            hideNavToggle));

        page.AddView(displayCard);

        // ── 分组 3：音源、词库与翻译（4 个带实时摘要的 L2 入口）──
        page.AddView(CreateGroupHeader(ctx, "音源、词库与翻译", topMarginDp: 8));
        var navCard = CreateCard(ctx, verticalPadDp: 4);

        var (audioRow, audioSubTv) = CreateNavSummaryRow(ctx, "音源监听与全局同步", "", () => openSubPage(SubPage.AudioAndSync));
        var (sourcesRow, sourcesSubTv) = CreateNavSummaryRow(ctx, "歌词搜索源", "", () => openSubPage(SubPage.Sources));
        var (trRow, trSubTv) = CreateNavSummaryRow(ctx, "双语与翻译", "", () => openSubPage(SubPage.Translation));
        var (devRow, devSubTv) = CreateNavSummaryRow(ctx, "诊断与日志", "", () => openSubPage(SubPage.Diagnostics));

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
            var srcLabel = string.Equals(app.Settings.PlaybackSource, "auto", StringComparison.OrdinalIgnoreCase)
                ? "自动识别"
                : app.Settings.PlaybackSource.Split('.').LastOrDefault() ?? app.Settings.PlaybackSource;
            var wlText = app.Settings.PreferredSources.Count > 0 ? $"白名单 {app.Settings.PreferredSources.Count} 个" : "不限应用";
            var permText = app.NowPlaying.HasNotificationAccess() ? "通知已授权" : "待授通知权";
            audioSubTv.Text = $"{srcLabel} · {wlText} · {permText} · 全局 {FormatSignedSeconds(app.Settings.ManualOffsetSeconds)}";

            var enabledCount = app.Settings.EnabledLyricsSources.Count > 0
                ? app.Settings.EnabledLyricsSources.Count
                : SourceDefinitions.Length;
            sourcesSubTv.Text = $"已启用 {enabledCount} / {SourceDefinitions.Length} 个词库";

            var engId = app.Settings.EffectiveTranslationEngine;
            var engShort = TranslationEngines.FirstOrDefault(e => string.Equals(e.Id, engId, StringComparison.OrdinalIgnoreCase)).ShortLabel ?? engId;
            trSubTv.Text = $"{(app.Settings.ShowTranslation ? "已开启" : "已关闭")} · {app.Settings.EffectiveTargetLanguage} · {engShort}";

            devSubTv.Text = $"{(app.Settings.TimingDiagnosticsEnabled ? "采样记录中" : "未开启")} · lyrx.log";
        }

        UpdateSummaries();
        refreshSummaries = UpdateSummaries;
        refreshDesktopPreview = updatePreviewCard;
        return page;
    }

    // ════════════════════════════════════════════════════════════════
    // L2-1：音源监听与全局同步
    // ════════════════════════════════════════════════════════════════
    private static LinearLayout BuildAudioAndSyncPage(
        Activity ctx,
        LyrxApp app,
        Action openNotificationSettings,
        Action onAppearanceOrLayoutChanged)
    {
        var page = new LinearLayout(ctx) { Orientation = global::Android.Widget.Orientation.Vertical };

        // 卡片 1：监听音源与权限
        page.AddView(CreateGroupHeader(ctx, "监听音源与权限"));
        var audioCard = CreateCard(ctx);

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

        audioCard.AddView(CreateSubLabel(ctx, "音源选择"));
        var (sourceDropdown, _) = CreateDarkDropdown(ctx, sourceOptions, app.Settings.PlaybackSource, (_, id) =>
        {
            app.Settings.PlaybackSource = id;
            app.SaveSettings();
            app.NowPlaying.SetSource(app.Settings.PlaybackSource, app.Settings.IncludeBrowsers, app.Settings.PreferredSources);
        });
        audioCard.AddView(sourceDropdown, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiHelpers.Dp(ctx, 38)));

        audioCard.AddView(MakeHairline(ctx, 12));

        var (browserToggle, _) = CreateToggleSwitch(ctx, app.Settings.IncludeBrowsers, val =>
        {
            app.Settings.IncludeBrowsers = val;
            app.SaveSettings();
            app.NowPlaying.SetSource(app.Settings.PlaybackSource, app.Settings.IncludeBrowsers, app.Settings.PreferredSources);
        });
        audioCard.AddView(CreateSettingRow(
            ctx,
            "包含浏览器音频",
            "识别网页版 Spotify、YouTube Music、Bilibili 等媒体",
            browserToggle));

        audioCard.AddView(MakeHairline(ctx, 12));

        var granted = app.NowPlaying.HasNotificationAccess();
        var permBtn = CreateDarkButton(
            ctx,
            granted ? "已授权" : "去开启",
            granted ? AccentGreen : AccentAmber,
            openNotificationSettings,
            horizontalPadDp: 12,
            fontWeight: UiHelpers.FontWeightSemiBold,
            radiusDp: 8);
        audioCard.AddView(CreateSettingRow(
            ctx,
            "系统通知使用权",
            granted ? "已开启，可读取播放器状态与控制进度" : "需在系统设置授权后才能监听正在播放的歌曲",
            permBtn,
            wrapRightWidth: true));
        page.AddView(audioCard);

        // 卡片 2：自动模式偏好白名单
        page.AddView(CreateGroupHeader(ctx, "自动模式偏好白名单", topMarginDp: 8));
        var wlCard = CreateCard(ctx);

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
        page.AddView(CreateGroupHeader(ctx, "同步与全局偏移", topMarginDp: 8));
        var syncCard = CreateCard(ctx);

        syncCard.AddView(CreateSubLabel(ctx, "手动滑动歌词后自动回到当前行"));
        var autoSyncId = app.Settings.AutoSyncSeconds.ToString();
        var autoSyncSeg = CreateSegmentedControl(ctx, AutoSyncOptions, autoSyncId, id =>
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
        var globalTitle = new TextView(ctx) { Text = "全局默认偏移（作用于所有歌曲）" };
        globalTitle.SetTextColor(TextPrimary);
        globalTitle.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 13.5f);
        UiHelpers.SetFontWeight(globalTitle, UiHelpers.FontWeightSemiBold);
        globalHeader.AddView(globalTitle, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        var globalBadge = new TextView(ctx) { Text = FormatSignedSeconds(app.Settings.ManualOffsetSeconds) };
        globalBadge.SetTextColor(AccentGreen);
        globalBadge.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 12.5f);
        UiHelpers.SetFontWeight(globalBadge, UiHelpers.FontWeightBold);
        UiHelpers.SetTabularNumerals(globalBadge);
        globalBadge.Background = UiHelpers.RoundedRect(ctx, Color.Rgb(24, 46, 32), 7);
        globalBadge.SetPadding(UiHelpers.Dp(ctx, 8), UiHelpers.Dp(ctx, 3), UiHelpers.Dp(ctx, 8), UiHelpers.Dp(ctx, 3));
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
            var lp = new LinearLayout.LayoutParams(0, UiHelpers.Dp(ctx, 36), 1f);
            if (i < steps.Length - 1) lp.RightMargin = UiHelpers.Dp(ctx, 6);
            globalStepRow.AddView(btn, lp);
        }
        syncCard.AddView(globalStepRow, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = UiHelpers.Dp(ctx, 6),
        });

        var globalHint = new TextView(ctx) { Text = "单曲微调请点击主界面歌名/封面或设置右上角「当前歌曲」。" };
        globalHint.SetTextColor(TextSubtle);
        globalHint.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 11.5f);
        UiHelpers.SetFontWeight(globalHint, UiHelpers.FontWeightRegular);
        syncCard.AddView(globalHint);
        page.AddView(syncCard);

        return page;
    }

    // ════════════════════════════════════════════════════════════════
    // L2-2：歌词搜索源
    // ════════════════════════════════════════════════════════════════
    private static LinearLayout BuildSourcesPage(Activity ctx, LyrxApp app, Dialog dialog)
    {
        var page = new LinearLayout(ctx) { Orientation = global::Android.Widget.Orientation.Vertical };

        page.AddView(CreateGroupHeader(ctx, "启用与搜索来源"));
        var card = CreateCard(ctx);

        var note = new TextView(ctx)
        {
            Text = "同时搜索所有已启用的歌词源，并按时间轴完整度与曲目匹配度择优返回。",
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
            if (i > 0) card.AddView(MakeHairline(ctx, 11));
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

        var reloadBtn = CreateDarkButton(
            ctx,
            "重新搜索当前歌曲（未找到时保留原歌词）",
            TextPrimary,
            () =>
            {
                app.Coordinator.ReloadCurrentTrackLyrics();
                Toast.MakeText(ctx, "正在按最新词库重新搜索歌词…", ToastLength.Short)?.Show();
                dialog.Dismiss();
            },
            fontWeight: UiHelpers.FontWeightSemiBold,
            fontSizeSp: 13f,
            radiusDp: 12);
        page.AddView(reloadBtn, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiHelpers.Dp(ctx, 44))
        {
            TopMargin = UiHelpers.Dp(ctx, 6),
        });

        return page;
    }

    // ════════════════════════════════════════════════════════════════
    // L2-3：双语与翻译
    // ════════════════════════════════════════════════════════════════
    private static LinearLayout BuildTranslationPage(Activity ctx, LyrxApp app, Action onAppearanceOrLayoutChanged)
    {
        var page = new LinearLayout(ctx) { Orientation = global::Android.Widget.Orientation.Vertical };

        page.AddView(CreateGroupHeader(ctx, "双语译文显示"));
        var displayCard = CreateCard(ctx);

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
            "也可通过主界面底部 文A 按钮随时切换",
            showTrToggle));

        displayCard.AddView(MakeHairline(ctx, 11));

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
            "隐藏非目标语种自带译文（目标语为中文时保留中文自带译文）",
            targetOnlyToggle));

        displayCard.AddView(MakeHairline(ctx, 11));

        var (hideSameToggle, _) = CreateToggleSwitch(ctx, app.Settings.HideSameTranslation, val =>
        {
            app.Settings.HideSameTranslation = val;
            app.SaveSettings();
            onAppearanceOrLayoutChanged();
        });
        displayCard.AddView(CreateSettingRow(
            ctx,
            "隐藏与原文相同的译文",
            "当译文和原文内容完全一致时不重复显示",
            hideSameToggle));
        page.AddView(displayCard);

        // 卡片 2：目标语言与翻译引擎
        page.AddView(CreateGroupHeader(ctx, "目标语言与翻译引擎", topMarginDp: 8));
        var engineCard = CreateCard(ctx);

        var rawLang = app.Settings.EffectiveTargetLanguage;
        var currentLang = rawLang.StartsWith("EN", StringComparison.OrdinalIgnoreCase) ? "EN" : rawLang;
        if (!TargetLanguages.Any(t => string.Equals(t.Id, currentLang, StringComparison.OrdinalIgnoreCase)))
            currentLang = "ZH";

        engineCard.AddView(CreateSubLabel(ctx, "目标语言"));
        var langSeg = CreateSegmentedControl(ctx, TargetLanguages, currentLang, id =>
        {
            app.Settings.TargetLanguage = id;
            app.SaveSettings();
            app.SyncTranslationEngine();
            if (app.Settings.ApiTranslationEnabled)
                _ = app.Coordinator.RetranslateCurrentAsync();
            onAppearanceOrLayoutChanged();
        });
        engineCard.AddView(langSeg, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        engineCard.AddView(MakeHairline(ctx, 12));
        engineCard.AddView(CreateSubLabel(ctx, "在线机器翻译补充（歌词源无自带译文时使用）"));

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

        // 2 列引擎选择网格
        var engineGrid = BuildEngineChoiceGrid(ctx, activeEngine, id =>
        {
            app.Settings.TranslationEngine = id;
            app.Settings.ApiTranslationEnabled = !string.Equals(id, "none", StringComparison.OrdinalIgnoreCase);
            app.SaveSettings();
            app.SyncTranslationEngine();
            RefreshKeySection(id);
            if (app.Settings.ApiTranslationEnabled)
                _ = app.Coordinator.RetranslateCurrentAsync();
            onAppearanceOrLayoutChanged();
        });
        engineCard.AddView(engineGrid);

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
        page.AddView(CreateGroupHeader(ctx, "同步诊断与日志"));
        var card = CreateCard(ctx);

        var (timingToggle, _) = CreateToggleSwitch(ctx, app.Settings.TimingDiagnosticsEnabled, val =>
        {
            app.Settings.TimingDiagnosticsEnabled = val;
            app.NowPlaying.TimingDiagnostics = val;
            app.SaveSettings();
        });
        card.AddView(CreateSettingRow(
            ctx,
            "导出同步诊断日志",
            "开启后将歌词与歌曲播放采样写入本地 lyrx.log，用于排查同步偏差",
            timingToggle));

        card.AddView(MakeHairline(ctx, 12));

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
    // 组件构建器（Spotify 原生卡片 / 悬浮预览 / 色块条 / 分段胶囊）
    // ════════════════════════════════════════════════════════════════
    private static LinearLayout BuildCurrentTrackPill(Activity ctx, LyrxApp app, Action onClick)
    {
        var pill = new LinearLayout(ctx)
        {
            Orientation = global::Android.Widget.Orientation.Horizontal,
            Background = UiHelpers.RoundedRect(ctx, BgElevated, 15, BorderSubtle, 1f),
            Clickable = true,
        };
        pill.SetGravity(GravityFlags.CenterVertical);
        pill.SetPadding(UiHelpers.Dp(ctx, 10), 0, UiHelpers.Dp(ctx, 11), 0);

        var dot = new View(ctx)
        {
            Background = UiHelpers.RoundedRect(ctx, app.NowPlaying.CurrentTrack is not null ? AccentGreen : TextSubtle, 3.5f),
        };
        pill.AddView(dot, new LinearLayout.LayoutParams(UiHelpers.Dp(ctx, 7), UiHelpers.Dp(ctx, 7))
        {
            RightMargin = UiHelpers.Dp(ctx, 6),
        });

        var tv = new TextView(ctx) { Text = "当前歌曲" };
        tv.SetIncludeFontPadding(false);
        tv.SetTextColor(TextPrimary);
        tv.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 12f);
        UiHelpers.SetFontWeight(tv, UiHelpers.FontWeightSemiBold);
        pill.AddView(tv);

        pill.Click += (_, _) => onClick();
        return pill;
    }

    private static (LinearLayout Card, Action Refresh) BuildDesktopPreviewCard(Context ctx, LyrxApp app)
    {
        var card = new LinearLayout(ctx)
        {
            Orientation = global::Android.Widget.Orientation.Vertical,
        };
        var grad = new GradientDrawable(
            GradientDrawable.Orientation.TlBr,
            [Color.Rgb(46, 54, 88).ToArgb(), Color.Rgb(22, 24, 38).ToArgb()]);
        grad.SetCornerRadius(UiHelpers.Dp(ctx, 16));
        grad.SetStroke(Math.Max(1, UiHelpers.Dp(ctx, 1)), ColorStateList.ValueOf(Color.Rgb(64, 72, 104)));
        card.Background = grad;
        card.SetPadding(UiHelpers.Dp(ctx, 14), UiHelpers.Dp(ctx, 11), UiHelpers.Dp(ctx, 14), UiHelpers.Dp(ctx, 14));

        var topMeta = new LinearLayout(ctx) { Orientation = global::Android.Widget.Orientation.Horizontal };
        topMeta.SetGravity(GravityFlags.CenterVertical);

        var captionLabel = new TextView(ctx) { Text = "悬浮歌词预览" };
        captionLabel.SetTextColor(Color.Argb(165, 255, 255, 255));
        captionLabel.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 11f);
        UiHelpers.SetFontWeight(captionLabel, UiHelpers.FontWeightRegular);
        topMeta.AddView(captionLabel, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        var statusBadge = new TextView(ctx);
        statusBadge.SetIncludeFontPadding(false);
        statusBadge.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 10.5f);
        UiHelpers.SetFontWeight(statusBadge, UiHelpers.FontWeightSemiBold);
        statusBadge.SetPadding(UiHelpers.Dp(ctx, 8), UiHelpers.Dp(ctx, 3), UiHelpers.Dp(ctx, 8), UiHelpers.Dp(ctx, 3));
        topMeta.AddView(statusBadge);
        card.AddView(topMeta, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = UiHelpers.Dp(ctx, 10),
        });

        var sample = new LinearLayout(ctx) { Orientation = global::Android.Widget.Orientation.Vertical };
        sample.SetPadding(UiHelpers.Dp(ctx, 8), UiHelpers.Dp(ctx, 6), UiHelpers.Dp(ctx, 8), UiHelpers.Dp(ctx, 6));
        card.AddView(sample, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        var lyricPrimary = new DesktopLyricsTextView(ctx)
        {
            Text = "未だにあなたのことを夢にみる",
            Gravity = GravityFlags.CenterHorizontal,
        };
        lyricPrimary.SetTextColor(Color.White);
        lyricPrimary.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 15.5f);
        UiHelpers.SetFontWeight(lyricPrimary, UiHelpers.FontWeightSemiBold);
        lyricPrimary.SetShadowLayer(UiHelpers.Dp(ctx, 4), 0, UiHelpers.Dp(ctx, 1), Color.Argb(170, 0, 0, 0));
        sample.AddView(lyricPrimary, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        var lyricTranslation = new DesktopLyricsTextView(ctx)
        {
            Text = "至今仍会在梦中与你相见",
            Gravity = GravityFlags.CenterHorizontal,
        };
        lyricTranslation.SetTextColor(Color.Argb(220, 240, 244, 255));
        lyricTranslation.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 12.5f);
        UiHelpers.SetFontWeight(lyricTranslation, UiHelpers.FontWeightRegular);
        lyricTranslation.SetShadowLayer(UiHelpers.Dp(ctx, 3), 0, UiHelpers.Dp(ctx, 1), Color.Argb(160, 0, 0, 0));
        sample.AddView(lyricTranslation, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = UiHelpers.Dp(ctx, 3),
        });

        var strip = new StatusBarLyricsView(ctx);
        card.AddView(strip, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent));

        void Refresh()
        {
            var enabled = app.Settings.DesktopLyricsEnabled;
            var statusBar = app.Settings.StatusBarLyrics;
            strip.Visibility = statusBar ? ViewStates.Visible : ViewStates.Gone;
            sample.Visibility = statusBar ? ViewStates.Gone : ViewStates.Visible;
            if (statusBar)
            {
                strip.ApplyStyle(app.Settings.StatusBarStyle);
                strip.ShowSample(app.Settings.StatusBarStyle, lyricPrimary.Text!, lyricTranslation.Text!);
            }
            var locked = app.Settings.DesktopLyricsPositionLocked;
            card.Alpha = enabled ? 1f : 0.45f;
            var style = app.Settings.DesktopStyle;
            var (originalSize, translatedSize) = style.FontSizes;
            lyricPrimary.SetTextSize(global::Android.Util.ComplexUnitType.Sp, originalSize);
            lyricTranslation.SetTextSize(global::Android.Util.ComplexUnitType.Sp, translatedSize);
            lyricTranslation.Visibility = (style.ShowTranslation ?? app.Settings.ShowTranslation) ? ViewStates.Visible : ViewStates.Gone;
            lyricPrimary.OutlineEnabled = lyricTranslation.OutlineEnabled = !style.Capsule;
            sample.Background = style.Capsule
                ? UiHelpers.RoundedRect(ctx, Color.Argb(200, 20, 21, 25), 18)
                : null;
            if (!enabled)
            {
                statusBadge.Text = "已关闭";
                statusBadge.SetTextColor(TextMuted);
                statusBadge.Background = UiHelpers.RoundedRect(ctx, Color.Argb(70, 0, 0, 0), 10);
            }
            else if (statusBar || app.Settings.DesktopLyricsAutoAnchor)
            {
                statusBadge.Text = statusBar ? "状态栏 · 触摸穿透" :
                    DesktopLyricsAccessibilityService.IsConnected ? "智能吸附 · 触摸穿透" : "待开启无障碍";
                statusBadge.SetTextColor(AccentGreen);
                statusBadge.Background = UiHelpers.RoundedRect(ctx, Color.Argb(48, 30, 215, 96), 10);
            }
            else if (locked)
            {
                statusBadge.Text = "已锁定 · 触摸穿透";
                statusBadge.SetTextColor(AccentAmber);
                statusBadge.Background = UiHelpers.RoundedRect(ctx, Color.Argb(55, 255, 196, 96), 10);
            }
            else
            {
                statusBadge.Text = "可上下拖动 · 长按菜单";
                statusBadge.SetTextColor(AccentGreen);
                statusBadge.Background = UiHelpers.RoundedRect(ctx, Color.Argb(48, 30, 215, 96), 10);
            }
        }

        Refresh();
        return (card, Refresh);
    }

    private static HorizontalScrollView BuildHorizontalSwatchStrip(
        Context ctx,
        string initialId,
        Action<string> onPick)
    {
        var hScroll = new HorizontalScrollView(ctx)
        {
            HorizontalScrollBarEnabled = false,
        };
        var row = new LinearLayout(ctx) { Orientation = global::Android.Widget.Orientation.Horizontal };
        row.SetPadding(0, UiHelpers.Dp(ctx, 2), 0, UiHelpers.Dp(ctx, 2));

        var items = new List<(string Id, FrameLayout Ring, TextView Label)>();

        void UpdateSelection(string activeId)
        {
            foreach (var (id, ring, label) in items)
            {
                var selected = string.Equals(id, activeId, StringComparison.OrdinalIgnoreCase);
                ring.Background = selected
                    ? UiHelpers.RoundedRect(ctx, Color.Transparent, 21, Color.White, 2f)
                    : UiHelpers.RoundedRect(ctx, Color.Transparent, 21, Color.Transparent, 2f);
                label.SetTextColor(selected ? TextPrimary : TextSubtle);
                UiHelpers.SetFontWeight(label, selected ? UiHelpers.FontWeightSemiBold : UiHelpers.FontWeightRegular);
            }
        }

        for (var i = 0; i < LyricsPalette.ThemePresets.Count; i++)
        {
            var preset = LyricsPalette.ThemePresets[i];
            var capturedId = preset.Id;
            var shortName = ResolvePresetShortName(preset.Id);

            var col = new LinearLayout(ctx)
            {
                Orientation = global::Android.Widget.Orientation.Vertical,
                Clickable = true,
            };
            col.SetGravity(GravityFlags.CenterHorizontal);

            var ringSize = UiHelpers.Dp(ctx, 42);
            var ring = new FrameLayout(ctx);
            var dotSize = UiHelpers.Dp(ctx, 32);
            var dot = BuildSwatchCircle(ctx, preset);
            ring.AddView(dot, new FrameLayout.LayoutParams(dotSize, dotSize, GravityFlags.Center));
            col.AddView(ring, new LinearLayout.LayoutParams(ringSize, ringSize));

            var label = new TextView(ctx) { Text = shortName, Gravity = GravityFlags.CenterHorizontal };
            label.SetMaxLines(1);
            label.SetIncludeFontPadding(false);
            label.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 10.5f);
            col.AddView(label, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
            {
                TopMargin = UiHelpers.Dp(ctx, 4),
            });

            col.Click += (_, _) =>
            {
                UpdateSelection(capturedId);
                onPick(capturedId);
            };
            items.Add((capturedId, ring, label));

            var lp = new LinearLayout.LayoutParams(UiHelpers.Dp(ctx, 56), ViewGroup.LayoutParams.WrapContent);
            if (i < LyricsPalette.ThemePresets.Count - 1) lp.RightMargin = UiHelpers.Dp(ctx, 4);
            row.AddView(col, lp);
        }

        UpdateSelection(initialId);
        hScroll.AddView(row, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        return hScroll;
    }

    private static View BuildSwatchCircle(Context ctx, ClassicThemePreset preset)
    {
        if (!preset.IsDynamic)
        {
            return new View(ctx)
            {
                Background = UiHelpers.RoundedRect(ctx, preset.Background, 16, Color.Argb(70, 255, 255, 255), 1f),
            };
        }

        bool preview = ReadingPalettePreview.IsSelected(preset.Id);
        var grad = new GradientDrawable(
            GradientDrawable.Orientation.TlBr,
            preview
                ? [Color.Rgb(8, 102, 83).ToArgb(), Color.Rgb(124, 90, 49).ToArgb()]
                : [Color.Rgb(68, 126, 168).ToArgb(), Color.Rgb(150, 82, 124).ToArgb()]);
        grad.SetCornerRadius(UiHelpers.Dp(ctx, 16));
        grad.SetStroke(Math.Max(1, UiHelpers.Dp(ctx, 1)), ColorStateList.ValueOf(Color.Argb(90, 255, 255, 255)));

        var host = new FrameLayout(ctx) { Background = grad };
        var tag = new TextView(ctx) { Text = preview ? "新" : "动", Gravity = GravityFlags.Center };
        tag.SetTextColor(Color.White);
        tag.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 11f);
        UiHelpers.SetFontWeight(tag, UiHelpers.FontWeightBold);
        host.AddView(tag, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        return host;
    }

    private static LinearLayout CreateSegmentedControl(
        Context ctx,
        IReadOnlyList<(string Id, string Label)> items,
        string initialId,
        Action<string> onSelected)
    {
        var track = new LinearLayout(ctx)
        {
            Orientation = global::Android.Widget.Orientation.Horizontal,
            Background = UiHelpers.RoundedRect(ctx, BgSegTrack, 10),
        };
        var pad = UiHelpers.Dp(ctx, 3);
        track.SetPadding(pad, pad, pad, pad);

        var buttons = new List<(string Id, TextView View)>();
        var currentId = initialId;

        void RefreshVisuals()
        {
            foreach (var (id, tv) in buttons)
            {
                var active = string.Equals(id, currentId, StringComparison.OrdinalIgnoreCase);
                tv.Background = active ? UiHelpers.RoundedRect(ctx, BgSegActive, 7.5f) : null;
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
            tv.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 12.5f);
            tv.Click += (_, _) =>
            {
                if (string.Equals(currentId, id, StringComparison.OrdinalIgnoreCase)) return;
                currentId = id;
                RefreshVisuals();
                onSelected(id);
            };
            buttons.Add((id, tv));
            var lp = new LinearLayout.LayoutParams(0, UiHelpers.Dp(ctx, 32), 1f);
            if (i < items.Count - 1) lp.RightMargin = UiHelpers.Dp(ctx, 3);
            track.AddView(tv, lp);
        }

        RefreshVisuals();
        return track;
    }

    private static LinearLayout BuildEngineChoiceGrid(Context ctx, string initialId, Action<string> onSelected)
    {
        var grid = new LinearLayout(ctx) { Orientation = global::Android.Widget.Orientation.Vertical };
        var currentId = initialId;
        var tiles = new List<(string Id, TextView Tile)>();

        void RefreshVisuals()
        {
            foreach (var (id, tile) in tiles)
            {
                var active = string.Equals(id, currentId, StringComparison.OrdinalIgnoreCase);
                tile.Background = UiHelpers.RoundedRect(
                    ctx,
                    active ? BgSegActive : BgSegTrack,
                    10,
                    active ? AccentGreen : BorderSubtle,
                    active ? 1.2f : 1f);
                tile.SetTextColor(active ? TextPrimary : TextMuted);
                UiHelpers.SetFontWeight(tile, active ? UiHelpers.FontWeightSemiBold : UiHelpers.FontWeightRegular);
            }
        }

        for (var i = 0; i < TranslationEngines.Length; i += 2)
        {
            var row = new LinearLayout(ctx) { Orientation = global::Android.Widget.Orientation.Horizontal };
            for (var col = 0; col < 2; col++)
            {
                var idx = i + col;
                if (idx >= TranslationEngines.Length)
                {
                    row.AddView(new View(ctx), new LinearLayout.LayoutParams(0, 1, 1f));
                    continue;
                }
                var (id, label, _) = TranslationEngines[idx];
                var tile = new TextView(ctx)
                {
                    Text = label,
                    Gravity = GravityFlags.CenterVertical | GravityFlags.Left,
                    Clickable = true,
                    Ellipsize = TextUtils.TruncateAt.End,
                };
                tile.SetMaxLines(1);
                tile.SetIncludeFontPadding(false);
                tile.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 12f);
                tile.SetPadding(UiHelpers.Dp(ctx, 11), 0, UiHelpers.Dp(ctx, 10), 0);
                tile.Click += (_, _) =>
                {
                    if (string.Equals(currentId, id, StringComparison.OrdinalIgnoreCase)) return;
                    currentId = id;
                    RefreshVisuals();
                    onSelected(id);
                };
                tiles.Add((id, tile));
                var lp = new LinearLayout.LayoutParams(0, UiHelpers.Dp(ctx, 38), 1f);
                if (col == 0) lp.RightMargin = UiHelpers.Dp(ctx, 7);
                row.AddView(tile, lp);
            }
            grid.AddView(row, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
            {
                BottomMargin = i + 2 < TranslationEngines.Length ? UiHelpers.Dp(ctx, 7) : 0,
            });
        }

        RefreshVisuals();
        return grid;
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
        row.SetPadding(0, UiHelpers.Dp(ctx, 11), 0, UiHelpers.Dp(ctx, 11));

        var left = new LinearLayout(ctx) { Orientation = global::Android.Widget.Orientation.Vertical };
        var titleTv = new TextView(ctx) { Text = title };
        titleTv.SetTextColor(TextPrimary);
        titleTv.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 14f);
        UiHelpers.SetFontWeight(titleTv, UiHelpers.FontWeightSemiBold);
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
        tv.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 13.5f);
        UiHelpers.SetFontWeight(tv, UiHelpers.FontWeightSemiBold);
        tv.SetPadding(0, UiHelpers.Dp(ctx, 12), 0, UiHelpers.Dp(ctx, 12));
        tv.Click += (_, _) => onClick();
        return tv;
    }

    private static TextView CreateGroupHeader(Context ctx, string title, int topMarginDp = 0)
    {
        var tv = new TextView(ctx) { Text = title };
        tv.SetTextColor(TextSubtle);
        tv.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 12f);
        UiHelpers.SetFontWeight(tv, UiHelpers.FontWeightBold);
        tv.LayoutParameters = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            LeftMargin = UiHelpers.Dp(ctx, 4),
            TopMargin = UiHelpers.Dp(ctx, topMarginDp),
            BottomMargin = UiHelpers.Dp(ctx, 8),
        };
        return tv;
    }

    private static TextView CreateSubLabel(Context ctx, string text)
    {
        var tv = new TextView(ctx) { Text = text };
        tv.SetTextColor(TextPrimary);
        tv.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 13.5f);
        UiHelpers.SetFontWeight(tv, UiHelpers.FontWeightSemiBold);
        tv.LayoutParameters = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = UiHelpers.Dp(ctx, 8),
        };
        return tv;
    }

    private static LinearLayout CreateCard(Context ctx, int verticalPadDp = 14)
    {
        var card = new LinearLayout(ctx)
        {
            Orientation = global::Android.Widget.Orientation.Vertical,
            Background = UiHelpers.RoundedRect(ctx, BgCard, 16),
        };
        var hPad = UiHelpers.Dp(ctx, 14);
        var vPad = UiHelpers.Dp(ctx, verticalPadDp);
        card.SetPadding(hPad, vPad, hPad, vPad);
        card.LayoutParameters = new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = UiHelpers.Dp(ctx, 12),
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

        var leftCol = new LinearLayout(ctx) { Orientation = global::Android.Widget.Orientation.Vertical };
        var titleTv = new TextView(ctx) { Text = title };
        titleTv.SetTextColor(TextPrimary);
        titleTv.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 13.5f);
        UiHelpers.SetFontWeight(titleTv, UiHelpers.FontWeightSemiBold);
        leftCol.AddView(titleTv);

        if (!string.IsNullOrEmpty(subtitle))
        {
            var subTv = new TextView(ctx) { Text = subtitle };
            subTv.SetTextColor(TextMuted);
            subTv.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 11.5f);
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
        var w = UiHelpers.Dp(ctx, 44);
        var h = UiHelpers.Dp(ctx, 24);
        var thumbSize = UiHelpers.Dp(ctx, 18);
        var inset = UiHelpers.Dp(ctx, 3);
        var travelPx = w - thumbSize - inset * 2;

        var trackDrawable = UiHelpers.RoundedRect(ctx, isChecked ? AccentGreen : SwitchOff, 12);
        var host = new FrameLayout(ctx)
        {
            Background = trackDrawable,
            Clickable = true,
            LayoutParameters = new LinearLayout.LayoutParams(w, h),
        };

        var thumb = new View(ctx)
        {
            Background = UiHelpers.RoundedRect(ctx, Color.White, 9),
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

    private static (LinearLayout View, Action<string> SetSelectedById) CreateDarkDropdown(
        Context ctx,
        IReadOnlyList<(string Id, string Label)> items,
        string initialId,
        Action<int, string> onSelected)
    {
        var currentIdx = 0;
        for (var i = 0; i < items.Count; i++)
        {
            if (string.Equals(items[i].Id, initialId, StringComparison.OrdinalIgnoreCase))
            {
                currentIdx = i;
                break;
            }
        }

        var box = new LinearLayout(ctx)
        {
            Orientation = global::Android.Widget.Orientation.Horizontal,
            Background = UiHelpers.RoundedRect(ctx, BgElevated, 10, BorderSubtle, 1f),
            Clickable = true,
        };
        box.SetGravity(GravityFlags.CenterVertical);
        box.SetPadding(UiHelpers.Dp(ctx, 12), 0, UiHelpers.Dp(ctx, 10), 0);

        var selectedTv = new TextView(ctx)
        {
            Text = items.Count > 0 ? items[currentIdx].Label : "",
            Ellipsize = TextUtils.TruncateAt.End,
        };
        selectedTv.SetMaxLines(1);
        selectedTv.SetIncludeFontPadding(false);
        selectedTv.SetTextColor(TextPrimary);
        selectedTv.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 12.5f);
        UiHelpers.SetFontWeight(selectedTv, UiHelpers.FontWeightMedium);
        box.AddView(selectedTv, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f)
        {
            RightMargin = UiHelpers.Dp(ctx, 6),
        });

        var chevron = new VectorIconView(ctx, ClassicIconKind.ChevronDown);
        chevron.Configure(ClassicIconKind.ChevronDown, TextMuted, iconFraction: 0.76f);
        box.AddView(chevron, new LinearLayout.LayoutParams(UiHelpers.Dp(ctx, 14), UiHelpers.Dp(ctx, 14)));

        void UpdateBoxLabel(int idx)
        {
            currentIdx = Math.Clamp(idx, 0, Math.Max(0, items.Count - 1));
            selectedTv.Text = items.Count > 0 ? items[currentIdx].Label : "";
        }

        PopupWindow? openPopup = null;
        box.Click += (_, _) =>
        {
            if (openPopup is { IsShowing: true })
            {
                openPopup.Dismiss();
                return;
            }
            if (items.Count == 0) return;

            var popupCard = new LinearLayout(ctx)
            {
                Orientation = global::Android.Widget.Orientation.Vertical,
                Background = UiHelpers.RoundedRect(ctx, BgPopup, 12, BorderPopup, 1f),
                Elevation = UiHelpers.Dp(ctx, 12),
            };
            var pad = UiHelpers.Dp(ctx, 5);
            popupCard.SetPadding(pad, pad, pad, pad);

            var scroll = new ScrollView(ctx) { VerticalScrollBarEnabled = false };
            var listCol = new LinearLayout(ctx) { Orientation = global::Android.Widget.Orientation.Vertical };
            scroll.AddView(listCol, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            var screenW = ctx.Resources?.DisplayMetrics?.WidthPixels ?? 1080;
            var popupW = Math.Clamp(
                Math.Max(box.Width, UiHelpers.Dp(ctx, 210)),
                UiHelpers.Dp(ctx, 180),
                (int)(screenW * 0.86));

            var popup = new PopupWindow(popupCard, popupW, ViewGroup.LayoutParams.WrapContent, focusable: true)
            {
                OutsideTouchable = true,
                Elevation = UiHelpers.Dp(ctx, 12),
            };
            popup.SetBackgroundDrawable(new ColorDrawable(Color.Transparent));
            popup.DismissEvent += (_, _) =>
            {
                chevron.Animate()?.Rotation(0f)?.SetDuration(160)?.Start();
                openPopup = null;
            };

            for (var i = 0; i < items.Count; i++)
            {
                var idx = i;
                var active = idx == currentIdx;
                var itemRow = new LinearLayout(ctx)
                {
                    Orientation = global::Android.Widget.Orientation.Horizontal,
                    Clickable = true,
                };
                itemRow.SetGravity(GravityFlags.CenterVertical);
                itemRow.SetPadding(UiHelpers.Dp(ctx, 10), UiHelpers.Dp(ctx, 9), UiHelpers.Dp(ctx, 10), UiHelpers.Dp(ctx, 9));
                if (active)
                    itemRow.Background = UiHelpers.RoundedRect(ctx, BgSegActive, 7);

                var labelTv = new TextView(ctx)
                {
                    Text = items[i].Label,
                    Ellipsize = TextUtils.TruncateAt.End,
                };
                labelTv.SetMaxLines(1);
                labelTv.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 12.5f);
                labelTv.SetTextColor(active ? AccentGreen : TextPrimary);
                UiHelpers.SetFontWeight(labelTv, active ? UiHelpers.FontWeightBold : UiHelpers.FontWeightRegular);
                itemRow.AddView(labelTv, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

                if (active)
                {
                    var check = new TextView(ctx) { Text = "✓" };
                    check.SetTextColor(AccentGreen);
                    check.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 12);
                    UiHelpers.SetFontWeight(check, UiHelpers.FontWeightBold);
                    itemRow.AddView(check, new LinearLayout.LayoutParams(
                        ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
                    {
                        LeftMargin = UiHelpers.Dp(ctx, 8),
                    });
                }

                itemRow.Click += (_, _) =>
                {
                    popup.Dismiss();
                    if (currentIdx != idx)
                    {
                        UpdateBoxLabel(idx);
                        onSelected(idx, items[idx].Id);
                    }
                };
                listCol.AddView(itemRow, new LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            }

            var maxH = UiHelpers.Dp(ctx, 250);
            scroll.Measure(
                View.MeasureSpec.MakeMeasureSpec(Math.Max(1, popupW - pad * 2), MeasureSpecMode.Exactly),
                View.MeasureSpec.MakeMeasureSpec(0, MeasureSpecMode.Unspecified));
            popupCard.AddView(scroll, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent,
                scroll.MeasuredHeight > maxH ? maxH : ViewGroup.LayoutParams.WrapContent));

            openPopup = popup;
            chevron.Animate()?.Rotation(180f)?.SetDuration(160)?.Start();
            popup.ShowAsDropDown(box, 0, UiHelpers.Dp(ctx, 4));
        };

        return (box, targetId =>
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (string.Equals(items[i].Id, targetId, StringComparison.OrdinalIgnoreCase))
                {
                    UpdateBoxLabel(i);
                    break;
                }
            }
        });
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
            Background = UiHelpers.RoundedRect(ctx, BgElevated, radiusDp, BorderSubtle, 1f),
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

    private static string ResolvePresetShortName(string presetId)
    {
        foreach (var preset in LyricsPalette.ThemePresets)
        {
            if (string.Equals(preset.Id, presetId, StringComparison.OrdinalIgnoreCase))
            {
                if (ReadingPalettePreview.IsSelected(preset.Id)) return "取色预览";
                if (preset.IsDynamic) return "跟随封面";
                return preset.Label.Split('（')[0];
            }
        }
        return "跟随封面";
    }

    private static string FormatSignedSeconds(double value) =>
        Math.Abs(value) < 0.005 ? "0.0s" : $"{value:+0.0;-0.0;0.0}s";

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
