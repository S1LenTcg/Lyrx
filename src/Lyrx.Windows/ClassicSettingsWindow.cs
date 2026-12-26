using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Musebase.Core.Search;
using Musebase.Engine;
using Musebase.Windows.Services;

namespace Musebase.Windows;

internal sealed partial class ClassicSettingsWindow : Window
{
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwcpRound = 2;
    private readonly AppSettings _settings;
    private readonly Action _save;
    private readonly Action _onChanged;
    private readonly Func<(ImageSource? Image, Color Background, Color Subdued)> _cover;
    private FontFamily _lyricsFont = ClassicLyricsFonts.Family;

    private static readonly (string Id, string Label)[] TargetLanguages =
    [
        ("ZH", "简体中文"), ("ZH-HANT", "繁體中文"), ("EN", "English"), ("JA", "日本語"), ("KO", "한국어"),
    ];

    private static readonly (string Id, string Label)[] TranslationEngines =
    [
        ("none", "仅使用歌词源译文"), ("mymemory", "MyMemory"), ("deepl", "DeepL API"),
        ("google", "Google Cloud Translation"), ("openrouter", "OpenRouter"),
    ];

    private static readonly (string Id, string Title, string Subtitle)[] SourceDefinitions =
    [
        ("netease", "网易云音乐", "逐字歌词与中文翻译"),
        ("qqmusic", "QQ 音乐", "同步歌词与双语翻译"),
        ("kugou", "酷狗音乐", "华语、日韩歌曲"),
        ("lrclib", "LRCLIB", "国际开源歌词库"),
    ];

    public ClassicSettingsWindow(
        AppSettings settings,
        IReadOnlyList<string> availablePlayers,
        Func<TrackInfo?> getTrack,
        Func<(ImageSource? Image, Color Background, Color Subdued)> getCover,
        Func<string> getTrackSummary,
        Func<double> getOffset,
        Action<double?> adjustOffset,
        Action reloadCurrentLyrics,
        Action openSearch,
        Action openEditor,
        Action exportLrc,
        Action markWrong,
        Action<FontFamily> onFontChanged,
        Action onPaletteChanged,
        Action onChanged,
        Action? save = null)
    {
        _settings = settings;
        _save = save ?? settings.Save;
        _onChanged = onChanged;
        _cover = getCover;
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/Lyrx;component/SettingsStyles.xaml", UriKind.Relative),
        });
        Resources[typeof(ScrollBar)] = CreateDarkScrollBarStyle();

        var advanced = new StackPanel();
        var sync = Group(advanced, "自动跟随");
        Row(sync, "滚动后恢复同步", Choice<int>([(0, "关闭"), (3, "3 秒"), (5, "5 秒"), (10, "10 秒")],
            () => settings.AutoSyncSeconds, value => settings.AutoSyncSeconds = value), "手动浏览歌词后，自动回到正在演唱的那一行");
        var appearance = AppearancePage(Group(advanced, "本地字体"), onFontChanged, onPaletteChanged);
        Row(Group(advanced, "同步诊断"), "记录同步日志",
            Toggle(() => settings.TimingDiagnosticsEnabled, value => settings.TimingDiagnosticsEnabled = value),
            "将播放进度和歌词时间写入本地日志，便于排查偏差");

        BuildWindow(
            ("播放与窗口", "M4 4H20Q22 4 22 6V16Q22 18 20 18H4Q2 18 2 16V6Q2 4 4 4 M12 18V21 M8 21H16", PlaybackPage(availablePlayers)),
            ("歌词外观", "M2 6V4H15V6 M8.5 4V19 M5.5 19H11.5 M15 12H22 M15 16H22 M15 20H22", appearance),
            ("歌词来源", "M21 5.5A9 3.5 0 1 1 3 5.5A9 3.5 0 1 1 21 5.5 M3 5.5V18.5A9 3.5 0 0 0 21 18.5V5.5 M3 12A9 3.5 0 0 0 21 12", SourcesPage(reloadCurrentLyrics)),
            ("双语与翻译", "M8 2V5 M2 5H14 M12 5C11 11 7 15 2 18 M5 8C6 11 8 13 11 15 M12 21L17 9 22 21 M14 17H20", TranslationPage()),
            ("当前歌曲", "M9 17V5L21 2V15 M9 17C9 21 2 22 2 18S9 13 9 17 M21 15C21 19 14 20 14 16S21 11 21 15",
                TrackPage(getTrack, getTrackSummary, getOffset, adjustOffset, openSearch, openEditor, exportLrc, markWrong)),
            ("高级设置", "M10 2H14L14.6 4.5 17 5.8 19.4 5.1 21.4 8.6 19.5 10.4V13.6L21.4 15.4 19.4 18.9 17 18.2 14.6 19.5 14 22H10L9.4 19.5 7 18.2 4.6 18.9 2.6 15.4 4.5 13.6V10.4L2.6 8.6 4.6 5.1 7 5.8 9.4 4.5Z M15.5 12A3.5 3.5 0 1 1 8.5 12A3.5 3.5 0 1 1 15.5 12", advanced));
    }

    private void SaveAndNotify()
    {
        _save();
        _onChanged();
        RefreshExternalState();
    }

    public void RefreshExternalState()
    {
        if (_syncing) return;
        _syncing = true;
        try { foreach (var update in _refresh) update(); }
        finally { _syncing = false; }
    }

    private StackPanel PlaybackPage(IReadOnlyList<string> players)
    {
        var page = new StackPanel();
        var playback = Group(page, "播放来源");
        var settings = _settings;
        var ids = players.Concat(settings.PreferredSources).Append(settings.PlaybackSource)
            .Where(id => !string.IsNullOrWhiteSpace(id) && !id.Equals("auto", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        bool Running(string id) => players.Contains(id, StringComparer.OrdinalIgnoreCase);
        var options = ids.Select(id => (id, NowPlayingService.FormatSourceDisplayName(id) + (Running(id) ? "" : "（未运行）")))
            .Prepend(("auto", "自动识别")).ToArray();
        Row(playback, "播放器", Choice(options, () => settings.PlaybackSource, id => settings.PlaybackSource = id));
        Row(playback, "包含浏览器音频", Toggle(() => settings.IncludeBrowsers, v => settings.IncludeBrowsers = v),
            "识别网页中正在播放的音乐");

        var preferences = new StackPanel { Visibility = Visibility.Collapsed, Background = Brushes.Transparent };
        var count = Label("", 15);
        var expand = FlatButton(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children = { count, Glyph("M9 5L16 12L9 19", 18) },
        }, () => preferences.Visibility = preferences.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible);
        count.Margin = new Thickness(0, 0, 10, 0);
        Row(playback, "偏好播放器", expand);
        playback.Children.Add(preferences);
        var clear = SmallToolButton("清空限制");
        clear.Click += (_, _) =>
        {
            settings.PreferredSources.Clear();
            SaveAndNotify();
        };
        Row(preferences, "自动模式仅跟随选中的播放器", clear, ids.Count == 0 ? "请先播放音乐，再重新打开设置。" : "全部取消则不限播放器");
        foreach (var id in ids)
        {
            Row(preferences, NowPlayingService.FormatSourceDisplayName(id), Toggle(
                () => settings.PreferredSources.Contains(id, StringComparer.OrdinalIgnoreCase),
                enabled =>
                {
                    settings.PreferredSources.RemoveAll(p => string.Equals(p, id, StringComparison.OrdinalIgnoreCase));
                    if (enabled) settings.PreferredSources.Add(id);
                }), (Running(id) ? "正在运行" : "未运行") + " · " + id);
        }
        _refresh.Add(() =>
        {
            int n = settings.PreferredSources.Count;
            count.Text = n == 0 ? "不限" : $"{n} 个";
            clear.IsEnabled = n != 0;
        });

        var window = Group(page, "窗口");
        Row(window, "始终置顶", Toggle(() => settings.ClassicTopmost, v => settings.ClassicTopmost = v));
        Row(window, "自动隐藏播放栏", Toggle(() => settings.AutoHidePlaybackBar, v => settings.AutoHidePlaybackBar = v),
            "移回鼠标或按 Tab 键即可显示");
        var delay = Choice(AppSettings.PlaybackHideDelays.Select(s => (s, $"{s} 秒")).ToArray(),
            () => settings.PlaybackHideDelaySeconds, v => settings.PlaybackHideDelaySeconds = v);
        _refresh.Add(() => delay.IsEnabled = settings.AutoHidePlaybackBar);
        Row(window, "播放栏停留时间", delay);

        var plugin = new StackPanel { Visibility = Visibility.Collapsed };
        AddNetEasePluginSettings(plugin);
        var link = Link("网易云音乐插件", () => plugin.Visibility =
            plugin.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible);
        link.Foreground = Muted;
        link.Margin = new Thickness(0, 6, 0, 0);
        page.Children.Add(link);
        page.Children.Add(plugin);
        return page;
    }

    private StackPanel AppearancePage(StackPanel fonts, Action<FontFamily> onFontChanged, Action onPaletteChanged)
    {
        var page = new StackPanel();
        var settings = _settings;
        page.Children.Add(LyricsPreview(false));
        AddFontSettings(page, fonts, settings, onFontChanged);
        Row(page, "歌词行距", Choice<string>([("compact", "紧凑"), ("normal", "标准"), ("loose", "宽松")],
            () => settings.LyricsLineSpacing, v => settings.LyricsLineSpacing = v));

        var presets = ClassicLyricsPalette.ThemePresets;
        var dynamicColor = new SolidColorBrush();
        var palette = presets.Select(p => new Option(p.IsDynamic ? "跟随专辑封面" : p.Label.Split('（')[0],
            p.IsDynamic ? dynamicColor : new SolidColorBrush(p.Background))).ToArray();
        void ApplyColors()
        {
            _save();
            onPaletteChanged();
            RefreshExternalState();
        }
        var theme = Dropdown(palette, 0, index =>
        {
            settings.ClassicBackgroundMode = presets[index].Id;
            ApplyColors();
        });
        Row(page, "背景颜色", theme);
        var algorithm = Dropdown([new Option("新版（默认）"), new Option("经典版（旧算法）")],
            settings.ClassicUseLegacyPalette ? 1 : 0, index =>
            {
                settings.ClassicUseLegacyPalette = index == 1;
                ApplyColors();
            });
        var algorithmRow = Row(page, "取色算法", algorithm);
        _refresh.Add(() =>
        {
            dynamicColor.Color = _cover().Background;
            theme.SelectedIndex = presets.Select((p, i) => (p, i)).FirstOrDefault(x =>
                x.p.Id.Equals(settings.ClassicBackgroundMode, StringComparison.OrdinalIgnoreCase)).i;
            algorithm.SelectedIndex = settings.ClassicUseLegacyPalette ? 1 : 0;
            algorithmRow.Visibility = presets[theme.SelectedIndex].IsDynamic ? Visibility.Visible : Visibility.Collapsed;
        });
        Row(page, "逐字高亮", Toggle(() => settings.CharacterKaraoke, v => settings.CharacterKaraoke = v));
        AddTranslationSwitch(page);
        return page;
    }

    private void AddTranslationSwitch(StackPanel page) =>
        Row(page, "显示译文", Toggle(() => _settings.ClassicShowTranslation, v => _settings.ClassicShowTranslation = v));

    private Border LyricsPreview(bool bilingual)
    {
        var previous = Label("沿着海岸慢慢走", 21, FontWeights.SemiBold);
        var current = Label("风把夜色吹向街口", 29, FontWeights.Bold);
        var next = Label("末班车还在等候", 21, FontWeights.SemiBold);
        var translation = Label("", 17);
        var preview = new StackPanel { Children = { previous, current, translation, next } };
        var background = new SolidColorBrush();
        var faded = new SolidColorBrush();
        previous.Foreground = next.Foreground = faded;
        var panel = new Border
        {
            Background = background, CornerRadius = new CornerRadius(6), Height = bilingual ? 124 : 166,
            Margin = new Thickness(0, 0, 0, bilingual ? 16 : 8), Padding = new Thickness(28, 10, 28, 10),
            Child = new Viewbox { Child = preview, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left },
        };
        _refresh.Add(() =>
        {
            var art = _cover();
            var palette = ClassicLyricsPalette.Resolve(_settings.ClassicBackgroundMode, (art.Background, art.Subdued));
            background.Color = palette.Background;
            faded.Color = palette.Subdued;
            var gap = _settings.LyricsLineSpacing switch { "compact" => 2, "loose" => 14, _ => 8 };
            previous.Margin = new Thickness(0, 0, 0, gap);
            next.Margin = new Thickness(0, gap, 0, 0);
            previous.Visibility = next.Visibility = bilingual ? Visibility.Collapsed : Visibility.Visible;
            var target = _settings.EffectiveTargetLanguage;
            var english = target == "EN" || target.StartsWith("EN-", StringComparison.Ordinal);
            const string en = "Wind carries dusk to the corner";
            const string zh = "风把夜色吹向街口";
            current.Text = bilingual && !english ? en : zh;
            translation.Text = !bilingual || english ? en : target switch
            {
                "ZH-HANT" => "風把夜色吹向街口", "JA" => "風が夕暮れを街角へ運ぶ",
                "KO" => "바람이 저녁을 길모퉁이로 데려가", _ => zh,
            };
            translation.Visibility = _settings.ClassicShowTranslation ? Visibility.Visible : Visibility.Collapsed;
            System.Windows.Documents.TextElement.SetFontFamily(preview, _lyricsFont);
        });
        return panel;
    }

    private StackPanel SourcesPage(Action reload)
    {
        var page = new StackPanel();
        var settings = _settings;
        var intro = HintLabel("同时搜索已开启的歌词库，优先匹配时间轴准确、有译文的版本。");
        intro.Margin = new Thickness(0, 0, 0, 14);
        page.Children.Add(intro);
        foreach (var (id, title, subtitle) in SourceDefinitions)
        {
            if (!LyricsSourceRegistry.All.Any(s => s.Id.Equals(id, StringComparison.OrdinalIgnoreCase))) continue;
            Row(page, title, Toggle(() => settings.EnabledLyricsSources.Contains(id, StringComparer.OrdinalIgnoreCase), enabled =>
            {
                var selected = new HashSet<string>(settings.EnabledLyricsSources, StringComparer.OrdinalIgnoreCase);
                if (enabled) selected.Add(id);
                else selected.Remove(id);
                settings.EnabledLyricsSources = SourceDefinitions.Select(s => s.Id).Where(selected.Contains).ToList();
                if (settings.EnabledLyricsSources.Count == 0) settings.EnabledLyricsSources.Add("netease");
            }), subtitle);
        }
        var refresh = SmallToolButton("重新获取");
        var restore = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        restore.Tick += (_, _) =>
        {
            restore.Stop();
            refresh.Content = "重新获取";
        };
        Closed += (_, _) => restore.Stop();
        refresh.Click += (_, _) =>
        {
            reload();
            refresh.Content = "已请求刷新";
            restore.Stop();
            restore.Start();
        };
        Row(Group(page, "歌词缓存"), "重新匹配当前歌曲", refresh, "跳过本地缓存，从已开启的歌词库重新搜索");
        return page;
    }

    private StackPanel TranslationPage()
    {
        var settings = _settings;
        var page = new StackPanel();
        page.Children.Add(LyricsPreview(true));
        AddTranslationSwitch(page);
        var language = settings.EffectiveTargetLanguage;
        var languages = TargetLanguages.Any(item => item.Id == language)
            ? TargetLanguages
            : TargetLanguages.Append((language, language)).ToArray();
        Row(page, "目标语言", Choice(languages, () => settings.EffectiveTargetLanguage, v => settings.TargetLanguage = v));
        Row(page, "只显示目标语言的译文", Toggle(() => settings.ShowOnlyTargetTranslation, v => settings.ShowOnlyTargetTranslation = v));
        Row(page, "隐藏与原文相同的译文", Toggle(() => settings.HideSameTranslation, v => settings.HideSameTranslation = v));

        var online = Group(page, "在线翻译");
        var keyBox = new PasswordBox
        {
            MinHeight = 34, Padding = new Thickness(9, 5, 9, 5), Background = BgInput,
            Foreground = Brushes.White, CaretBrush = Brushes.White, BorderBrush = Divider,
        };
        AutomationProperties.SetName(keyBox, "API 密钥");
        var keyLabel = HintLabel("API 密钥");
        keyLabel.Margin = new Thickness(0, 6, 0, 6);
        var keyPanel = new StackPanel { Children = { keyLabel, keyBox } };
        string Engine() => settings.ApiTranslationEnabled ? settings.EffectiveTranslationEngine : "none";
        string? loadedEngine = null;
        bool dirty = false;
        void CommitKey()
        {
            if (!dirty) return;
            dirty = false;
            var key = string.IsNullOrWhiteSpace(keyBox.Password) ? null : keyBox.Password.Trim();
            switch (loadedEngine)
            {
                case "deepl": settings.DeeplApiKey = key; break;
                case "google": settings.GoogleApiKey = key; break;
                case "openrouter": settings.OpenRouterApiKey = key; break;
                default: return;
            }
            SaveAndNotify();
        }
        keyBox.PasswordChanged += (_, _) => { if (!_syncing) dirty = true; };
        keyBox.LostKeyboardFocus += (_, _) => CommitKey();
        Closing += (_, _) => CommitKey();
        var engine = Choice(TranslationEngines, Engine, id =>
        {
            CommitKey();
            settings.ApiTranslationEnabled = id != "none";
            settings.TranslationEngine = id;
        });
        Row(online, "翻译服务", engine, "歌词源缺少译文时使用");
        online.Children.Add(keyPanel);
        _refresh.Add(() =>
        {
            var id = Engine();
            if (loadedEngine == id) return;
            loadedEngine = id;
            keyPanel.Visibility = id is "deepl" or "google" or "openrouter" ? Visibility.Visible : Visibility.Collapsed;
            keyLabel.Text = $"{TranslationEngines.FirstOrDefault(e => e.Id == id).Label} 密钥";
            keyBox.Password = id switch
            {
                "deepl" => settings.DeeplApiKey ?? "", "google" => settings.GoogleApiKey ?? "",
                "openrouter" => settings.OpenRouterApiKey ?? "", _ => "",
            };
        });
        return page;
    }

    private StackPanel TrackPage(Func<TrackInfo?> getTrack, Func<string> summary, Func<double> getOffset,
        Action<double?> adjust, Action search, Action edit, Action export, Action wrong)
    {
        var page = new StackPanel();
        var header = new DockPanel();
        var cover = new Image { Stretch = Stretch.UniformToFill };
        RenderOptions.SetBitmapScalingMode(cover, BitmapScalingMode.HighQuality);
        var placeholder = Label("♫", 36);
        placeholder.HorizontalAlignment = HorizontalAlignment.Center;
        placeholder.Foreground = Muted;
        header.Children.Add(new Grid
        {
            Width = 100, Height = 100, Background = BgInput, ClipToBounds = true, Margin = new Thickness(0, 0, 20, 0),
            Children = { placeholder, cover },
        });
        var change = SmallToolButton("更换歌词");
        change.Click += (_, _) => search();
        DockPanel.SetDock(change, Dock.Right);
        header.Children.Add(change);
        var title = Label("", 25, FontWeights.Bold);
        var artist = Label("", 15);
        artist.Foreground = Muted;
        artist.Margin = new Thickness(0, 3, 0, 4);
        title.TextTrimming = artist.TextTrimming = TextTrimming.CharacterEllipsis;
        var status = HintLabel("");
        status.MaxHeight = 42;
        status.TextTrimming = TextTrimming.CharacterEllipsis;
        header.Children.Add(new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0),
            Children = { title, artist, status },
        });
        page.Children.Add(header);

        var offset = Label("", 17, FontWeights.SemiBold);
        var reset = FlatButton("重置", () => { adjust(null); RefreshExternalState(); });
        reset.Foreground = Muted;
        reset.Margin = new Thickness(15, 0, 0, 0);
        var sync = new DockPanel { Margin = new Thickness(0, 22, 0, 8) };
        DockPanel.SetDock(reset, Dock.Right);
        DockPanel.SetDock(offset, Dock.Right);
        sync.Children.Add(reset);
        sync.Children.Add(offset);
        sync.Children.Add(Label("歌词同步（全局）", 18, FontWeights.Bold));
        page.Children.Add(sync);
        var steps = new UniformGrid { Rows = 1, Columns = 4, Margin = new Thickness(-3, 0, -3, 0) };
        foreach (double delta in new[] { -.5, -.2, .2, .5 })
        {
            var button = new Button
            {
                Style = (Style)FindResource("StepButton"),
                Content = (delta < 0 ? "延后 " : "提前 ") + $"{Math.Abs(delta):0.0} 秒",
            };
            button.Click += (_, _) => { adjust(delta); RefreshExternalState(); };
            steps.Children.Add(button);
        }
        page.Children.Add(steps);
        var tools = Group(page, "歌词管理");
        void AddTool(string text, Action action, bool warning = false)
        {
            var button = Link(text, action);
            button.Height = 50;
            if (warning) button.Foreground = FrozenBrush(254, 170, 166);
            tools.Children.Add(new Border
            {
                BorderThickness = new Thickness(0, tools.Children.Count > 1 ? 1 : 0, 0, 0),
                BorderBrush = Divider, Child = button,
            });
        }
        AddTool("编辑歌词", edit);
        AddTool("导出为 LRC 文件", export);
        AddTool("标记歌词有误", () => { wrong(); RefreshExternalState(); }, warning: true);

        _refresh.Add(() =>
        {
            var track = getTrack();
            title.Text = track?.Title ?? "等待播放";
            title.ToolTip = title.Text;
            artist.Text = track?.Artist ?? "";
            if (track?.Duration is { } duration)
                artist.Text += (artist.Text.Length > 0 ? " · " : "") + $"{(int)duration.TotalMinutes}:{duration.Seconds:00}";
            artist.Visibility = artist.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            artist.ToolTip = artist.Text;
            status.Text = summary();
            status.ToolTip = status.Text;
            cover.Source = _cover().Image;
            placeholder.Visibility = cover.Source == null ? Visibility.Visible : Visibility.Collapsed;
            offset.Text = $"{getOffset():+0.0;-0.0;0.0} 秒";
        });
        return page;
    }

    private void AddFontSettings(StackPanel page, StackPanel card, AppSettings settings, Action<FontFamily> onFontChanged)
    {
        var dropdownHost = new ContentControl { VerticalAlignment = VerticalAlignment.Center };
        Row(page, "歌词字体", dropdownHost);
        var import = SmallToolButton("选择文件");
        var openFolder = SmallToolButton("打开文件夹");
        var status = HintLabel("");
        var pageStatus = HintLabel("");
        var refresh = FlatButton("刷新列表", RefreshChoices);
        refresh.Foreground = Muted;
        refresh.Margin = new Thickness(0, 0, 12, 0);
        Row(card, "导入歌词字体", import, "选择或拖入 .ttf 或 .otf 文件");
        Row(card, "已导入的字体", new WrapPanel
        {
            VerticalAlignment = VerticalAlignment.Center, Children = { refresh, openFolder },
        });
        card.Background = Brushes.Transparent;
        page.Children.Add(pageStatus);
        card.Children.Add(status);
        void ShowStatus(string message)
        {
            status.Text = pageStatus.Text = message;
            status.Visibility = pageStatus.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        void ApplyFont(FontFamily font)
        {
            _lyricsFont = font;
            onFontChanged(font);
            RefreshExternalState();
        }

        void RefreshChoices()
        {
            var choices = ClassicLyricsFonts.GetChoices();
            var index = choices.ToList().FindIndex(choice => choice.Id == settings.ClassicLyricsFont);
            if (index < 0)
            {
                settings.ClassicLyricsFont = null;
                _save();
            }
            var dropdown = Dropdown(choices.Select(c => new Option(c.Label)).ToArray(), index, i =>
            {
                settings.ClassicLyricsFont = choices[i].Id;
                _save();
                ApplyFont(choices[i].Font);
                ShowStatus("");
            });
            AutomationProperties.SetName(dropdown, "歌词字体");
            dropdownHost.Content = dropdown;
            ApplyFont(choices[Math.Max(0, index)].Font);
            ShowStatus(index < 0 ? "找不到已选字体，已改用默认字体。" : "");
        }

        void ImportFont(string file)
        {
            try
            {
                var choice = ClassicLyricsFonts.Import(file);
                if (choice is null)
                {
                    ShowStatus("无法读取字体，请选择有效的 .ttf 或 .otf 文件。");
                    return;
                }
                settings.ClassicLyricsFont = choice.Id;
                _save();
                RefreshChoices();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                ShowStatus($"导入失败：{error.Message}");
            }
        }

        import.Click += (_, _) =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "导入歌词字体",
                Filter = "字体文件 (*.ttf;*.otf)|*.ttf;*.otf",
            };
            if (dialog.ShowDialog(this) == true) ImportFont(dialog.FileName);
        };
        openFolder.Click += (_, _) =>
        {
            try
            {
                Directory.CreateDirectory(ClassicLyricsFonts.DirectoryPath);
                Process.Start(new ProcessStartInfo(ClassicLyricsFonts.DirectoryPath) { UseShellExecute = true });
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
                ShowStatus($"无法打开字体文件夹：{error.Message}");
            }
        };
        void OnDragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }
        void OnDrop(object sender, DragEventArgs e)
        {
            e.Handled = true;
            if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } paths)
                ImportFont(paths[0]);
            else
                ShowStatus("请每次拖入一个字体文件。");
        }
        foreach (var target in new[] { page, card })
        {
            target.AllowDrop = true;
            target.PreviewDragOver += OnDragOver;
            target.PreviewDrop += OnDrop;
        }
        RefreshChoices();
    }

    private void AddNetEasePluginSettings(StackPanel host)
    {
        var hint = HintLabel("找不到网易云音乐时，先退出网易云并安装 BetterNCM，再用 Lyrx 安装 InfLink-rs。已有旧版 InfLink 时，请先停用。");
        hint.TextWrapping = TextWrapping.Wrap;
        host.Children.Add(hint);

        var actions = new WrapPanel { Margin = new Thickness(0, 5, 0, 0) };
        var openInstaller = SmallToolButton("下载 BetterNCM 安装器");
        var install = SmallToolButton("安装 InfLink-rs…");
        openInstaller.Margin = new Thickness(0, 4, 8, 4);
        actions.Children.Add(openInstaller);
        actions.Children.Add(install);
        host.Children.Add(actions);

        install.Click += (_, _) =>
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog
            {
                Title = "选择 BetterNCM 的 plugins 文件夹",
                AddToRecent = false,
            };
            if (Directory.Exists(NetEasePluginInstaller.DefaultPluginDirectory))
                dialog.InitialDirectory = NetEasePluginInstaller.DefaultPluginDirectory;
            if (dialog.ShowDialog(this) != true)
                return;

            try
            {
                var installed = NetEasePluginInstaller.Install(dialog.FolderName);
                var message = installed
                    ? "已复制 InfLink-rs。请从系统托盘退出并重新打开网易云，播放一首歌，再重新打开 Lyrx 的播放源设置。"
                    : "这个目录已安装相同版本的 InfLink-rs。";
                MessageBox.Show(this, message, "网易云音乐插件", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                MessageBox.Show(this, error.Message, "InfLink-rs 安装失败", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        };
        openInstaller.Click += (_, _) =>
        {
            const string url = "https://github.com/std-microblock/BetterNCM-Installer/releases/latest";
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (System.ComponentModel.Win32Exception)
            {
                MessageBox.Show(this, url, "BetterNCM 下载页", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        };
    }

    internal static Style CreateDarkScrollBarStyle() =>
        (Style)System.Windows.Markup.XamlReader.Parse("""
            <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                   xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                   TargetType="ScrollBar">
                <Setter Property="Width" Value="6"/>
                <Setter Property="MinWidth" Value="6"/>
                <Setter Property="Background" Value="Transparent"/>
                <Setter Property="Template">
                    <Setter.Value>
                        <ControlTemplate TargetType="ScrollBar">
                            <Grid Background="Transparent" Width="6" Margin="0,4,2,4">
                                <Track x:Name="PART_Track" IsDirectionReversed="True">
                                    <Track.Thumb>
                                        <Thumb>
                                            <Thumb.Template>
                                                <ControlTemplate TargetType="Thumb">
                                                    <Border Background="#4D4D4D" CornerRadius="3"/>
                                                </ControlTemplate>
                                            </Thumb.Template>
                                        </Thumb>
                                    </Track.Thumb>
                                </Track>
                            </Grid>
                        </ControlTemplate>
                    </Setter.Value>
                </Setter>
            </Style>
            """);

    private static SolidColorBrush FrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
}
