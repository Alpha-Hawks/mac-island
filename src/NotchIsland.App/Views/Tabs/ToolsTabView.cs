using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using NotchIsland.App.Controls;
using NotchIsland.App.Services;
using NotchIsland.Core.Models;

namespace NotchIsland.App.Views.Tabs;

/// <summary>
/// Tab 8: Tools & Quick Launcher (Screenshot 9) — Top row: Screenshot, Snip, Record pills;
/// Bottom row: 6 dashed "+ Add" customizable app/shortcut launcher slots.
/// </summary>
public sealed class ToolsTabView : Grid
{
    private readonly AppController _app;
    private readonly Button _recordBtn;
    private readonly TextBlock _recordLabel;
    private readonly UniformGrid _slotsGrid;

    public ToolsTabView(AppController app)
    {
        _app = app;
        Margin = new Thickness(12, 3, 12, 8);

        RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // Top Row: Screenshot | Snip | Record
        var actionsGrid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, 0, 6) };

        var shotBtn = BuildToolPill(IconPaths.CreateStrokeIcon(IconPaths.Camera, 16, Brushes.White), "Screenshot");
        shotBtn.Click += (_, _) => _app.TakeFullScreenshot();

        var snipBtn = BuildToolPill(IconPaths.CreateStrokeIcon(IconPaths.Scissors, 16, Brushes.White), "Snip");
        snipBtn.Click += (_, _) => _app.RequestSnip();

        var recDot = new Ellipse
        {
            Width = 10,
            Height = 10,
            Fill = new SolidColorBrush(Color.FromRgb(239, 68, 68)),
            VerticalAlignment = VerticalAlignment.Center
        };
        _recordLabel = new TextBlock
        {
            Text = "Record",
            Foreground = Brushes.White,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        var recRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        recRow.Children.Add(recDot);
        recRow.Children.Add(_recordLabel);

        _recordBtn = new Button
        {
            Style = (Style)Application.Current.FindResource("IslandPillButtonStyle"),
            Margin = new Thickness(4, 0, 0, 0),
            Height = 38,
            Content = recRow
        };
        _recordBtn.Click += (_, _) => _app.ToggleRecording();

        shotBtn.Margin = new Thickness(0, 0, 4, 0);
        snipBtn.Margin = new Thickness(4, 0, 4, 0);

        actionsGrid.Children.Add(shotBtn);
        actionsGrid.Children.Add(snipBtn);
        actionsGrid.Children.Add(_recordBtn);
        Grid.SetRow(actionsGrid, 0);
        Children.Add(actionsGrid);

        // Bottom Row: 6 Quick Launch Slots
        _slotsGrid = new UniformGrid { Columns = 6, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetRow(_slotsGrid, 1);
        Children.Add(_slotsGrid);

        _app.Capture.RecordingStateChanged += (_, _) => Dispatcher.Invoke(RefreshRecordButton);
        RebuildSlots();
    }

    private static Button BuildToolPill(FrameworkElement icon, string text)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        row.Children.Add(icon);
        row.Children.Add(new TextBlock
        {
            Text = text,
            Foreground = Brushes.White,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        return new Button
        {
            Style = (Style)Application.Current.FindResource("IslandPillButtonStyle"),
            Height = 38,
            Content = row
        };
    }

    public void RefreshRecordButton()
    {
        bool rec = _app.Capture.IsRecording;
        _recordLabel.Text = rec ? $"Stop ({_app.Capture.ElapsedText})" : "Record";
        _recordBtn.Background = new SolidColorBrush(rec ? Color.FromRgb(74, 22, 26) : Color.FromRgb(28, 28, 32));
    }

    public void RebuildSlots()
    {
        _slotsGrid.Children.Clear();
        for (int i = 0; i < 6; i++)
        {
            var slot = _app.Settings.Current.QuickLaunchSlots[i];
            _slotsGrid.Children.Add(BuildSlotElement(slot));
        }
    }

    private FrameworkElement BuildSlotElement(QuickLaunchSlot slot)
    {
        bool isEmpty = string.IsNullOrWhiteSpace(slot.TargetPath);
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(4, 0, 4, 0) };

        var boxHost = new Grid { Width = 54, Height = 54, Cursor = Cursors.Hand };
        if (isEmpty)
        {
            boxHost.Children.Add(new Rectangle
            {
                RadiusX = 14,
                RadiusY = 14,
                Stroke = new SolidColorBrush(Color.FromArgb(62, 255, 255, 255)),
                StrokeThickness = 1.3,
                StrokeDashArray = [4, 3],
                Fill = new SolidColorBrush(Color.FromArgb(10, 255, 255, 255))
            });
            boxHost.Children.Add(new TextBlock
            {
                Text = "+",
                Foreground = new SolidColorBrush(Color.FromRgb(150, 150, 158)),
                FontSize = 22,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, -2, 0, 0)
            });
            boxHost.MouseLeftButtonUp += (_, _) => PickAppForSlot(slot.Index);
        }
        else
        {
            string initials = slot.Name.Length >= 2 ? slot.Name[..2].ToUpperInvariant() : slot.Name.ToUpperInvariant();
            boxHost.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(14),
                Background = new SolidColorBrush(Color.FromRgb(30, 30, 36)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = initials,
                    Foreground = Brushes.White,
                    FontSize = 15,
                    FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            });
            boxHost.ToolTip = $"{slot.Name}\n{slot.TargetPath}\n(Right-click to clear)";
            boxHost.MouseLeftButtonUp += (_, _) => LaunchSlot(slot);

            var menu = new ContextMenu();
            var change = new MenuItem { Header = "Change app..." };
            change.Click += (_, _) => PickAppForSlot(slot.Index);
            var clear = new MenuItem { Header = "Remove shortcut" };
            clear.Click += (_, _) =>
            {
                _app.Settings.Update(s =>
                {
                    s.QuickLaunchSlots[slot.Index].Name = "";
                    s.QuickLaunchSlots[slot.Index].TargetPath = "";
                });
                RebuildSlots();
            };
            menu.Items.Add(change);
            menu.Items.Add(clear);
            boxHost.ContextMenu = menu;
        }

        stack.Children.Add(boxHost);
        stack.Children.Add(new TextBlock
        {
            Text = isEmpty ? "Add" : slot.Name,
            Foreground = new SolidColorBrush(isEmpty ? Color.FromRgb(144, 144, 152) : Color.FromRgb(220, 220, 228)),
            FontSize = 11.5,
            HorizontalAlignment = HorizontalAlignment.Center,
            MaxWidth = 64,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 6, 0, 0)
        });
        return stack;
    }

    private void PickAppForSlot(int index)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Pin app, script, or file to Quick Launch",
            Filter = "Applications & Files (*.*)|*.*|Executables (*.exe;*.lnk;*.bat;*.cmd)|*.exe;*.lnk;*.bat;*.cmd"
        };
        if (dlg.ShowDialog() == true)
        {
            var path = dlg.FileName;
            var name = System.IO.Path.GetFileNameWithoutExtension(path);
            _app.Settings.Update(s =>
            {
                s.QuickLaunchSlots[index].Name = name;
                s.QuickLaunchSlots[index].TargetPath = path;
            });
            RebuildSlots();
        }
    }

    private void LaunchSlot(QuickLaunchSlot slot)
    {
        try
        {
            Process.Start(new ProcessStartInfo(slot.TargetPath, slot.Arguments) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _app.ShowTransientNotice("Launch failed", ex.Message, "#EF4444");
        }
    }
}
