using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Musebase.Windows.Services;
using Musebase.Core;
using Musebase.Core.Search;
using Musebase.Engine;

namespace Musebase.Windows;

public sealed partial class SearchWindow : Window
{
    private static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(184,184,184));
    private static readonly Brush Surface = new SolidColorBrush(Color.FromRgb(31,31,31));
    private static readonly Brush Accent = ClassicPlaybackSlider.Accent;
    private readonly LyricsCoordinator _coordinator;
    private readonly TrackInfo? _target;
    private readonly Func<TimeSpan?> _position;
    private readonly Action _export;
    private readonly Action<TrackInfo,double> _saveOffset;
    private readonly Button _backup;
    private readonly TextBox _titleBox;
    private readonly TextBox _artistBox;
    private readonly ListBox _resultList = new() { Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
    private readonly StackPanel _lines = new() { Margin = new Thickness(18,22,18,22) };
    private readonly ScrollViewer _preview;
    private readonly Button _searchButton;
    private readonly Button _applyButton;
    private readonly StackPanel _adjust = new() { Orientation = Orientation.Horizontal };
    private readonly TextBlock _offset = Label("",14);
    private readonly TextBlock _statusText = Label("",13,Muted);
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly Dictionary<int,TextBlock> _cues = new();
    private CancellationTokenSource? _cts;
    private int? _active;
    private bool _follow = true;
    private bool _expired;
    private bool _applying;
    private double _draftOffset;
    private Lyrics? Selected => (_resultList.SelectedItem as ListBoxItem)?.Tag as Lyrics;

    public SearchWindow(LyricsCoordinator coordinator, Func<TimeSpan?> position, Action export, Action<TrackInfo,double> saveOffset)
    {
        _coordinator = coordinator;
        _target = coordinator.CurrentTrack;
        _position = position;
        _export = export;
        _saveOffset = saveOffset;
        Title = "搜索与校准歌词";
        Width = 960;
        Height = 620;
        MinWidth = 730;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = ClassicLyricsFonts.Body;
        Background = new SolidColorBrush(Color.FromRgb(18,18,18));
        Foreground = Brushes.White;
        Resources[typeof(ScrollBar)] = ClassicSettingsWindow.CreateDarkScrollBarStyle();
        var root = new DockPanel { Margin = new Thickness(20) };
        void DockChild(UIElement element, Dock edge)
        {
            DockPanel.SetDock(element, edge);
            root.Children.Add(element);
        }
        var heading = Label(Title,22);
        heading.FontWeight = FontWeights.Bold;
        DockChild(heading,Dock.Top);
        var query = new Grid { Margin = new Thickness(0,16,0,10) };
        query.ColumnDefinitions.Add(new ColumnDefinition());
        query.ColumnDefinitions.Add(new ColumnDefinition());
        query.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _titleBox = Input(_target?.Title ?? "", "曲名");
        _artistBox = Input(_target?.Artist ?? "", "歌手");
        _searchButton = ControlButton("搜索");
        _searchButton.IsDefault = true;
        _searchButton.Click += async (_, _) => await RunSearchAsync();
        Grid.SetColumn(_artistBox,1);
        Grid.SetColumn(_searchButton,2);
        query.Children.Add(_titleBox);
        query.Children.Add(_artistBox);
        query.Children.Add(_searchButton);
        DockChild(query,Dock.Top);
        _statusText.Margin = new Thickness(0,0,0,12);
        DockChild(_statusText,Dock.Top);

        var actions = new DockPanel { Margin = new Thickness(0,16,0,0) };
        _applyButton = ControlButton("应用所选歌词", true);
        _applyButton.IsEnabled = false;
        _applyButton.Click += async (_, _) => await ApplySelectedAsync();
        DockPanel.SetDock(_applyButton,Dock.Right);
        actions.Children.Add(_applyButton);
        _backup = ControlButton("导出原歌词");
        _backup.Click += (_, _) => { if (CheckTarget()) _export(); };
        _backup.IsEnabled = coordinator.LyricsFor(_target) != null;
        DockPanel.SetDock(_backup,Dock.Right);
        actions.Children.Add(_backup);
        void AdjustButton(string label, Action click)
        {
            var button = ControlButton(label);
            button.Click += (_, _) => click();
            _adjust.Children.Add(button);
        }
        AdjustButton("延后 0.1s", () => Adjust(-0.1));
        _offset.Width = 76;
        _offset.TextAlignment = TextAlignment.Center;
        _offset.ToolTip = "此曲偏移，应用后保存";
        _adjust.Children.Add(_offset);
        AdjustButton("提前 0.1s", () => Adjust(0.1));
        AdjustButton("归零", () => Adjust(-_draftOffset));
        AdjustButton("跟随播放", () => { _follow = true; UpdateCue(true); });
        _adjust.IsEnabled = false;
        actions.Children.Add(_adjust);
        DockChild(actions,Dock.Bottom);

        var columns = new Grid();
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.93, GridUnitType.Star) });
        columns.ColumnDefinitions.Add(new ColumnDefinition());
        ScrollViewer.SetHorizontalScrollBarVisibility(_resultList,ScrollBarVisibility.Disabled);
        _resultList.SelectionChanged += (_, _) => UpdatePreview();
        _resultList.Margin = new Thickness(0,0,12,0);
        _preview = new ScrollViewer
        {
            Content = _lines,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            OpacityMask = new LinearGradientBrush(new GradientStopCollection
            {
                new(Colors.Transparent,0), new(Colors.Black,.055),
                new(Colors.Black,.945), new(Colors.Transparent,1),
            },90),
        };
        _preview.PreviewMouseWheel += (_,_) => _follow = false;
        _preview.PreviewMouseDown += (_,_) => _follow = false;
        _preview.PreviewKeyDown += (_,_) => _follow = false;
        var panel = new Border { Background = Surface, CornerRadius = new CornerRadius(8), Child = _preview };
        Grid.SetColumn(panel,1);
        columns.Children.Add(_resultList);
        columns.Children.Add(panel);
        root.Children.Add(columns);
        Content = new Border { Background = Background, Child = root };
        _clock.Tick += (_,_) => { if (CheckTarget()) UpdateCue(false); };
        _coordinator.StatusChanged += OnStatusChanged;
        Closed += (_, _) =>
        {
            _expired = true;
            _clock.Stop();
            _coordinator.StatusChanged -= OnStatusChanged;
            _cts?.Cancel();
        };
        Loaded += async (_, _) =>
        {
            if (!CheckTarget()) return;
            _clock.Start();
            if (_titleBox.Text.Trim().Length > 0) await RunSearchAsync();
        };
    }

    private static TextBlock Label(string text, double size, Brush? color = null) => new()
    {
        Text = text, FontSize = size, Foreground = color ?? Brushes.White,
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
    };

    private static TextBox Input(string text, string name)
    {
        var box = new TextBox
        {
            Text = text, ToolTip = name, Foreground = Brushes.White, CaretBrush = Brushes.White,
            Background = Surface, BorderThickness = new Thickness(0), VerticalContentAlignment = VerticalAlignment.Center,
            FontSize = 15, Padding = new Thickness(10,6,10,6), Margin = new Thickness(0,0,10,0),
        };
        System.Windows.Automation.AutomationProperties.SetName(box,name);
        return box;
    }

    private static Button ControlButton(string label, bool primary = false)
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, primary ? Accent : new SolidColorBrush(Color.FromRgb(48,48,48)));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(18));
        border.SetValue(Border.PaddingProperty, new Thickness(13,8,13,8));
        border.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
        var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(OpacityProperty,0.8));
        var disabled = new Trigger { Property = IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(OpacityProperty,0.4));
        template.Triggers.Add(hover);
        template.Triggers.Add(disabled);
        return new Button
        {
            Content = label, Template = template, Foreground = primary ? Brushes.Black : Brushes.White,
            FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0,0,6,0),
            Cursor = System.Windows.Input.Cursors.Hand
        };
    }

    private void OnStatusChanged(LyricsStatus _)
    {
        if (CheckTarget()) _backup.IsEnabled = !_applying && _coordinator.LyricsFor(_target) != null;
    }

    private bool CheckTarget()
    {
        if (_expired) return false;
        if (_target?.SameVersion(_coordinator.CurrentTrack) == true) return true;
        _expired = true;
        _clock.Stop();
        _cts?.Cancel();
        _resultList.Items.Clear();
        _backup.IsEnabled = _applyButton.IsEnabled = _searchButton.IsEnabled = _adjust.IsEnabled = false;
        _statusText.Text = Loc.T(_target is null ? "search.status.noTrack" : "search.status.changed");
        return false;
    }

    private async Task RunSearchAsync()
    {
        var title = _titleBox.Text.Trim();
        if (title.Length == 0 || !CheckTarget() || _applying) return;
        _cts?.Cancel();
        using var cts = new CancellationTokenSource();
        _cts = cts;
        _searchButton.IsEnabled = false;
        _statusText.Text = Loc.T("search.status.searching");
        _resultList.Items.Clear();
        try
        {
            var request = LyricsSearchRequest.ByInfo(title, _artistBox.Text.Trim(), _target?.Duration?.TotalSeconds ?? 0, limit: 6);
            var results = await _coordinator.SearchCandidatesAsync(request, cts.Token);
            if (!cts.IsCancellationRequested && CheckTarget()) ShowResults(results);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
        catch (Exception e)
        {
            if (CheckTarget()) _statusText.Text = Loc.T("search.status.fail", ("error", e.Message));
        }
        finally
        {
            if (_cts == cts)
            {
                _cts = null;
                _searchButton.IsEnabled = !_expired;
            }
        }
    }

    private static double? DurationDelta(Lyrics lyrics, TrackInfo? target) =>
        target?.Duration is { TotalSeconds: > 0 } duration && lyrics.Length is > 0 and < 86400
            ? lyrics.Length - duration.TotalSeconds : null;

    private static double MatchRank(Lyrics lyrics, TrackInfo? target)
    {
        var sameAlbum = !string.IsNullOrWhiteSpace(target?.Album)
            && string.Equals(lyrics.IdTags.GetValueOrDefault(Lyrics.TagAlbum)?.Trim(), target.Album.Trim(), StringComparison.OrdinalIgnoreCase);
        var delta = DurationDelta(lyrics, target);
        // 未知时长不计作精确匹配，也不丢弃任何版本。
        return lyrics.Quality() + (sameAlbum ? .08 : 0)
            + (delta is double d ? Math.Abs(d) <= 2 ? .05 : Math.Abs(d) > 10 ? -.18 : 0 : 0);
    }

    private void ShowResults(IEnumerable<Lyrics> results)
    {
        _resultList.Items.Clear();
        foreach (var lyrics in results.OrderByDescending(l => MatchRank(l,_target)))
        {
            var title = lyrics.IdTags.GetValueOrDefault(Lyrics.TagTitle) ?? _titleBox.Text;
            var artist = lyrics.IdTags.GetValueOrDefault(Lyrics.TagArtist) ?? _artistBox.Text;
            var album = lyrics.IdTags.GetValueOrDefault(Lyrics.TagAlbum);
            var delta = DurationDelta(lyrics, _target);
            var timing = delta is double d ? $"时长差 {d:+0.0;-0.0;0.0}s" : "时长差未知";
            var tags = new List<string> { lyrics.Metadata.ServiceName ?? "未知来源", timing };
            if (lyrics.Lines.Any(l => l.Attachments.GetInlineTimeTags()?.Tags.Count > 0)) tags.Add("逐字");
            if (lyrics.HasTranslation()) tags.Add("译文");
            var stack = new StackPanel { Margin = new Thickness(14,10,14,10) };
            var name = Label(title,16);
            name.FontWeight = FontWeights.Bold;
            stack.Children.Add(name);
            stack.Children.Add(Label(string.IsNullOrEmpty(album) ? artist : artist + "  ·  " + album,13,Muted));
            var detail = Label(string.Join("   ·   ", tags),13,Math.Abs(delta ?? 0) > 10 ? Brushes.SandyBrown : Muted);
            detail.Margin = new Thickness(0,6,0,0);
            stack.Children.Add(detail);
            var card = new Border { Child = stack, CornerRadius = new CornerRadius(8), Background = Brushes.Transparent };
            var item = new ListBoxItem
            {
                Tag = lyrics, Content = card, Template = new ControlTemplate(typeof(ListBoxItem))
                    { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) },
                Margin = new Thickness(0,0,0,3), ToolTip = $"{title} · {artist}   {lyrics.Lines.Count} 行   质量 {lyrics.Quality():0.00}"
            };
            void Paint()
            {
                card.Background = item.IsSelected ? new SolidColorBrush(Color.FromRgb(43,43,43))
                    : item.IsMouseOver ? Surface : Brushes.Transparent;
                name.Foreground = item.IsSelected ? Accent : Brushes.White;
            }
            item.Selected += (_,_) => Paint();
            item.Unselected += (_,_) => Paint();
            item.MouseEnter += (_,_) => Paint();
            item.MouseLeave += (_,_) => Paint();
            System.Windows.Automation.AutomationProperties.SetName(item, $"{title} {artist} {detail.Text}");
            _resultList.Items.Add(item);
        }
        var count = _resultList.Items.Count;
        _statusText.Text = count == 0 ? Loc.T("search.status.none")
            : $"{count} 个版本，按匹配度排序    ·    选择版本预览，应用后保存此曲偏移";
        if (count > 0) _resultList.SelectedIndex = 0;
    }

    private void UpdatePreview()
    {
        _lines.Children.Clear();
        _cues.Clear();
        _active = null;
        _offset.Text = "";
        _applyButton.IsEnabled = _adjust.IsEnabled = !_expired && !_applying && Selected?.HasDisplayableLine() == true;
        if (Selected is not { } lyrics) return;
        var lang = _coordinator.TargetLanguage?.ToLowerInvariant();
        for (int i = 0; i < lyrics.Lines.Count; i++)
        {
            var line = lyrics.Lines[i];
            if (!line.Enabled) continue;
            var tr = string.IsNullOrEmpty(lang) ? line.Attachments.Translation() : line.Attachments.Translation(lang, null);
            var cue = Label("",17,Muted);
            cue.FontWeight = FontWeights.Bold;
            cue.TextWrapping = TextWrapping.Wrap;
            cue.Margin = new Thickness(0,9,0,9);
            cue.Inlines.Add(new System.Windows.Documents.Run(line.TimeTag + "   ") { FontSize = 12, FontWeight = FontWeights.Normal });
            cue.Inlines.Add(line.Content);
            if (!string.IsNullOrWhiteSpace(tr))
                cue.Inlines.Add(new System.Windows.Documents.Run("\n" + tr) { FontSize = 14, FontWeight = FontWeights.Normal });
            _lines.Children.Add(cue);
            _cues[i] = cue;
        }
        _draftOffset = _coordinator.TrackOffsetSeconds;
        _preview.ScrollToTop();
        Adjust(0);
    }

    private void Adjust(double change)
    {
        _draftOffset = Math.Clamp(Math.Round(_draftOffset + change,2), -60,60);
        _offset.Text = $"{_draftOffset:+0.00;-0.00;0.00}s";
        _follow = true;
        UpdateCue(true);
    }

    private static int? CueAt(Lyrics lyrics, double seconds, double global, double local) =>
        lyrics.LineIndexesAt(seconds + lyrics.TimeDelay + global + local).CurrentIndex;

    private void UpdateCue(bool force)
    {
        if (Selected is not { } lyrics) return;
        var position = _position();
        var index = position.HasValue ? CueAt(lyrics,position.Value.TotalSeconds,_coordinator.ManualOffsetSeconds,_draftOffset) : null;
        if (!force && index == _active) return;
        if (_active is int old && _cues.TryGetValue(old,out var last)) last.Foreground = Muted;
        _active = index;
        if (index is not int i || !_cues.TryGetValue(i,out var cue))
        {
            if (_follow) _preview.ScrollToTop();
            return;
        }
        cue.Foreground = Accent;
        if (!_follow) return;
        _preview.UpdateLayout();
        _preview.ScrollToVerticalOffset(Math.Max(0, cue.TranslatePoint(new Point(), _lines).Y - _preview.ViewportHeight * .4));
    }

    private async Task ApplySelectedAsync()
    {
        if (_applying || !_applyButton.IsEnabled || !CheckTarget() || _target is null || Selected is not { } lyrics) return;
        var previous = _coordinator.LyricsFor(_target);
        var warning = previous?.Metadata.IsManualSelection == true
            ? "当前歌词已手动选择或编辑。要保留原稿，请取消并先导出原歌词。\n\n" : "";
        var source = lyrics.Metadata.ServiceName ?? "未知来源";
        if (MessageBox.Show(this, $"{warning}将「{source}」的歌词用于《{_target.Title}》并保存此曲偏移 {_offset.Text}？",
            "确认应用歌词", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK
            || !CheckTarget()) return;
        if (!ReferenceEquals(previous, _coordinator.LyricsFor(_target)))
        {
            _statusText.Text = Loc.T("search.status.changed");
            return;
        }

        _applying = true;
        _backup.IsEnabled = _applyButton.IsEnabled = _adjust.IsEnabled = _resultList.IsEnabled = _searchButton.IsEnabled = false;
        _statusText.Text = "正在应用歌词…";
        try
        {
            var applied = await _coordinator.UseLyricsAsync(_target, lyrics);
            if (applied && _target.SameVersion(_coordinator.CurrentTrack))
            {
                _saveOffset(_target,_draftOffset);
                if (!_expired) Close();
            }
            else if (CheckTarget()) _statusText.Text = Loc.T("search.status.changed");
        }
        catch (Exception e)
        {
            if (CheckTarget()) _statusText.Text = "应用失败 · " + e.Message;
        }
        finally
        {
            _applying = false;
            if (!_expired)
            {
                _backup.IsEnabled = _coordinator.LyricsFor(_target) != null;
                _applyButton.IsEnabled = _adjust.IsEnabled = _resultList.IsEnabled = _searchButton.IsEnabled = true;
            }
        }
    }
}
