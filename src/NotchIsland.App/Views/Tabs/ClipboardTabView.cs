using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NotchIsland.App.Controls;
using NotchIsland.App.Services;
using NotchIsland.Core.Models;

namespace NotchIsland.App.Views.Tabs;

/// <summary>
/// Tab 5: Clipboard History (Screenshot 6) — Filter pills (All / Images / Files / Snippets),
/// Clear + Grid toggle, horizontal carousel with floating '>' chevron, color-coded card headers,
/// live cropped thumbnails, and monospace dimension/size footers.
/// </summary>
public sealed class ClipboardTabView : Grid
{
    private readonly AppController _app;
    private readonly StackPanel _filterRow;
    private readonly ScrollViewer _carouselScroll;
    private readonly Panel _itemsHost;
    private readonly WrapPanel _gridHost;
    private readonly ScrollViewer _gridScroll;
    private readonly Button _scrollRightBtn;

    private ClipboardItemKind? _activeFilter;
    private bool _isGridMode;

    public ClipboardTabView(AppController app)
    {
        _app = app;
        Margin = new Thickness(16, 4, 16, 10);

        RowDefinitions.Add(new RowDefinition { Height = new GridLength(36) });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // Top Filter & Action Bar
        var topBar = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        _filterRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(_filterRow, Dock.Left);
        topBar.Children.Add(_filterRow);

        var rightRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var clearBtn = new Button
        {
            Style = (Style)Application.Current.FindResource("IconButtonStyle"),
            Padding = new Thickness(8, 3, 8, 3),
            Content = new TextBlock { Text = "Clear", Foreground = new SolidColorBrush(Color.FromRgb(186, 186, 194)), FontSize = 12.5 }
        };
        clearBtn.Click += (_, _) => _app.Clipboard.ClearAll();

        var gridToggleBtn = new Button
        {
            Style = (Style)Application.Current.FindResource("IconButtonStyle"),
            Margin = new Thickness(4, 0, 0, 0),
            Padding = new Thickness(6),
            ToolTip = "Toggle carousel / grid view",
            Content = IconPaths.CreateStrokeIcon(IconPaths.Grid, 15, new SolidColorBrush(Color.FromRgb(196, 196, 204)))
        };
        gridToggleBtn.Click += (_, _) =>
        {
            _isGridMode = !_isGridMode;
            Refresh();
        };

        rightRow.Children.Add(clearBtn);
        rightRow.Children.Add(gridToggleBtn);
        DockPanel.SetDock(rightRow, Dock.Right);
        topBar.Children.Add(rightRow);

        Grid.SetRow(topBar, 0);
        Children.Add(topBar);

        // Content Host (Carousel + Floating Scroll Right Chevron + Alternate Grid)
        var bodyHost = new Grid();
        _itemsHost = new StackPanel { Orientation = Orientation.Horizontal };
        _carouselScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _itemsHost
        };
        _carouselScroll.PreviewMouseWheel += (_, e) =>
        {
            _carouselScroll.ScrollToHorizontalOffset(_carouselScroll.HorizontalOffset - e.Delta * 0.6);
            e.Handled = true;
        };
        bodyHost.Children.Add(_carouselScroll);

        _scrollRightBtn = new Button
        {
            Style = (Style)Application.Current.FindResource("IconButtonStyle"),
            Width = 30,
            Height = 30,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 2, 0),
            Content = new Border
            {
                Width = 28,
                Height = 28,
                CornerRadius = new CornerRadius(14),
                Background = new SolidColorBrush(Color.FromArgb(220, 48, 48, 54)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(55, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = "›",
                    Foreground = Brushes.White,
                    FontSize = 18,
                    Margin = new Thickness(1, -2, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            }
        };
        _scrollRightBtn.Click += (_, _) => _carouselScroll.ScrollToHorizontalOffset(_carouselScroll.HorizontalOffset + 150);
        bodyHost.Children.Add(_scrollRightBtn);

        _gridHost = new WrapPanel { Orientation = Orientation.Horizontal };
        _gridScroll = new ScrollViewer
        {
            Visibility = Visibility.Collapsed,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = _gridHost
        };
        bodyHost.Children.Add(_gridScroll);

        Grid.SetRow(bodyHost, 1);
        Children.Add(bodyHost);

        _app.Clipboard.HistoryChanged += () => Dispatcher.Invoke(Refresh);
        RebuildFilterPills();
        Refresh();
    }

    private void RebuildFilterPills()
    {
        _filterRow.Children.Clear();
        (string Label, ClipboardItemKind? Kind)[] filters =
        [
            ("All", null),
            ("Images", ClipboardItemKind.Image),
            ("Files", ClipboardItemKind.File),
            ("Snippets", ClipboardItemKind.Snippet)
        ];

        foreach (var (label, kind) in filters)
        {
            bool selected = _activeFilter == kind;
            var btn = new Button
            {
                Style = (Style)Application.Current.FindResource(selected ? "WhitePillButtonStyle" : "IslandPillButtonStyle"),
                Content = label,
                FontSize = 12,
                Padding = new Thickness(12, 4, 12, 4),
                Margin = new Thickness(0, 0, 6, 0)
            };
            btn.Click += (_, _) =>
            {
                _activeFilter = kind;
                RebuildFilterPills();
                Refresh();
            };
            _filterRow.Children.Add(btn);
        }
    }

    public void Refresh()
    {
        var items = _app.Clipboard.GetItems(_activeFilter);

        _carouselScroll.Visibility = _isGridMode ? Visibility.Collapsed : Visibility.Visible;
        _scrollRightBtn.Visibility = (!_isGridMode && items.Count > 3) ? Visibility.Visible : Visibility.Collapsed;
        _gridScroll.Visibility = _isGridMode ? Visibility.Visible : Visibility.Collapsed;

        var targetPanel = _isGridMode ? (Panel)_gridHost : _itemsHost;
        _itemsHost.Children.Clear();
        _gridHost.Children.Clear();

        if (items.Count == 0)
        {
            targetPanel.Children.Add(new TextBlock
            {
                Text = "Copy text, images, or files to see them here",
                Foreground = new SolidColorBrush(Color.FromRgb(136, 136, 144)),
                FontSize = 13,
                Margin = new Thickness(8, 48, 0, 0)
            });
            return;
        }

        var now = DateTimeOffset.Now;
        for (int i = 0; i < items.Count; i++)
        {
            targetPanel.Children.Add(BuildCard(items[i], i == 0, now));
        }
    }

    private FrameworkElement BuildCard(ClipboardItem item, bool isNewest, DateTimeOffset now)
    {
        var (headerBg, accentColor, kindLabel, iconData) = item.Kind switch
        {
            ClipboardItemKind.Image => (Color.FromRgb(22, 56, 35), Color.FromRgb(52, 211, 153), "Image", IconPaths.Image),
            ClipboardItemKind.File => (Color.FromRgb(20, 42, 68), Color.FromRgb(56, 189, 248), "Files", IconPaths.Folder),
            _ => (Color.FromRgb(48, 38, 22), Color.FromRgb(245, 158, 11), "Snippet", IconPaths.Clipboard)
        };

        var mono = (FontFamily)Application.Current.FindResource("MonoFont");
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(24) });

        // Header banner
        var hdr = new Border
        {
            Background = new SolidColorBrush(headerBg),
            Padding = new Thickness(8, 0, 8, 0)
        };
        var hdrRow = new DockPanel();
        var leftBadge = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        leftBadge.Children.Add(IconPaths.CreateStrokeIcon(iconData, 13, new SolidColorBrush(accentColor), 1.8));
        leftBadge.Children.Add(new TextBlock
        {
            Text = kindLabel,
            Foreground = new SolidColorBrush(accentColor),
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(5, 0, 0, 0)
        });
        DockPanel.SetDock(leftBadge, Dock.Left);
        hdrRow.Children.Add(leftBadge);

        string timeText = NotificationGroup.FormatRelativeTime(item.CapturedAt, now);
        hdrRow.Children.Add(new TextBlock
        {
            Text = isNewest ? "• Now" : timeText,
            Foreground = isNewest ? Brushes.White : new SolidColorBrush(Color.FromRgb(164, 174, 168)),
            FontSize = 11,
            FontWeight = isNewest ? FontWeights.SemiBold : FontWeights.Normal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        });
        hdr.Child = hdrRow;
        Grid.SetRow(hdr, 0);
        root.Children.Add(hdr);

        // Preview Body
        FrameworkElement body;
        if (item.Kind == ClipboardItemKind.Image && !string.IsNullOrEmpty(item.ImageCachePath) && File.Exists(item.ImageCachePath))
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.DecodePixelWidth = 180;
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(item.ImageCachePath);
            bmp.EndInit();
            bmp.Freeze();
            body = new Image { Source = bmp, Stretch = Stretch.UniformToFill };
        }
        else if (item.Kind == ClipboardItemKind.File)
        {
            body = new TextBlock
            {
                Text = string.Join("\n", item.FilePaths.Take(4).Select(System.IO.Path.GetFileName)),
                Foreground = new SolidColorBrush(Color.FromRgb(215, 215, 224)),
                FontSize = 11,
                Margin = new Thickness(8, 6, 8, 4),
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
        }
        else
        {
            body = new TextBlock
            {
                Text = item.TextContent ?? string.Empty,
                Foreground = new SolidColorBrush(Color.FromRgb(218, 218, 226)),
                FontSize = 11.5,
                Margin = new Thickness(8, 6, 8, 4),
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
        }
        var bodyClip = new Border { ClipToBounds = true, Background = new SolidColorBrush(Color.FromRgb(16, 16, 19)), Child = body };
        Grid.SetRow(bodyClip, 1);
        root.Children.Add(bodyClip);

        // Footer metadata strip
        var footer = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(24, 24, 28)),
            Padding = new Thickness(8, 0, 8, 0),
            Child = new TextBlock
            {
                Text = item.FooterLabel,
                FontFamily = mono,
                Foreground = new SolidColorBrush(Color.FromRgb(158, 158, 166)),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            }
        };
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);

        var card = new Border
        {
            Width = _isGridMode ? 156 : 148,
            Height = 148,
            Margin = new Thickness(0, 0, 10, _isGridMode ? 10 : 0),
            CornerRadius = new CornerRadius(14),
            ClipToBounds = true,
            BorderBrush = isNewest
                ? new SolidColorBrush(Color.FromRgb(235, 235, 240))
                : new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
            BorderThickness = new Thickness(isNewest ? 1.5 : 1),
            Cursor = Cursors.Hand,
            ToolTip = "Click to copy back to clipboard",
            Child = root
        };

        card.MouseLeftButtonUp += (_, _) =>
        {
            _app.Clipboard.RestoreToClipboard(item);
            _app.ShowTransientNotice("Copied to clipboard", item.FooterLabel, "#34D399");
        };

        var ctx = new ContextMenu();
        var del = new MenuItem { Header = "Remove item" };
        del.Click += (_, _) => _app.Clipboard.DeleteItem(item.Id);
        ctx.Items.Add(del);
        card.ContextMenu = ctx;

        return card;
    }
}
