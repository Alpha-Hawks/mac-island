using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using NotchIsland.App.Services;
using NotchIsland.Core.Models;

namespace NotchIsland.App.Views.Tabs;

/// <summary>
/// Tab 2: Web / Quick Sites (Screenshot 3) — 3-column brand-tinted gradient site cards
/// (YT Music, YouTube, Spotify), dashed "+ Add a site" card, and embedded persistent signed-in WebView2 drawer.
/// </summary>
public sealed class WebTabView : Grid
{
    private readonly AppController _app;
    private readonly Grid _gridView;
    private readonly UniformGrid _cardsGrid;
    private readonly Border _addFormPanel;
    private readonly TextBox _nameInput;
    private readonly TextBox _urlInput;

    private readonly Grid _browserView;
    private readonly TextBlock _browserTitle;
    private readonly Border _webViewHost;
    private WebView2? _webView;
    private bool _webViewInitialized;
    private string _currentBrowserUrl = string.Empty;

    public bool IsBrowserOpen => _browserView.Visibility == Visibility.Visible;
    public event Action<bool>? BrowserModeChanged;

    public WebTabView(AppController app)
    {
        _app = app;
        Margin = new Thickness(16, 4, 16, 12);

        // 1. Sites Grid View
        _gridView = new Grid();
        _gridView.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _gridView.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _gridView.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        _cardsGrid = new UniformGrid { Columns = 3, VerticalAlignment = VerticalAlignment.Top };
        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _cardsGrid
        };
        Grid.SetRow(scroll, 0);
        _gridView.Children.Add(scroll);

        // Inline Add Site bar (hidden until "+ Add a site" clicked)
        _nameInput = new TextBox
        {
            Width = 115,
            Height = 28,
            Padding = new Thickness(8, 4, 8, 4),
            Background = new SolidColorBrush(Color.FromRgb(26, 26, 30)),
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromRgb(74, 74, 82)),
            BorderThickness = new Thickness(1),
            Text = "Site name"
        };
        _urlInput = new TextBox
        {
            Width = 215,
            Height = 28,
            Margin = new Thickness(6, 0, 6, 0),
            Padding = new Thickness(8, 4, 8, 4),
            Background = new SolidColorBrush(Color.FromRgb(26, 26, 30)),
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromRgb(74, 74, 82)),
            BorderThickness = new Thickness(1),
            Text = "https://"
        };
        var saveBtn = new Button
        {
            Style = (Style)Application.Current.FindResource("WhitePillButtonStyle"),
            Content = "Save",
            Padding = new Thickness(12, 4, 12, 4)
        };
        saveBtn.Click += (_, _) => SaveNewSite();

        var cancelBtn = new Button
        {
            Style = (Style)Application.Current.FindResource("IslandPillButtonStyle"),
            Content = "Cancel",
            Margin = new Thickness(6, 0, 0, 0),
            Padding = new Thickness(10, 4, 10, 4)
        };
        cancelBtn.Click += (_, _) => { if (_addFormPanel is not null) _addFormPanel.Visibility = Visibility.Collapsed; };

        var formRow = new StackPanel { Orientation = Orientation.Horizontal };
        formRow.Children.Add(_nameInput);
        formRow.Children.Add(_urlInput);
        formRow.Children.Add(saveBtn);
        formRow.Children.Add(cancelBtn);

        _addFormPanel = new Border
        {
            Visibility = Visibility.Collapsed,
            Background = new SolidColorBrush(Color.FromRgb(20, 20, 24)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(56, 56, 62)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(8),
            Margin = new Thickness(0, 6, 0, 6),
            Child = formRow
        };
        Grid.SetRow(_addFormPanel, 1);
        _gridView.Children.Add(_addFormPanel);

        var footer = new TextBlock
        {
            Text = "Add a site: any page, signed in, one click away.",
            Foreground = new SolidColorBrush(Color.FromRgb(142, 142, 150)),
            FontSize = 12,
            Margin = new Thickness(4, 8, 0, 0)
        };
        Grid.SetRow(footer, 2);
        _gridView.Children.Add(footer);
        Children.Add(_gridView);

        // 2. Embedded Persistent WebView2 Browser Drawer
        _browserView = new Grid { Visibility = Visibility.Collapsed };
        _browserView.RowDefinitions.Add(new RowDefinition { Height = new GridLength(32) });
        _browserView.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var backToSites = new Button
        {
            Style = (Style)Application.Current.FindResource("IslandPillButtonStyle"),
            Content = "← Sites",
            Padding = new Thickness(10, 3, 10, 3),
            FontSize = 12
        };
        backToSites.Click += (_, _) => CloseBrowser();
        DockPanel.SetDock(backToSites, Dock.Left);
        bar.Children.Add(backToSites);

        var extBtn = new Button
        {
            Style = (Style)Application.Current.FindResource("IslandPillButtonStyle"),
            Content = "↗",
            ToolTip = "Open in default browser",
            Padding = new Thickness(9, 3, 9, 3),
            Margin = new Thickness(6, 0, 0, 0),
            FontSize = 12
        };
        extBtn.Click += (_, _) =>
        {
            if (!string.IsNullOrEmpty(_currentBrowserUrl))
                Process.Start(new ProcessStartInfo(_currentBrowserUrl) { UseShellExecute = true });
        };
        DockPanel.SetDock(extBtn, Dock.Right);
        bar.Children.Add(extBtn);

        var reloadBtn = new Button
        {
            Style = (Style)Application.Current.FindResource("IslandPillButtonStyle"),
            Content = "↻",
            ToolTip = "Reload",
            Padding = new Thickness(9, 3, 9, 3),
            FontSize = 12
        };
        reloadBtn.Click += (_, _) => _webView?.Reload();
        DockPanel.SetDock(reloadBtn, Dock.Right);
        bar.Children.Add(reloadBtn);

        _browserTitle = new TextBlock
        {
            Foreground = new SolidColorBrush(Color.FromRgb(220, 220, 226)),
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        bar.Children.Add(_browserTitle);
        Grid.SetRow(bar, 0);
        _browserView.Children.Add(bar);

        _webViewHost = new Border
        {
            CornerRadius = new CornerRadius(12),
            ClipToBounds = true,
            Background = new SolidColorBrush(Color.FromRgb(18, 18, 22))
        };
        Grid.SetRow(_webViewHost, 1);
        _browserView.Children.Add(_webViewHost);
        Children.Add(_browserView);

        RebuildCards();
    }

    public void RebuildCards()
    {
        _cardsGrid.Children.Clear();
        foreach (var site in _app.Settings.Current.WebSites)
        {
            _cardsGrid.Children.Add(CreateSiteCard(site));
        }
        _cardsGrid.Children.Add(CreateAddSiteCard());
    }

    private FrameworkElement CreateSiteCard(SiteBookmark site)
    {
        var brandRgb = RgbColor.FromHex(site.BrandHex, new RgbColor(64, 64, 72));
        var bgGrad = new LinearGradientBrush(
            Color.FromArgb(95, brandRgb.R, brandRgb.G, brandRgb.B),
            Color.FromArgb(45, 22, 22, 26),
            0);

        var iconWell = new Border
        {
            Width = 34,
            Height = 34,
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(Color.FromRgb(16, 16, 20)),
            Child = new Border
            {
                Width = 24,
                Height = 24,
                CornerRadius = new CornerRadius(12),
                Background = new SolidColorBrush(Color.FromRgb(brandRgb.R, brandRgb.G, brandRgb.B)),
                Child = new TextBlock
                {
                    Text = site.GlyphText,
                    Foreground = Brushes.White,
                    FontSize = 11,
                    FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            }
        };

        string host = site.Url;
        try { host = new Uri(site.Url).Host.Replace("www.", ""); } catch { }

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 0, 0) };
        info.Children.Add(new TextBlock
        {
            Text = site.Name,
            Foreground = Brushes.White,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        info.Children.Add(new TextBlock
        {
            Text = host,
            Foreground = new SolidColorBrush(Color.FromRgb(175, 175, 184)),
            FontSize = 11,
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(iconWell, 0);
        Grid.SetColumn(info, 1);
        row.Children.Add(iconWell);
        row.Children.Add(info);

        var card = new Border
        {
            Height = 56,
            Margin = new Thickness(4),
            Padding = new Thickness(10, 8, 10, 8),
            CornerRadius = new CornerRadius(16),
            Background = bgGrad,
            BorderBrush = new SolidColorBrush(Color.FromArgb(35, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            Child = row
        };

        card.MouseLeftButtonUp += (_, _) => _ = OpenSiteInWebViewAsync(site);

        var menu = new ContextMenu();
        var openExt = new MenuItem { Header = "Open in default browser" };
        openExt.Click += (_, _) => Process.Start(new ProcessStartInfo(site.Url) { UseShellExecute = true });
        var remove = new MenuItem { Header = "Remove site" };
        remove.Click += (_, _) =>
        {
            _app.Settings.Update(s => s.WebSites.RemoveAll(w => w.Id == site.Id));
            RebuildCards();
        };
        menu.Items.Add(openExt);
        menu.Items.Add(remove);
        card.ContextMenu = menu;

        return card;
    }

    private FrameworkElement CreateAddSiteCard()
    {
        var rect = new System.Windows.Shapes.Rectangle
        {
            RadiusX = 16,
            RadiusY = 16,
            Stroke = new SolidColorBrush(Color.FromArgb(65, 255, 255, 255)),
            StrokeThickness = 1.2,
            StrokeDashArray = [4, 3],
            Fill = new SolidColorBrush(Color.FromArgb(14, 255, 255, 255))
        };

        var label = new TextBlock
        {
            Text = "+  Add a site",
            Foreground = new SolidColorBrush(Color.FromRgb(210, 210, 218)),
            FontSize = 13,
            FontWeight = FontWeights.Medium,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        var host = new Grid
        {
            Height = 56,
            Margin = new Thickness(4),
            Cursor = Cursors.Hand
        };
        host.Children.Add(rect);
        host.Children.Add(label);
        host.MouseLeftButtonUp += (_, _) =>
        {
            _addFormPanel.Visibility = Visibility.Visible;
            _nameInput.Text = "";
            _urlInput.Text = "https://";
            _nameInput.Focus();
        };
        return host;
    }

    private void SaveNewSite()
    {
        var name = _nameInput.Text.Trim();
        var url = _urlInput.Text.Trim();
        if (string.IsNullOrWhiteSpace(url)) return;
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            url = "https://" + url;
        }
        if (string.IsNullOrWhiteSpace(name))
        {
            try { name = new Uri(url).Host.Replace("www.", ""); } catch { name = "Site"; }
        }

        string[] colors = ["#2563EB", "#7C3AED", "#059669", "#D97706", "#E11D48"];
        string hex = colors[Math.Abs(name.GetHashCode()) % colors.Length];

        _app.Settings.Update(s => s.WebSites.Add(new SiteBookmark
        {
            Name = name,
            Url = url,
            BrandHex = hex,
            GlyphText = name[..1].ToUpperInvariant()
        }));

        _addFormPanel.Visibility = Visibility.Collapsed;
        RebuildCards();
    }

    private async Task OpenSiteInWebViewAsync(SiteBookmark site)
    {
        _currentBrowserUrl = site.Url;
        _browserTitle.Text = site.Name;
        _gridView.Visibility = Visibility.Collapsed;
        _browserView.Visibility = Visibility.Visible;
        BrowserModeChanged?.Invoke(true);

        try
        {
            if (_webView is null)
            {
                _webView = new WebView2();
                _webViewHost.Child = _webView;
            }
            if (!_webViewInitialized)
            {
                var profileDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "MacIsland",
                    "WebView2Profile");
                Directory.CreateDirectory(profileDir);
                var env = await CoreWebView2Environment.CreateAsync(userDataFolder: profileDir);
                await _webView.EnsureCoreWebView2Async(env);
                _webViewInitialized = true;
            }
            _webView.Source = new Uri(site.Url);
        }
        catch
        {
            // Fallback to default browser if WebView2 runtime is absent
            Process.Start(new ProcessStartInfo(site.Url) { UseShellExecute = true });
            CloseBrowser();
        }
    }

    public void CloseBrowser()
    {
        _browserView.Visibility = Visibility.Collapsed;
        _gridView.Visibility = Visibility.Visible;
        BrowserModeChanged?.Invoke(false);
    }
}
