using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using NotchIsland.App.Controls;
using NotchIsland.App.Services;
using NotchIsland.Core.Models;

namespace NotchIsland.App.Views.Tabs;

/// <summary>
/// Tab 4: Shelf / File Drop (Screenshot 5) — Header "Shelf" + white "Send to phone" pill + export button,
/// dashed drag-and-drop dropzone with overlapping doc/photo/folder line art, and full OLE Drag-In & Drag-Out!
/// </summary>
public sealed class ShelfTabView : Grid
{
    private readonly AppController _app;
    private readonly Grid _emptyDropzone;
    private readonly ScrollViewer _populatedScroll;
    private readonly WrapPanel _filesPanel;
    private readonly Action _openPhoneTab;

    public ShelfTabView(AppController app, Action openPhoneTab)
    {
        _app = app;
        _openPhoneTab = openPhoneTab;
        AllowDrop = true;
        Margin = new Thickness(18, 4, 18, 12);

        RowDefinitions.Add(new RowDefinition { Height = new GridLength(36) });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // Header Row: "Shelf" | [📱 Send to phone] [⬇]
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var title = new TextBlock
        {
            Text = "Shelf",
            Foreground = Brushes.White,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(title, Dock.Left);
        header.Children.Add(title);

        var rightActions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var sendBtnContent = new StackPanel { Orientation = Orientation.Horizontal };
        sendBtnContent.Children.Add(IconPaths.CreateStrokeIcon(IconPaths.Phone, 14, new SolidColorBrush(Color.FromRgb(18, 18, 22)), 1.9));
        sendBtnContent.Children.Add(new TextBlock
        {
            Text = "Send to phone",
            Margin = new Thickness(7, 0, 0, 0),
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold
        });

        var sendBtn = new Button
        {
            Style = (Style)Application.Current.FindResource("WhitePillButtonStyle"),
            Padding = new Thickness(14, 5, 14, 5),
            Content = sendBtnContent
        };
        sendBtn.Click += (_, _) =>
        {
            _app.PhoneTransfer.Start();
            _openPhoneTab();
        };

        var exportBtn = new Button
        {
            Style = (Style)Application.Current.FindResource("IconButtonStyle"),
            Margin = new Thickness(6, 0, 0, 0),
            Padding = new Thickness(7, 5, 7, 5),
            ToolTip = "Save all shelf files to Downloads",
            Content = IconPaths.CreateStrokeIcon(IconPaths.Download, 16, new SolidColorBrush(Color.FromRgb(206, 206, 214)))
        };
        exportBtn.Click += (_, _) => _app.ExportAllShelfFilesToDownloads();

        rightActions.Children.Add(sendBtn);
        rightActions.Children.Add(exportBtn);
        DockPanel.SetDock(rightActions, Dock.Right);
        header.Children.Add(rightActions);

        Grid.SetRow(header, 0);
        Children.Add(header);

        // Body: Empty Dashed Dropzone
        _emptyDropzone = BuildEmptyDropzone();
        Grid.SetRow(_emptyDropzone, 1);
        Children.Add(_emptyDropzone);

        // Body: Populated Files Grid
        _filesPanel = new WrapPanel { Orientation = Orientation.Horizontal };
        _populatedScroll = new ScrollViewer
        {
            Visibility = Visibility.Collapsed,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = _filesPanel
        };
        Grid.SetRow(_populatedScroll, 1);
        Children.Add(_populatedScroll);

        DragOver += OnDragOver;
        Drop += OnDrop;
        _app.ShelfFiles.CollectionChanged += (_, _) => Refresh();
        Refresh();
    }

    private Grid BuildEmptyDropzone()
    {
        var g = new Grid { Cursor = Cursors.Hand };
        var dashedBorder = new Rectangle
        {
            RadiusX = 16,
            RadiusY = 16,
            Stroke = new SolidColorBrush(Color.FromArgb(62, 255, 255, 255)),
            StrokeThickness = 1.4,
            StrokeDashArray = [5, 4],
            Fill = new SolidColorBrush(Color.FromArgb(10, 255, 255, 255))
        };
        g.Children.Add(dashedBorder);

        var inner = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        // Stylized overlapping photo/doc/folder line art (matches Screenshot 5!)
        var art = new Canvas { Width = 104, Height = 64, Margin = new Thickness(0, 0, 20, 0), Opacity = 0.28 };
        var photoRect = new Border
        {
            Width = 42,
            Height = 48,
            CornerRadius = new CornerRadius(5),
            BorderBrush = Brushes.White,
            BorderThickness = new Thickness(1.2),
            RenderTransform = new RotateTransform(-10)
        };
        Canvas.SetLeft(photoRect, 4);
        Canvas.SetTop(photoRect, 8);
        art.Children.Add(photoRect);

        var docRect = new Border
        {
            Width = 40,
            Height = 48,
            CornerRadius = new CornerRadius(5),
            BorderBrush = Brushes.White,
            BorderThickness = new Thickness(1.2)
        };
        Canvas.SetLeft(docRect, 30);
        Canvas.SetTop(docRect, 6);
        art.Children.Add(docRect);

        var folderRect = new Border
        {
            Width = 46,
            Height = 36,
            CornerRadius = new CornerRadius(5),
            BorderBrush = Brushes.White,
            BorderThickness = new Thickness(1.2),
            RenderTransform = new RotateTransform(10)
        };
        Canvas.SetLeft(folderRect, 54);
        Canvas.SetTop(folderRect, 14);
        art.Children.Add(folderRect);
        inner.Children.Add(art);

        var copyStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var dropIcon = IconPaths.CreateStrokeIcon(IconPaths.Download, 18, new SolidColorBrush(Color.FromRgb(160, 160, 168)));
        dropIcon.HorizontalAlignment = HorizontalAlignment.Left;
        dropIcon.Margin = new Thickness(0, 0, 0, 8);

        copyStack.Children.Add(dropIcon);
        copyStack.Children.Add(new TextBlock
        {
            Text = "Drop files here",
            Foreground = Brushes.White,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold
        });
        copyStack.Children.Add(new TextBlock
        {
            Text = "They wait here until you need them",
            Foreground = new SolidColorBrush(Color.FromRgb(142, 142, 150)),
            FontSize = 12,
            Margin = new Thickness(0, 2, 0, 0)
        });
        inner.Children.Add(copyStack);
        g.Children.Add(inner);

        // Clicking empty dropzone also opens a file picker for convenience
        g.MouseLeftButtonUp += (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = "Add files to Shelf" };
            if (dlg.ShowDialog() == true)
                _app.AddFilesToShelf(dlg.FileNames);
        };
        return g;
    }

    public void Refresh()
    {
        bool hasFiles = _app.ShelfFiles.Count > 0;
        _emptyDropzone.Visibility = hasFiles ? Visibility.Collapsed : Visibility.Visible;
        _populatedScroll.Visibility = hasFiles ? Visibility.Visible : Visibility.Collapsed;

        _filesPanel.Children.Clear();
        foreach (var item in _app.ShelfFiles)
        {
            _filesPanel.Children.Add(CreateFileTile(item));
        }
    }

    private FrameworkElement CreateFileTile(ShelfFileItem item)
    {
        var ext = System.IO.Path.GetExtension(item.FileName).TrimStart('.').ToUpperInvariant();
        if (string.IsNullOrEmpty(ext)) ext = "FILE";

        var stack = new StackPanel { Width = 96 };
        var topRow = new Grid();
        var badge = new Border
        {
            Width = 38,
            Height = 38,
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(Color.FromRgb(32, 32, 38)),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = new TextBlock
            {
                Text = ext.Length > 4 ? ext[..4] : ext,
                Foreground = Brushes.White,
                FontSize = 10,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        var rmBtn = new Button
        {
            Style = (Style)Application.Current.FindResource("IconButtonStyle"),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Padding = new Thickness(4, 0, 4, 0),
            Content = new TextBlock { Text = "✕", Foreground = new SolidColorBrush(Color.FromRgb(150, 150, 158)), FontSize = 11 }
        };
        rmBtn.Click += (_, _) => _app.RemoveShelfFile(item.Id);

        topRow.Children.Add(badge);
        topRow.Children.Add(rmBtn);
        stack.Children.Add(topRow);

        stack.Children.Add(new TextBlock
        {
            Text = item.FileName,
            Foreground = Brushes.White,
            FontSize = 11.5,
            FontWeight = FontWeights.Medium,
            Margin = new Thickness(0, 6, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        stack.Children.Add(new TextBlock
        {
            Text = item.FormattedSize,
            Foreground = new SolidColorBrush(Color.FromRgb(140, 140, 148)),
            FontSize = 10.5
        });

        var card = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(24, 24, 28)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(13),
            Padding = new Thickness(8),
            Margin = new Thickness(0, 0, 8, 8),
            Cursor = Cursors.Hand,
            ToolTip = "Drag out to any app, or double-click to open",
            Child = stack
        };

        Point dragStart = default;
        card.PreviewMouseLeftButtonDown += (_, e) =>
        {
            dragStart = e.GetPosition(card);
            if (e.ClickCount == 2 && File.Exists(item.FullPath))
            {
                try { Process.Start(new ProcessStartInfo(item.FullPath) { UseShellExecute = true }); } catch { }
            }
        };
        card.MouseMove += (_, e) =>
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                var pos = e.GetPosition(card);
                if (Math.Abs(pos.X - dragStart.X) > 6 || Math.Abs(pos.Y - dragStart.Y) > 6)
                {
                    var data = new DataObject(DataFormats.FileDrop, new[] { item.FullPath });
                    DragDrop.DoDragDrop(card, data, DragDropEffects.Copy);
                }
            }
        };

        return card;
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        }
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            _app.AddFilesToShelf(files);
            e.Handled = true;
        }
    }
}
