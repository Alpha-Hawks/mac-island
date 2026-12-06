using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NotchIsland.App.Services;
using NotchIsland.Core.Models;

namespace NotchIsland.App.Views.Tabs;

/// <summary>
/// Tab 3: Notifications (Screenshot 4) — Grouped stacked notification cards with app badges,
/// relative timestamps ("now", "5m", "10m"), "+3"/" +1" grouped count badges, and footer ("7 notices · Clear all").
/// </summary>
public sealed class NotificationsTabView : Grid
{
    private readonly AppController _app;
    private readonly StackPanel _listPanel;
    private readonly TextBlock _countText;

    public NotificationsTabView(AppController app)
    {
        _app = app;
        Margin = new Thickness(16, 4, 16, 10);

        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) });

        _listPanel = new StackPanel();
        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _listPanel
        };
        Grid.SetRow(scroll, 0);
        Children.Add(scroll);

        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom
        };

        _countText = new TextBlock
        {
            Text = "0 notices",
            Foreground = new SolidColorBrush(Color.FromRgb(142, 142, 150)),
            FontSize = 12.5,
            VerticalAlignment = VerticalAlignment.Center
        };

        var clearBtn = new Button
        {
            Style = (Style)Application.Current.FindResource("IconButtonStyle"),
            Margin = new Thickness(14, 0, 0, 0),
            Padding = new Thickness(8, 2, 8, 2),
            Content = new TextBlock
            {
                Text = "Clear all",
                Foreground = new SolidColorBrush(Color.FromRgb(190, 190, 198)),
                FontSize = 12.5
            }
        };
        clearBtn.Click += (_, _) => _app.Notifications.ClearAll();

        footer.Children.Add(_countText);
        footer.Children.Add(clearBtn);
        Grid.SetRow(footer, 1);
        Children.Add(footer);

        _app.Notifications.NotificationsChanged += () => Dispatcher.Invoke(Refresh);
        Refresh();
    }

    public void Refresh()
    {
        _listPanel.Children.Clear();
        if (!_app.Settings.Current.ShowNotificationHistory)
        {
            _countText.Text = "History paused";
            _listPanel.Children.Add(new TextBlock
            {
                Text = "Notification history is turned off in Settings → Panels.",
                Foreground = new SolidColorBrush(Color.FromRgb(136, 136, 144)),
                FontSize = 13,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 62, 0, 0)
            });
            return;
        }

        var groups = _app.Notifications.GetGrouped();
        int total = _app.Notifications.TotalCount;
        _countText.Text = total == 1 ? "1 notice" : $"{total} notices";

        if (groups.Count == 0)
        {
            _listPanel.Children.Add(new TextBlock
            {
                Text = "You're all caught up",
                Foreground = new SolidColorBrush(Color.FromRgb(136, 136, 144)),
                FontSize = 13.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 62, 0, 0)
            });
            return;
        }

        var now = DateTimeOffset.Now;
        foreach (var group in groups)
        {
            _listPanel.Children.Add(BuildNotificationCard(group, now));
        }
    }

    private FrameworkElement BuildNotificationCard(NotificationGroup group, DateTimeOffset now)
    {
        var latest = group.Latest;
        var accent = RgbColor.FromHex(latest.AccentHex, new RgbColor(234, 179, 8));

        var container = new Grid { Margin = new Thickness(0, 0, 0, group.AdditionalCount > 0 ? 10 : 7) };

        // Subtle stacked card peek underneath when grouped (+N)
        if (group.AdditionalCount > 0)
        {
            container.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(20, 20, 24)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Margin = new Thickness(10, 6, 10, -5)
            });
        }

        var s = _app.Settings.Current;
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = s.ShowNotificationAppIcon ? new GridLength(44) : new GridLength(0) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var badge = new Border
        {
            Width = 34,
            Height = 34,
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(Color.FromRgb(accent.R, accent.G, accent.B)),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = string.IsNullOrEmpty(latest.AppDisplayName) ? "N" : latest.AppDisplayName[..1].ToUpperInvariant(),
                Foreground = Brushes.White,
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        Grid.SetColumn(badge, 0);
        row.Children.Add(badge);

        var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 10, 0) };
        textStack.Children.Add(new TextBlock
        {
            Text = latest.Title,
            Foreground = Brushes.White,
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        if (!string.IsNullOrWhiteSpace(latest.Body))
        {
            textStack.Children.Add(new TextBlock
            {
                Text = s.HideSensitiveNotificationContent ? "Notification content hidden" : latest.Body,
                Foreground = new SolidColorBrush(Color.FromRgb(164, 164, 172)),
                FontSize = 12,
                Margin = new Thickness(0, 1, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
        }
        Grid.SetColumn(textStack, 1);
        row.Children.Add(textStack);

        var rightMeta = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        rightMeta.Children.Add(new TextBlock
        {
            Text = NotificationGroup.FormatRelativeTime(latest.Timestamp, now),
            Foreground = new SolidColorBrush(Color.FromRgb(136, 136, 144)),
            FontSize = 11.5,
            HorizontalAlignment = HorizontalAlignment.Right
        });
        if (group.AdditionalCount > 0)
        {
            rightMeta.Children.Add(new TextBlock
            {
                Text = $"+{group.AdditionalCount}",
                Foreground = Brushes.White,
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 2, 0, 0)
            });
        }
        Grid.SetColumn(rightMeta, 2);
        row.Children.Add(rightMeta);

        var card = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(26, 26, 30)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(12, 10, 12, 10),
            Cursor = Cursors.Hand,
            ToolTip = "Click to dismiss",
            Child = row
        };
        card.MouseLeftButtonUp += (_, _) => _app.Notifications.DismissGroup(group.AppKey);
        container.Children.Add(card);
        return container;
    }
}
