using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using Musebase.Windows.Services;
using Path = System.Windows.Shapes.Path;

namespace Musebase.Windows;

internal sealed partial class ClassicSettingsWindow
{
    private static readonly Brush Muted = FrozenBrush(179, 179, 179);
    private static readonly Brush Divider = FrozenBrush(48, 48, 48);
    private static readonly Brush Sidebar = FrozenBrush(9, 9, 9);
    private static readonly Brush Active = FrozenBrush(35, 35, 35);
    private static readonly Brush BgInput = FrozenBrush(38, 38, 38);
    private readonly List<Action> _refresh = new();
    private bool _syncing;
    private sealed record Option(string Label, Brush? Swatch = null);

    private void BuildWindow(params (string Title, string Icon, StackPanel Page)[] pages)
    {
        Title = "设置 · Lyrx";
        Icon = TrayIcon.LoadAppIcon();
        var area = SystemParameters.WorkArea;
        MinWidth = Math.Min(600, area.Width);
        MinHeight = Math.Min(430, area.Height);
        Width = Math.Min(920, area.Width);
        Height = Math.Min(650, area.Height);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResize;
        Background = FrozenBrush(18, 18, 18);
        Foreground = Brushes.White;
        FontFamily = ClassicLyricsFonts.Body;
        UseLayoutRounding = true;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 0, GlassFrameThickness = new Thickness(0),
            ResizeBorderThickness = new Thickness(5), CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false,
        });
        SourceInitialized += (_, _) =>
        {
            try
            {
                var pref = DwmwcpRound;
                _ = DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, DwmwaWindowCornerPreference, ref pref, sizeof(int));
            }
            catch (EntryPointNotFoundException) { }
        };

        var root = new Grid { Background = Background };
        Content = root;
        root.ColumnDefinitions.Add(new() { Width = new GridLength(226, GridUnitType.Star), MinWidth = 164, MaxWidth = 246 });
        root.ColumnDefinitions.Add(new() { Width = new GridLength(694, GridUnitType.Star) });
        var sidebar = new DockPanel { Background = Sidebar, LastChildFill = false };
        root.Children.Add(sidebar);
        var title = Label("设置", 28, FontWeights.Bold);
        title.Margin = new Thickness(23, 25, 0, 20);
        DockPanel.SetDock(title, Dock.Top);
        sidebar.Children.Add(title);

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(30, 5, 34, 26),
            Margin = new Thickness(0, 36, 0, 0),
        };
        Grid.SetColumn(scroll, 1);
        root.Children.Add(scroll);
        var drag = new Border { Background = Brushes.Transparent, Height = 36, VerticalAlignment = VerticalAlignment.Top };
        Grid.SetColumnSpan(drag, 2);
        root.Children.Add(drag);
        void Drag(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed) DragMove();
        }
        drag.MouseLeftButtonDown += Drag;
        title.MouseLeftButtonDown += Drag;
        var close = FlatButton(Glyph("M4 4L16 16M16 4L4 16", 20), Close);
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.HorizontalContentAlignment = HorizontalAlignment.Center;
        close.VerticalAlignment = VerticalAlignment.Top;
        close.Width = 36;
        close.Margin = new Thickness(0, 4, 8, 0);
        close.Foreground = Muted;
        close.ToolTip = "关闭 (Esc)";
        AutomationProperties.SetName(close, "关闭");
        Grid.SetColumn(close, 1);
        root.Children.Add(close);

        var links = new List<Button>();
        void ShowPage(int index)
        {
            for (int i = 0; i < links.Count; ++i)
            {
                var link = links[i];
                link.Background = i == index ? Active : Brushes.Transparent;
                link.Foreground = i == index ? Brushes.White : Muted;
                link.FontWeight = i == index ? FontWeights.Bold : FontWeights.Normal;
            }
            scroll.Content = pages[index].Page;
            scroll.ScrollToTop();
            RefreshExternalState();
        }
        for (int i = 0; i < pages.Length; ++i)
        {
            var index = i;
            var (caption, path, page) = pages[i];
            var heading = Label(caption, 32, FontWeights.Bold);
            heading.Margin = new Thickness(0, 0, 0, 24);
            page.Children.Insert(0, heading);
            var icon = Glyph(path, 23);
            icon.Margin = new Thickness(0, 0, 17, 0);
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(icon);
            content.Children.Add(new TextBlock { Text = caption, VerticalAlignment = VerticalAlignment.Center });
            var link = FlatButton(content, () => ShowPage(index));
            link.FontSize = 16;
            link.Height = 50;
            link.Padding = new Thickness(23, 0, 0, 0);
            AutomationProperties.SetName(link, caption);
            var last = i == pages.Length - 1;
            DockPanel.SetDock(link, last ? Dock.Bottom : Dock.Top);
            link.Margin = new Thickness(0, 0, 0, last ? 14 : 0);
            links.Add(link);
            sidebar.Children.Add(link);
        }
        ShowPage(0);
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && !e.Handled)
            {
                Close();
                e.Handled = true;
            }
        };
    }

    private static FrameworkElement Glyph(string data, double size)
    {
        var path = new Path
        {
            Data = Geometry.Parse(data), StrokeThickness = 1.85, StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
        };
        path.SetBinding(Path.StrokeProperty, new System.Windows.Data.Binding(nameof(Foreground)) { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1) });
        return new Viewbox { Width = size, Height = size, Child = new Grid { Width = 24, Height = 24, Children = { path } } };
    }

    private static TextBlock Label(string text, double size = 16, FontWeight? weight = null) =>
        new() { Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center };

    private static TextBlock HintLabel(string text) => new()
    {
        Text = text, FontSize = 13, Foreground = Muted, TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 3, 0, 0), VerticalAlignment = VerticalAlignment.Center,
    };

    private static StackPanel Group(StackPanel parent, string title)
    {
        var panel = new StackPanel { Margin = new Thickness(0, parent.Children.Count == 0 ? 0 : 27, 0, 0) };
        var label = Label(title, 18, FontWeights.Bold);
        label.Margin = new Thickness(0, 0, 0, 7);
        panel.Children.Add(label);
        parent.Children.Add(panel);
        return panel;
    }

    private static Border Row(StackPanel parent, string name, FrameworkElement control, string? hint = null)
    {
        var label = Label(name);
        label.TextWrapping = TextWrapping.Wrap;
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        text.Children.Add(label);
        if (hint != null) text.Children.Add(HintLabel(hint));
        AutomationProperties.SetName(control, name);
        var grid = new Grid { MinHeight = hint == null ? 55 : 70 };
        grid.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        Grid.SetColumn(control, 1);
        grid.Children.Add(text);
        grid.Children.Add(control);
        grid.SizeChanged += (_, _) => control.MaxWidth = Math.Max(96, grid.ActualWidth * .60);
        var separator = parent.Children.Count > 0 && parent.Children[parent.Children.Count - 1] is Border { Child: Grid };
        var row = new Border
        {
            BorderBrush = Divider, BorderThickness = new Thickness(0, separator ? 1 : 0, 0, 0), Child = grid,
        };
        parent.Children.Add(row);
        return row;
    }

    private Button FlatButton(object content, Action click)
    {
        var button = new Button { Content = content, Style = (Style)FindResource("FlatButton") };
        button.Click += (_, _) => click();
        return button;
    }

    private static Button SmallToolButton(string label) => new() { Content = label };

    private Button Link(string name, Action click)
    {
        var panel = new DockPanel();
        var arrow = Glyph("M9 5L16 12L9 19", 18);
        DockPanel.SetDock(arrow, Dock.Right);
        panel.Children.Add(arrow);
        panel.Children.Add(Label(name, 15));
        var button = FlatButton(panel, click);
        AutomationProperties.SetName(button, name);
        return button;
    }

    private CheckBox Toggle(Func<bool> read, Action<bool> write)
    {
        var box = new CheckBox { IsChecked = read() };
        box.Click += (_, _) =>
        {
            if (_syncing) return;
            write(box.IsChecked == true);
            SaveAndNotify();
        };
        _refresh.Add(() => box.IsChecked = read());
        return box;
    }

    private ComboBox Dropdown(IReadOnlyList<Option> items, int selected, Action<int> select)
    {
        var box = new ComboBox
        {
            ItemsSource = items, ItemTemplate = (DataTemplate)FindResource("Option"),
            SelectedIndex = Math.Max(0, selected),
        };
        TextSearch.SetTextPath(box, nameof(Option.Label));
        box.SelectionChanged += (_, _) =>
        {
            if (!_syncing && box.SelectedIndex >= 0) select(box.SelectedIndex);
        };
        return box;
    }

    private ComboBox Choice<T>(IReadOnlyList<(T Id, string Label)> choices, Func<T> read, Action<T> write)
    {
        int Index()
        {
            var value = read();
            for (var i = 0; i < choices.Count; i++)
                if (EqualityComparer<T>.Default.Equals(choices[i].Id, value) ||
                    (value is string a && choices[i].Id is string b && a.Equals(b, StringComparison.OrdinalIgnoreCase)))
                    return i;
            return 0;
        }
        var box = Dropdown(choices.Select(c => new Option(c.Label)).ToArray(), Index(), i =>
        {
            write(choices[i].Id);
            SaveAndNotify();
        });
        _refresh.Add(() => box.SelectedIndex = Index());
        return box;
    }
}
