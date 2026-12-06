using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using NotchIsland.App.Controls;
using NotchIsland.App.Services;
using NotchIsland.Core.Models;
using NotchIsland.Core.Services;
using NotchIsland.Platform.Interop;

namespace NotchIsland.App.Views;

public partial class SettingsWindow : Window
{
    private readonly AppController _app;
    private readonly LivePreviewControl _livePreview;
    private string _currentPage = "General";
    private IntPtr _hwnd;

    private readonly (string Id, string Label, string Icon)[] _pages =
    [
        ("General", "General", IconPaths.Sliders),
        ("Accessibility", "Accessibility", IconPaths.Eye),
        ("Appearance", "Appearance", IconPaths.Palette),
        ("Music", "Music", IconPaths.Music),
        ("Island", "Island", IconPaths.WindowIcon),
        ("Taskbar", "Taskbar", IconPaths.TaskbarIcon),
        ("Panels", "Panels", IconPaths.Grid),
        ("Widgets", "Widgets", IconPaths.Gauge),
        ("Wallpaper", "Wallpaper", IconPaths.Image),
        ("Calls", "Calls", IconPaths.Mic),
        ("Streaming", "Streaming", IconPaths.Broadcast),
        ("Gaming", "Gaming", IconPaths.Gamepad),
        ("AiAgents", "AI agents", IconPaths.Terminal),
        ("Tools", "Tools", IconPaths.Bolt),
        ("Keys", "Keys", IconPaths.Keyboard),
        ("About", "About", IconPaths.Info)
    ];

    public SettingsWindow(AppController app)
    {
        InitializeComponent();
        _app = app;
        _livePreview = new LivePreviewControl(app);

        SearchIconHost.Content = IconPaths.CreateStrokeIcon(IconPaths.Search, 14, new SolidColorBrush(Color.FromRgb(140, 140, 148)));

        Loaded += OnLoaded;
        _app.Settings.SettingsChanged += _ => Dispatcher.BeginInvoke(() =>
        {
            FontFamily = new FontFamily(_app.Settings.Current.ResolveFontFamilyName());
            if (_hwnd != IntPtr.Zero)
                NativeMethods.SetCaptureExclusion(_hwnd, _app.Settings.Current.HideFromScreenCapture);
            _livePreview.NotifySettingsChanged();
        });

        FontFamily = new FontFamily(_app.Settings.Current.ResolveFontFamilyName());
        RebuildSidebar();
        SelectPage("General");
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        NativeMethods.ApplyAcrylicDarkBackdrop(_hwnd);
        NativeMethods.SetCaptureExclusion(_hwnd, _app.Settings.Current.HideFromScreenCapture);
        _app.WindowMonitor.RegisterOwnWindow(_hwnd);
        _app.WindowMonitor.EvaluateForegroundWindow();
    }

    private void OnCloseClicked(object sender, RoutedEventArgs e) => Hide();

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        // Keep SettingsWindow alive in background for instant re-opening unless app is shutting down
        if (Application.Current is not null)
        {
            e.Cancel = true;
            Hide();
        }
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        var q = SearchBox.Text;
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(q) ? Visibility.Visible : Visibility.Collapsed;
        if (string.IsNullOrWhiteSpace(q))
        {
            SelectPage(_currentPage);
            return;
        }

        StickyPreviewHost.Content = null;
        PageContentStack.Children.Clear();
        AddPageHeader("SEARCH", $"Results for \"{q.Trim()}\"");

        var hits = SettingsSearchCatalog.Search(q);
        if (hits.Count == 0)
        {
            PageContentStack.Children.Add(new TextBlock
            {
                Text = "No matching settings found.",
                Foreground = new SolidColorBrush(Color.FromRgb(150, 150, 158)),
                FontSize = 14,
                Margin = new Thickness(0, 14, 0, 0)
            });
            return;
        }

        foreach (var hit in hits)
        {
            var card = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(145, 44, 44, 50)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 12, 14, 12),
                Margin = new Thickness(0, 0, 0, 8),
                Cursor = Cursors.Hand
            };
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock
            {
                Text = hit.PageTitle.ToUpperInvariant(),
                FontFamily = (FontFamily)Application.Current.FindResource("MonoFont"),
                Foreground = new SolidColorBrush(Color.FromRgb(142, 142, 150)),
                FontSize = 10.5
            });
            sp.Children.Add(new TextBlock
            {
                Text = hit.Label,
                Foreground = Brushes.White,
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 2, 0, 2)
            });
            sp.Children.Add(new TextBlock
            {
                Text = hit.Description,
                Foreground = new SolidColorBrush(Color.FromRgb(172, 172, 180)),
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap
            });
            card.Child = sp;
            var targetPage = hit.PageId;
            card.MouseLeftButtonUp += (_, _) =>
            {
                SearchBox.Text = "";
                SelectPage(targetPage);
            };
            PageContentStack.Children.Add(card);
        }
    }

    private void RebuildSidebar()
    {
        SidebarNavStack.Children.Clear();
        foreach (var (id, label, icon) in _pages)
        {
            bool selected = id == _currentPage;
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var ico = IconPaths.CreateStrokeIcon(
                icon,
                16,
                selected ? Brushes.White : new SolidColorBrush(Color.FromRgb(178, 178, 186)),
                1.6);
            ico.HorizontalAlignment = HorizontalAlignment.Left;
            ico.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(ico, 0);
            grid.Children.Add(ico);

            var txt = new TextBlock
            {
                Text = label,
                Foreground = selected ? Brushes.White : new SolidColorBrush(Color.FromRgb(208, 208, 214)),
                FontSize = 13.5,
                FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(txt, 1);
            grid.Children.Add(txt);

            if (selected)
            {
                var sq = new Border
                {
                    Width = 5,
                    Height = 5,
                    Background = Brushes.White,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(sq, 2);
                grid.Children.Add(sq);
            }

            var item = new Border
            {
                Height = 38,
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 0, 12, 0),
                Margin = new Thickness(0, 1, 0, 1),
                Background = selected ? new SolidColorBrush(Color.FromArgb(200, 62, 62, 68)) : Brushes.Transparent,
                Cursor = Cursors.Hand,
                Child = grid
            };
            var captured = id;
            item.MouseLeftButtonUp += (_, _) => SelectPage(captured);
            SidebarNavStack.Children.Add(item);
        }
    }

    public void SelectPage(string pageId, bool preserveScroll = false)
    {
        double savedScroll = (preserveScroll && pageId == _currentPage) ? ContentScroll.VerticalOffset : 0;
        _currentPage = pageId;
        RebuildSidebar();
        PageContentStack.Children.Clear();

        // Sticky Live Preview pinned at top of Accessibility, Appearance, Music, and Island
        bool showPreview = pageId is "Accessibility" or "Appearance" or "Music" or "Island";
        StickyPreviewHost.Content = showPreview ? _livePreview : null;

        switch (pageId)
        {
            case "General": BuildGeneralPage(); break;
            case "Accessibility": BuildAccessibilityPage(); break;
            case "Appearance": BuildAppearancePage(); break;
            case "Music": BuildMusicPage(); break;
            case "Island": BuildIslandPage(); break;
            case "Taskbar": BuildTaskbarPage(); break;
            case "Panels": BuildPanelsPage(); break;
            case "Widgets": BuildWidgetsPage(); break;
            case "Wallpaper": BuildWallpaperPage(); break;
            case "Calls": BuildCallsPage(); break;
            case "Streaming": BuildStreamingPage(); break;
            case "Gaming": BuildGamingPage(); break;
            case "AiAgents": BuildAiAgentsPage(); break;
            case "Tools": BuildToolsPage(); break;
            case "Keys": BuildKeysPage(); break;
            case "About": BuildAboutPage(); break;
        }

        if (savedScroll > 0)
            Dispatcher.BeginInvoke(() => ContentScroll.ScrollToVerticalOffset(savedScroll));
        else
            ContentScroll.ScrollToTop();
    }

    private void RefreshCurrentPageDeferred()
    {
        var page = _currentPage;
        Dispatcher.BeginInvoke(() => SelectPage(page, preserveScroll: true));
    }

    // ==================== PAGE 1: GENERAL (VERBATIM FROM VIDEO) ====================
    private void BuildGeneralPage()
    {
        var s = _app.Settings.Current;
        AddPageHeader("SETTINGS", "General");

        AddGroupHeader("LANGUAGE");
        AddSettingRow(
            "Language",
            "The island, its notices and this window. Changes apply straight away.",
            MakeDropdown(["Same as Windows", "English (US)", "English (UK)", "Hindi", "Telugu", "Spanish", "German", "Japanese"], s.Language, v => _app.Settings.Update(x => x.Language = v)));

        AddGroupHeader("GENERAL");
        AddSettingRow(
            "Run at startup",
            "Start Mac Island when you sign in to Windows.",
            MakeToggle(s.RunAtStartup, v => _app.Settings.Update(x => x.RunAtStartup = v)));

        AddSettingRow(
            "Slim strip under maximized windows",
            "Collapse to a thin line so the island never covers browser tabs. Rest the cursor on it to open.",
            MakeToggle(s.SlimStripUnderMaximized, v => _app.Settings.Update(x => x.SlimStripUnderMaximized = v)));

        AddSettingRow(
            "When the island opens",
            "Last tab opens the card on the tab you were on when it closed, even after a restart. Music always opens on the music card, or on the widgets while nothing is playing. A tab you have turned off is skipped.",
            MakeSegmented(["Last tab", "Music"], s.WhenIslandOpens == OpenTabBehavior.LastTab ? 0 : 1, idx =>
                _app.Settings.Update(x => x.WhenIslandOpens = idx == 0 ? OpenTabBehavior.LastTab : OpenTabBehavior.Music)));

        AddSettingRow(
            "Draw with the processor",
            "If a black box shows around the island, or it flickers, your graphics card's driver is the likely cause: the processor draws Mac Island instead. It uses a little more of the processor. Takes effect the next time Mac Island starts (quit it from the tray and open it again).",
            MakeToggle(s.DrawWithProcessor, v => _app.Settings.Update(x => x.DrawWithProcessor = v)));

        AddGroupHeader("ISLAND CONTROL");
        var openCloseRow = new StackPanel { Orientation = Orientation.Horizontal };
        var openBtn = new Button { Style = (Style)Application.Current.FindResource("WhitePillButtonStyle"), Content = "Open island", Margin = new Thickness(0, 0, 8, 0) };
        openBtn.Click += (_, _) => _app.RequestOpenIsland();
        var closeBtn = new Button { Style = (Style)Application.Current.FindResource("IslandPillButtonStyle"), Content = "Close island" };
        closeBtn.Click += (_, _) => _app.RequestCloseIsland();
        openCloseRow.Children.Add(openBtn);
        openCloseRow.Children.Add(closeBtn);

        AddSettingRow(
            "Open or close island",
            "Expand or collapse the island immediately. You can also run `run.cmd --open` or `run.cmd --close`.",
            openCloseRow);

        AddSettingRow(
            "Show island on screen",
            "Turn off to completely hide the island without quitting Mac Island (`run.cmd --hide` / `run.cmd --show`).",
            MakeToggle(s.IslandVisible, v => _app.Settings.Update(x => x.IslandVisible = v)));

        var quitBtn = new Button
        {
            Style = (Style)Application.Current.FindResource("IslandPillButtonStyle"),
            Content = "Quit Mac Island",
            Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113))
        };
        quitBtn.Click += (_, _) => _app.RequestQuitApp();
        AddSettingRow(
            "Close Mac Island completely",
            "Exit the Mac Island background app and remove the island from your screen (`run.cmd --quit`).",
            quitBtn,
            isLast: true);
    }

    // ==================== PAGE 2: ACCESSIBILITY (VERBATIM FROM VIDEO) ====================
    private void BuildAccessibilityPage()
    {
        var s = _app.Settings.Current;
        AddPageHeader("SETTINGS", "Accessibility");

        AddGroupHeader("READING");
        AddSettingRow(
            "Text size",
            "Text in Settings and Mac Island's other windows. Same as Windows follows Text size in Windows' Accessibility settings.",
            MakeDropdown(["Same as Windows", "90%", "100%", "110%", "125%", "140%", "150%"], s.TextSize, v => _app.Settings.Update(x => x.TextSize = v)));

        AddSettingRow(
            "Higher contrast text",
            "Descriptions and other secondary text are drawn brighter, in these windows and on the island. Same as Windows turns it on with a Windows contrast theme.",
            MakeTriStateDropdown(s.HigherContrastText, v => _app.Settings.Update(x => x.HigherContrastText = v)));

        AddGroupHeader("MOTION AND TIMING");
        AddSettingRow(
            "Reduce motion",
            "The island opens and closes without bouncing, and does not pulse when something changes. Same as Windows follows Animation effects in Windows settings.",
            MakeTriStateDropdown(s.ReduceMotion, v => _app.Settings.Update(x => x.ReduceMotion = v)));

        AddSettingRow(
            "Keep notices longer",
            "Notices, reminders and other messages stay on the island twice as long, so there is time to read them.",
            MakeToggle(s.KeepNoticesLonger, v => _app.Settings.Update(x => x.KeepNoticesLonger = v)));

        var note1 = MakeFooterLink("To make the island and its text bigger, use Size under Appearance.", () => SelectPage("Appearance"));
        var note2 = MakeFooterLink("Everything the island does also has a keyboard shortcut. See and change them under Keys.", () => SelectPage("Keys"));
        PageContentStack.Children.Add(note1);
        PageContentStack.Children.Add(note2);
    }

    // ==================== PAGE 3: APPEARANCE (VERBATIM FROM VIDEO) ====================
    private void BuildAppearancePage()
    {
        var s = _app.Settings.Current;
        AddPageHeader("SETTINGS", "Appearance");
        AddGroupHeader("APPEARANCE");

        AddSettingRow(
            "Shape",
            "Island floats just below the top edge, round all over. Notch hangs from the edge and curves into it, like a MacBook's.",
            MakeSegmented(["Island", "Notch"], s.Shape == IslandShape.Island ? 0 : 1, idx =>
            {
                _app.Settings.Update(x => x.Shape = idx == 0 ? IslandShape.Island : IslandShape.Notch);
                RefreshCurrentPageDeferred();
            }));

        AddSettingRow(
            "Distance from top",
            "Space between the top of the screen and the island, or the side of the screen when it sits on a side. The Notch shape always hangs from the edge.",
            MakeSlider(0, 32, s.DistanceFromTop, v => $"{v} px", v => _app.Settings.Update(x => x.DistanceFromTop = v), enabled: s.Shape == IslandShape.Island),
            dimmed: s.Shape == IslandShape.Notch);

        string[] restingLabels = ["Nothing, just the island", "Pet", "Clock", "Weather", "System stats"];
        int restIdx = (int)s.WhenRestingShow;
        AddSettingRow(
            "When resting, show",
            "What the island shows while nothing plays and nothing is going on. Music, calls, downloads and timers still take it over.",
            MakeDropdown(restingLabels, restingLabels[Math.Clamp(restIdx, 0, restingLabels.Length - 1)], val =>
            {
                int idx = Array.IndexOf(restingLabels, val);
                _app.Settings.Update(x => x.WhenRestingShow = (RestingContentMode)Math.Max(0, idx));
                RefreshCurrentPageDeferred();
            }));

        bool petEnabled = s.WhenRestingShow == RestingContentMode.Pet;
        AddSettingRow(
            "Pet",
            "Who lives on the resting island. It walks about, sits, blinks and naps; music, calls and timers take the pill over as usual.",
            MakeSegmented(["Cat", "Dog", "Bunny"], (int)s.Pet, idx => _app.Settings.Update(x => x.Pet = (PetKind)idx), enabled: petEnabled),
            dimmed: !petEnabled);

        AddSettingRow(
            "Size",
            "The pill, the card and its text scale together.",
            MakeSlider(75, 150, s.SizePercent, v => $"{v}%", v => _app.Settings.Update(x => x.SizePercent = v)));

        AddSettingRow(
            "Open size",
            "How big the island grows when it opens. The resting pill stays the same; the open card, its text and controls scale with this.",
            MakeSlider(75, 150, s.OpenSizePercent, v => $"{v}%", v => _app.Settings.Update(x => x.OpenSizePercent = v)));

        AddSettingRow(
            "Motion",
            "Fluid moves at your screen's full refresh rate. Battery saver keeps it under 60 frames a second, and Balanced does that only on battery. The island draws nothing while it is still, whichever you pick.",
            MakeSegmented(["Fluid", "Balanced", "Battery saver"], (int)s.Motion, idx => _app.Settings.Update(x => x.Motion = (MotionMode)idx)));

        AddSettingRow(
            "Visualizer",
            "What plays beside the artwork on the pill while music plays: bars of square pixels, or smooth rounded bars.",
            MakeSegmented(["Pixels", "Bars"], (int)s.Visualizer, idx => _app.Settings.Update(x => x.Visualizer = (VisualizerStyle)idx)));

        // Wrapping 2-row Font chip selector
        AddFontSelectorRow(s);

        // Surface Themes (11 chips)
        AddSurfaceSelectorRow(s);

        // Accent Swatches (12 circular swatches)
        AddAccentSwatchesRow(s);

        // 1. ISLAND DIMENSIONS (compact defaults + independent responsive sliders)
        AddGroupHeader("ISLAND DIMENSIONS");
        AddSettingRow("Resting width", "Independent width of the resting pill (140–560 DIP). Compact default: 196 DIP.",
            MakeSlider(IslandDimensionManager.MinRestingWidth, IslandDimensionManager.MaxRestingWidth, s.RestingWidthPx, v => $"{v} px", v =>
            {
                _livePreview.SetPreviewOpen(false);
                _app.Settings.Update(x => x.RestingWidthPx = v);
            }));

        AddSettingRow("Resting height", "Independent height of the resting pill (28–96 DIP). Compact default: 34 DIP.",
            MakeSlider(IslandDimensionManager.MinRestingHeight, IslandDimensionManager.MaxRestingHeight, s.RestingHeightPx, v => $"{v} px", v =>
            {
                _livePreview.SetPreviewOpen(false);
                _app.Settings.Update(x => x.RestingHeightPx = v);
            }));

        AddSettingRow("Open island length (width)", "Width of the expanded island card (360–900 DIP). Compact default: 408 DIP.",
            MakeSlider(IslandDimensionManager.MinExpandedWidth, IslandDimensionManager.MaxExpandedWidth, s.ExpandedWidthPx, v => $"{v} px", v =>
            {
                _livePreview.SetPreviewOpen(true);
                _app.Settings.Update(x => x.ExpandedWidthPx = v);
            }));

        AddSettingRow("Open island height", "Height of the expanded island card (150–460 DIP). Compact default: 172 DIP.",
            MakeSlider(IslandDimensionManager.MinExpandedHeight, IslandDimensionManager.MaxExpandedHeight, s.ExpandedHeightPx, v => $"{v} px", v =>
            {
                _livePreview.SetPreviewOpen(true);
                _app.Settings.Update(x => x.ExpandedHeightPx = v);
            }));

        AddSettingRow("Album artwork size", "Display size of album cover art (52–132 DIP). Compact default: 64 DIP.",
            MakeSlider(IslandDimensionManager.MinArtworkSize, IslandDimensionManager.MaxArtworkSize, s.AlbumArtworkSizePx, v => $"{v} px", v =>
            {
                _livePreview.SetPreviewOpen(true);
                _app.Settings.Update(x => x.AlbumArtworkSizePx = v);
            }));

        var dimResetRow = new StackPanel { Orientation = Orientation.Horizontal };
        var resetRestBtn = new Button { Style = (Style)Application.Current.FindResource("IslandPillButtonStyle"), Content = "Reset resting", Margin = new Thickness(0, 0, 6, 0) };
        resetRestBtn.Click += (_, _) => { _app.Settings.Update(IslandDimensionManager.ResetResting); RefreshCurrentPageDeferred(); };
        var resetExpBtn = new Button { Style = (Style)Application.Current.FindResource("IslandPillButtonStyle"), Content = "Reset expanded", Margin = new Thickness(0, 0, 6, 0) };
        resetExpBtn.Click += (_, _) => { _app.Settings.Update(IslandDimensionManager.ResetExpanded); RefreshCurrentPageDeferred(); };
        var resetAllDimBtn = new Button { Style = (Style)Application.Current.FindResource("WhitePillButtonStyle"), Content = "Reset to compact" };
        resetAllDimBtn.Click += (_, _) => { _app.Settings.Update(IslandDimensionManager.ResetAll); RefreshCurrentPageDeferred(); };
        dimResetRow.Children.Add(resetRestBtn);
        dimResetRow.Children.Add(resetExpBtn);
        dimResetRow.Children.Add(resetAllDimBtn);
        AddSettingRow("Reset dimensions", "Restore resting (196×34), expanded (408×172), or all compact defaults.", dimResetRow);

        // 2. MUSIC BACKGROUND (Dynamic Album Colors, Ambient Glow Intensity, Background Blur, Transition Speed & Progress Bar)
        AddMusicCardAppearanceSection(s, isLast: true);
    }

    private void AddSurfaceSelectorRow(AppSettings s)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 16, 0, 16) };
        panel.Children.Add(new TextBlock { Text = "Surface", Foreground = Brushes.White, FontSize = 16, FontWeight = FontWeights.SemiBold });
        panel.Children.Add(new TextBlock
        {
            Text = "Glass refracts and gently softens whatever sits behind the island like a thick liquid lens. Graphite offers a lighter charcoal finish, Acrylic brings Windows 11's translucent flyout blur, and Pure black renders true #000 so OLED pixels stay completely off. Rosé, Lavender, Peach, Sakura, and Candy glass are soft tinted themes that pair each surface with its own accent and hairline.",
            Foreground = new SolidColorBrush(Color.FromRgb(168, 168, 176)),
            FontSize = 13.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 14)
        });

        var container = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            CornerRadius = new CornerRadius(14),
            Background = new SolidColorBrush(Color.FromArgb(90, 26, 26, 30)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(68, 68, 76)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 7, 8, 7)
        };

        // Exact 2-row 11-chip layout matching IMG-A:
        // Row 1: Black, Pure black, Pure white, Graphite, Glass, Acrylic
        // Row 2: Rosé, Lavender, Peach, Sakura, Candy glass
        var rowsStack = new StackPanel { Orientation = Orientation.Vertical };
        (SurfaceTheme Theme, string Label)[][] rows =
        [
            [
                (SurfaceTheme.Black, "Black"),
                (SurfaceTheme.PureBlack, "Pure black"),
                (SurfaceTheme.PureWhite, "Pure white"),
                (SurfaceTheme.Graphite, "Graphite"),
                (SurfaceTheme.Glass, "Glass"),
                (SurfaceTheme.Acrylic, "Acrylic")
            ],
            [
                (SurfaceTheme.Rose, "Rosé"),
                (SurfaceTheme.Lavender, "Lavender"),
                (SurfaceTheme.Peach, "Peach"),
                (SurfaceTheme.Sakura, "Sakura"),
                (SurfaceTheme.CandyGlass, "Candy glass")
            ]
        ];

        for (int r = 0; r < rows.Length; r++)
        {
            var rowPanel = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, r == 0 ? 0 : 4, 0, 0) };
            foreach (var (theme, label) in rows[r])
            {
                bool active = s.Surface == theme;
                var btn = new Button
                {
                    Style = (Style)Application.Current.FindResource(active ? "WhitePillButtonStyle" : "IconButtonStyle"),
                    Content = label,
                    Foreground = active ? new SolidColorBrush(Color.FromRgb(18, 18, 22)) : new SolidColorBrush(Color.FromRgb(218, 218, 226)),
                    Padding = new Thickness(14, 6, 14, 6),
                    Margin = new Thickness(2, 1, 2, 1),
                    FontSize = 13.5,
                    FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                    Focusable = true,
                    IsTabStop = true
                };
                AutomationProperties.SetName(btn, $"{label} surface");
                var captured = theme;
                btn.Click += (_, _) =>
                {
                    _app.Settings.Update(x =>
                    {
                        x.Surface = captured;
                        x.LiquidGlass.Enabled = captured is SurfaceTheme.Glass or SurfaceTheme.CandyGlass;
                    });
                    RefreshCurrentPageDeferred();
                };
                rowPanel.Children.Add(btn);
            }
            rowsStack.Children.Add(rowPanel);
        }

        container.Child = rowsStack;
        panel.Children.Add(container);

        // Short capture note below the chips
        panel.Children.Add(new TextBlock
        {
            Text = "Live Glass and Candy glass read the pixels directly behind the island, so Windows excludes them from most screen recordings and screen shares. Screenshots taken with PrtScn or Win+Shift+S still show the glass; pick another surface whenever you want the island to appear in recorded videos.",
            Foreground = new SolidColorBrush(Color.FromRgb(152, 152, 162)),
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 12, 0, 0)
        });

        PageContentStack.Children.Add(panel);
        AddDivider();
    }

    private void AddAccentSwatchesRow(AppSettings s)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 16, 0, 16) };
        panel.Children.Add(new TextBlock { Text = "Accent", Foreground = Brushes.White, FontSize = 16, FontWeight = FontWeights.SemiBold });
        panel.Children.Add(new TextBlock
        {
            Text = "Colours the visualizer, progress and level bars.",
            Foreground = new SolidColorBrush(Color.FromRgb(168, 168, 176)),
            FontSize = 13.5,
            Margin = new Thickness(0, 4, 0, 12)
        });

        string[] swatches =
        [
            "#FFFFFF", "#9333EA", "#0A84FF", "#A855F7", "#F43F5E", "#F59E0B", "#22C55E", "#38BDF8",
            "#F472B6", "#C4B5FD", "#FDBA74", "#FBCFE8"
        ];

        var wrap = new WrapPanel { MaxWidth = 340 };
        foreach (var hex in swatches)
        {
            bool selected = s.AccentHex.Equals(hex, StringComparison.OrdinalIgnoreCase);
            var rgb = RgbColor.FromHex(hex, new RgbColor(255, 255, 255));
            var ring = new Border
            {
                Width = 32,
                Height = 32,
                Margin = new Thickness(0, 0, 10, 10),
                CornerRadius = new CornerRadius(16),
                BorderBrush = selected ? Brushes.White : Brushes.Transparent,
                BorderThickness = new Thickness(selected ? 2 : 0),
                Padding = new Thickness(3),
                Cursor = Cursors.Hand,
                Child = new System.Windows.Shapes.Ellipse
                {
                    Fill = new SolidColorBrush(Color.FromRgb(rgb.R, rgb.G, rgb.B))
                }
            };
            var capturedHex = hex;
            ring.MouseLeftButtonUp += (_, _) =>
            {
                _app.Settings.Update(x => x.AccentHex = capturedHex);
                RefreshCurrentPageDeferred();
            };
            wrap.Children.Add(ring);
        }

        panel.Children.Add(wrap);
        PageContentStack.Children.Add(panel);
        AddDivider();
    }

    private void AddMusicCardAppearanceSection(AppSettings s, bool isLast = false)
    {
        AddGroupHeader("MUSIC BACKGROUND");

        AddSettingRow(
            "Dynamic Album Colors",
            "Extracts dominant & complementary pigments from the active song's album artwork (K-Means clustering) to illuminate the Liquid Glass background from behind. Falls back to neutral obsidian when no artwork is present.",
            MakeToggle(s.DynamicAlbumColors, v =>
            {
                _app.Settings.Update(x => x.DynamicAlbumColors = v);
                RefreshCurrentPageDeferred();
            }));

        AddSettingRow(
            "Ambient Glow Intensity",
            "Strength of the album-artwork color illumination radiating behind the music card (0–100%).",
            MakeSlider(0, 100, s.AmbientGlowIntensity, v => $"{v}%", v => _app.Settings.Update(x => x.AmbientGlowIntensity = v), enabled: s.DynamicAlbumColors),
            dimmed: !s.DynamicAlbumColors);

        AddSettingRow(
            "Background Blur",
            "Diffusion softness of the blurred album-art color field illuminating the glass from behind (0–36 px).",
            MakeSlider(0, 36, s.MusicBackgroundBlurPx, v => $"{v} px", v => _app.Settings.Update(x => x.MusicBackgroundBlurPx = v), enabled: s.DynamicAlbumColors),
            dimmed: !s.DynamicAlbumColors);

        AddSettingRow(
            "Color Transition Speed",
            "Crossfade duration when smoothly transitioning ambient glass colors between songs (150–1500 ms).",
            MakeSlider(150, 1500, s.ColorTransitionSpeedMs, v => $"{v} ms", v => _app.Settings.Update(x => x.ColorTransitionSpeedMs = v), enabled: s.DynamicAlbumColors, valueWidth: 64, tickFrequency: 25),
            dimmed: !s.DynamicAlbumColors);

        AddSettingRow(
            "Background",
            "Behind the music card: the cover's colours in soft streaks, or the island's plain surface. The palette button in the card's corner switches it too.",
            MakeSegmented(["Album colours", "Plain"], s.MusicBackdrop == MusicBackdropMode.MinimalObsidian ? 1 : 0, idx =>
                _app.Settings.Update(x => x.MusicBackdrop = idx == 0 ? MusicBackdropMode.DynamicGlow : MusicBackdropMode.MinimalObsidian)));

        var panel = new StackPanel { Margin = new Thickness(0, 16, 0, 16) };
        panel.Children.Add(new TextBlock { Text = "Progress bar", Foreground = Brushes.White, FontSize = 16, FontWeight = FontWeights.SemiBold });
        panel.Children.Add(new TextBlock
        {
            Text = "How the card shows how far the song has played. Wave ripples while it plays and lies flat when paused; Pixels shimmer behind a glowing head; Comet pulses and sheds sparks; Song shape draws the song as bars; Simple is a plain line; Hearts fill one by one.",
            Foreground = new SolidColorBrush(Color.FromRgb(168, 168, 176)),
            FontSize = 13.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 12)
        });

        var container = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            CornerRadius = new CornerRadius(12),
            BorderBrush = new SolidColorBrush(Color.FromRgb(76, 76, 82)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6)
        };
        var wrap = new WrapPanel { MaxWidth = 480 };
        (ProgressBarStyle Style, string Label)[] styles =
        [
            (ProgressBarStyle.Wave, "Wave"),
            (ProgressBarStyle.Pixels, "Pixels"),
            (ProgressBarStyle.Comet, "Comet"),
            (ProgressBarStyle.SongShape, "Song shape"),
            (ProgressBarStyle.Simple, "Simple"),
            (ProgressBarStyle.Hearts, "Hearts")
        ];
        foreach (var (st, label) in styles)
        {
            bool active = s.ProgressBarStyle == st;
            var btn = new Button
            {
                Style = (Style)Application.Current.FindResource(active ? "WhitePillButtonStyle" : "IconButtonStyle"),
                Content = label,
                Foreground = active ? new SolidColorBrush(Color.FromRgb(18, 18, 22)) : new SolidColorBrush(Color.FromRgb(210, 210, 218)),
                Padding = new Thickness(13, 5, 13, 5),
                Margin = new Thickness(2),
                FontSize = 13
            };
            btn.Click += (_, _) =>
            {
                _livePreview.SetPreviewOpen(true);
                _app.Settings.Update(x => x.ProgressBarStyle = st);
                RefreshCurrentPageDeferred();
            };
            wrap.Children.Add(btn);
        }
        container.Child = wrap;
        panel.Children.Add(container);
        PageContentStack.Children.Add(panel);
        if (!isLast) AddDivider();
    }

    // ==================== PAGE 3B: MUSIC & LYRICS ====================
    private void BuildMusicPage()
    {
        var s = _app.Settings.Current;
        AddPageHeader("SETTINGS", "Music");

        AddGroupHeader("LYRICS");
        AddSettingRow("Enable automatic lyrics detection", "Automatically look up verified lyrics via authorized LRCLIB API when music plays.",
            MakeToggle(s.EnableAutomaticLyrics, v => _app.Settings.Update(x => x.EnableAutomaticLyrics = v)));

        AddSettingRow("Automatic lyrics view", "Open the lyrics drawer automatically beneath the player whenever verified lyrics are found.",
            MakeToggle(s.ShowLyricsInMusicCard, v => _app.Settings.Update(x => x.ShowLyricsInMusicCard = v)));

        AddSettingRow("Automatically switch between Music and Lyrics", "Switch into Lyrics View automatically when a song with synchronized lyrics starts.",
            MakeToggle(s.AutoSwitchToLyricsView, v => _app.Settings.Update(x => x.AutoSwitchToLyricsView = v)));

        AddSettingRow("Show current lyric in resting pill", "Widen the resting pill smoothly to display the live karaoke-swept lyric line beside the artwork.",
            MakeToggle(s.ShowLyricsInRestingPill, v => _app.Settings.Update(x => x.ShowLyricsInRestingPill = v)));

        AddSettingRow("Lyrics synchronization", "Synchronize timestamped LRC lyrics with SMTC playback position and animate the karaoke sweep.",
            MakeToggle(s.EnableLyricsSync, v => _app.Settings.Update(x => x.EnableLyricsSync = v)));

        AddSettingRow("Show upcoming lyrics", "Display upcoming lines below the active line with progressive depth blur.",
            MakeToggle(s.ShowUpcomingLyrics, v => _app.Settings.Update(x => x.ShowUpcomingLyrics = v)));

        AddSettingRow("Preferred lyrics provider", "Authorized lyrics source used for verified track matching.",
            MakeDropdown(["LRCLIB", "Auto (LRCLIB Verified)"], s.PreferredLyricsProvider, v => _app.Settings.Update(x => x.PreferredLyricsProvider = v)));

        AddSettingRow("Lyrics font size", "Size of the active and upcoming lyrics lines (14–28 px).",
            MakeSlider(14, 28, s.LyricsFontSizePx, v => $"{v} px", v => _app.Settings.Update(x => x.LyricsFontSizePx = v)));

        AddMusicCardAppearanceSection(s, isLast: true);
    }

    private void AddFontSelectorRow(AppSettings s)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 16, 0, 16) };
        panel.Children.Add(new TextBlock { Text = "Font", Foreground = Brushes.White, FontSize = 16, FontWeight = FontWeights.SemiBold });
        panel.Children.Add(new TextBlock
        {
            Text = "The letters the island, the taskbar and this window write in. Every one writes all of Mac Island's languages; numbers keep their own even-width font.",
            Foreground = new SolidColorBrush(Color.FromRgb(168, 168, 176)),
            FontSize = 13.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 12)
        });

        var container = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            CornerRadius = new CornerRadius(12),
            BorderBrush = new SolidColorBrush(Color.FromRgb(76, 76, 82)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6)
        };
        var wrap = new WrapPanel { MaxWidth = 340 };
        (IslandFontFamily Font, string Label)[] fonts =
        [
            (IslandFontFamily.Geist, "Geist"),
            (IslandFontFamily.Inter, "Inter"),
            (IslandFontFamily.Roboto, "Roboto"),
            (IslandFontFamily.NotoSans, "Noto Sans"),
            (IslandFontFamily.Manrope, "Manrope"),
            (IslandFontFamily.Nunito, "Nunito")
        ];

        foreach (var (f, label) in fonts)
        {
            bool active = s.Font == f;
            var btn = new Button
            {
                Style = (Style)Application.Current.FindResource(active ? "WhitePillButtonStyle" : "IconButtonStyle"),
                Content = label,
                Foreground = active ? new SolidColorBrush(Color.FromRgb(18, 18, 22)) : new SolidColorBrush(Color.FromRgb(210, 210, 218)),
                Padding = new Thickness(13, 5, 13, 5),
                Margin = new Thickness(2),
                FontSize = 13
            };
            btn.Click += (_, _) =>
            {
                _app.Settings.Update(x => x.Font = f);
                RefreshCurrentPageDeferred();
            };
            wrap.Children.Add(btn);
        }
        container.Child = wrap;
        panel.Children.Add(container);
        PageContentStack.Children.Add(panel);
        AddDivider();
    }

    // ==================== PAGE 4: ISLAND ====================
    private void BuildIslandPage()
    {
        var s = _app.Settings.Current;
        AddPageHeader("SETTINGS", "Island");

        AddGroupHeader("SIZE & LENGTH");
        AddSettingRow("Open island length (width)", "Width of the expanded island in DIPs (360–900). Compact default: 408 DIP.",
            MakeSlider(IslandDimensionManager.MinExpandedWidth, IslandDimensionManager.MaxExpandedWidth, s.ExpandedWidthPx, v => $"{v} px", v =>
            {
                _livePreview.SetPreviewOpen(true);
                _app.Settings.Update(x => x.ExpandedWidthPx = v);
            }));

        AddSettingRow("Open island height", "Height of the expanded island in DIPs (150–460). Compact default: 172 DIP.",
            MakeSlider(IslandDimensionManager.MinExpandedHeight, IslandDimensionManager.MaxExpandedHeight, s.ExpandedHeightPx, v => $"{v} px", v =>
            {
                _livePreview.SetPreviewOpen(true);
                _app.Settings.Update(x => x.ExpandedHeightPx = v);
            }));

        var resetCompactBtn = new Button { Style = (Style)Application.Current.FindResource("WhitePillButtonStyle"), Content = "Reset to compact" };
        resetCompactBtn.Click += (_, _) =>
        {
            _app.Settings.Update(IslandDimensionManager.ResetAll);
            RefreshCurrentPageDeferred();
        };
        AddSettingRow("Reset to compact", "Restores compact open dimensions (408×172 DIP), resting pill (196×34 DIP), and 64 DIP album art.", resetCompactBtn);

        AddGroupHeader("CLOSE & VISIBILITY");
        AddSettingRow("Show island", "Show or hide the island on screen without exiting Mac Island.",
            MakeToggle(s.IslandVisible, v => _app.Settings.Update(x => x.IslandVisible = v)));

        AddSettingRow("Close when cursor leaves", "Automatically collapse the expanded island when the cursor moves away. Turn off to close only via the ✕ button, Escape, or a command/shortcut.",
            MakeToggle(s.AutoCloseOnCursorLeave, v =>
            {
                _app.Settings.Update(x => x.AutoCloseOnCursorLeave = v);
                RefreshCurrentPageDeferred();
            }));

        AddSettingRow("Auto-close distance", "Distance in pixels from the island edge that triggers a fast close.",
            MakeSlider(40, 300, s.AutoCloseDistancePx, v => $"{v} px", v => _app.Settings.Update(x => x.AutoCloseDistancePx = v), enabled: s.AutoCloseOnCursorLeave),
            dimmed: !s.AutoCloseOnCursorLeave);

        var manualBtns = new StackPanel { Orientation = Orientation.Horizontal };
        var openNow = new Button { Style = (Style)Application.Current.FindResource("WhitePillButtonStyle"), Content = "Open", Margin = new Thickness(0, 0, 8, 0) };
        openNow.Click += (_, _) => _app.RequestOpenIsland();
        var closeNow = new Button { Style = (Style)Application.Current.FindResource("IslandPillButtonStyle"), Content = "Close" };
        closeNow.Click += (_, _) => _app.RequestCloseIsland();
        manualBtns.Children.Add(openNow);
        manualBtns.Children.Add(closeNow);
        AddSettingRow("Manual control", "Expand or collapse the island right now.", manualBtns);

        AddGroupHeader("PLACEMENT & TRIGGERS");

        AddSettingRow("Monitor", "Which display the island attaches to.",
            MakeDropdown(["Primary", "Follow cursor"], s.MonitorMode, v => _app.Settings.Update(x => x.MonitorMode = v)));

        AddSettingRow("Position", "Anchor along the top edge of the monitor.",
            MakeSegmented(["Top left", "Top center", "Top right"],
                s.ScreenEdge == IslandEdge.TopLeft ? 0 : s.ScreenEdge == IslandEdge.TopRight ? 2 : 1,
                idx => _app.Settings.Update(x => x.ScreenEdge = idx == 0 ? IslandEdge.TopLeft : idx == 2 ? IslandEdge.TopRight : IslandEdge.TopCenter)));

        AddSettingRow("Open trigger", "Expand when resting the pointer on the pill, or only when clicked.",
            MakeSegmented(["Hover", "Click"], (int)s.OpenTrigger, idx => _app.Settings.Update(x => x.OpenTrigger = (OpenTriggerMode)idx)));

        AddSettingRow("Hover open delay", "Milliseconds the pointer rests on the pill before opening.",
            MakeSlider(0, 600, s.HoverOpenDelayMs, v => $"{v} ms", v => _app.Settings.Update(x => x.HoverOpenDelayMs = v)));

        AddSettingRow("Hover close delay", "Grace period before collapsing after the pointer leaves.",
            MakeSlider(80, 1200, s.HoverCloseDelayMs, v => $"{v} ms", v => _app.Settings.Update(x => x.HoverCloseDelayMs = v)));

        AddSettingRow("Hide in fullscreen", "Hide the island automatically while watching fullscreen videos or presentations.",
            MakeToggle(s.HideInFullscreen, v => _app.Settings.Update(x => x.HideInFullscreen = v)));

        AddSettingRow("Scroll wheel on pill", "What happens when scrolling the mouse wheel directly over the resting pill.",
            MakeDropdown(["Volume", "Brightness", "TrackSkip", "None"], s.ScrollGesture.ToString(), v =>
            {
                if (Enum.TryParse<PillScrollGesture>(v, out var g))
                    _app.Settings.Update(x => x.ScrollGesture = g);
            }));

        AddGroupHeader("SYSTEM HUD");
        AddSettingRow("Enable Volume HUD", "Show animated HUD automatically when system volume or mute changes via keyboard, Windows, or Mac Island.",
            MakeToggle(s.EnableVolumeHud, v => _app.Settings.Update(x => x.EnableVolumeHud = v)));

        AddSettingRow("Enable Brightness HUD", "Show animated HUD automatically when display brightness changes.",
            MakeToggle(s.EnableBrightnessHud, v => _app.Settings.Update(x => x.EnableBrightnessHud = v)));

        AddSettingRow("Volume HUD display duration", "How long the volume HUD stays visible before smoothly collapsing.",
            MakeSlider(600, 6000, s.VolumeHudDurationMs, v => $"{v} ms", v => _app.Settings.Update(x => x.VolumeHudDurationMs = v)));

        AddSettingRow("Brightness HUD display duration", "How long the brightness HUD stays visible before smoothly collapsing.",
            MakeSlider(600, 6000, s.BrightnessHudDurationMs, v => $"{v} ms", v => _app.Settings.Update(x => x.BrightnessHudDurationMs = v)));

        AddSettingRow("HUD positioning", "Display the HUD inside the top island pill or as a vertical concave notch along the right screen edge.",
            MakeSegmented(["Top island", "Right side edge"], s.HudPosition == HudPositionMode.TopIsland ? 0 : 1, idx =>
                _app.Settings.Update(x => x.HudPosition = idx == 0 ? HudPositionMode.TopIsland : HudPositionMode.RightSideEdge)));

        AddSettingRow("HUD animation style", "Spring uses physical bounce; Smooth glides cleanly without overshoot.",
            MakeSegmented(["Spring", "Smooth"], (int)s.HudAnimation, idx =>
                _app.Settings.Update(x => x.HudAnimation = (HudAnimationStyle)idx)));

        var testHudRow = new StackPanel { Orientation = Orientation.Horizontal };
        var testVol = new Button { Style = (Style)Application.Current.FindResource("WhitePillButtonStyle"), Content = "Test Volume HUD", Margin = new Thickness(0, 0, 8, 0) };
        testVol.Click += (_, _) => _app.Hud.OnVolumeChanged(_app.Audio.GetMasterVolumePercent(), _app.Audio.IsOutputMuted(), 5, _app.EffectiveReduceMotion);
        var testBrt = new Button { Style = (Style)Application.Current.FindResource("IslandPillButtonStyle"), Content = "Test Brightness HUD" };
        testBrt.Click += (_, _) => _app.Hud.OnBrightnessChanged(_app.SystemControls.GetBrightness().Percent, 5, _app.EffectiveReduceMotion);
        testHudRow.Children.Add(testVol);
        testHudRow.Children.Add(testBrt);
        AddSettingRow("Preview System HUD", "Trigger a live Volume or Brightness HUD animation immediately.", testHudRow, isLast: true);
    }

    // ==================== PAGE 5: TASKBAR ====================
    private void BuildTaskbarPage()
    {
        var s = _app.Settings.Current;
        AddPageHeader("SETTINGS", "Taskbar");
        AddGroupHeader("TASKBAR INTEGRATION");

        AddSettingRow("Sync font with taskbar", "Use your chosen Appearance font across companion widgets and taskbar surfaces.",
            MakeToggle(s.SyncTaskbarFont, v => _app.Settings.Update(x => x.SyncTaskbarFont = v)));

        AddSettingRow("Taskbar companion mode", "Coordinate media and notification visibility with the Windows taskbar.",
            MakeToggle(s.TaskbarCompanionEnabled, v => _app.Settings.Update(x => x.TaskbarCompanionEnabled = v)), isLast: true);
    }

    // ==================== PAGE 6: PANELS ====================
    private void BuildPanelsPage()
    {
        var s = _app.Settings.Current;
        AddPageHeader("SETTINGS", "Panels");
        AddGroupHeader("ISLAND TABS");

        foreach (var tabCfg in s.Tabs)
        {
            var captured = tabCfg.Id;
            AddSettingRow(
                captured.ToString(),
                $"Show the {captured} tab icon in the expanded island strip.",
                MakeToggle(tabCfg.Enabled, v => _app.Settings.Update(x =>
                {
                    var item = x.Tabs.FirstOrDefault(t => t.Id == captured);
                    if (item is not null) item.Enabled = v;
                })));
        }

        AddGroupHeader("NOTIFICATIONS");
        AddSettingRow("Enable notification integration", "Expand the resting island smoothly to display incoming Windows notifications.",
            MakeToggle(s.EnableNotificationIntegration, v => _app.Settings.Update(x => x.EnableNotificationIntegration = v)));

        AddSettingRow("Notification display duration", "How long each notification banner remains visible on the island.",
            MakeSlider(1500, 15000, s.NotificationDisplayDurationMs, v => $"{v / 1000.0:0.0} s", v => _app.Settings.Update(x => x.NotificationDisplayDurationMs = v)));

        AddSettingRow("Keep notifications longer", "Doubles banner display time so you have extra time to read.",
            MakeToggle(s.KeepNoticesLonger, v => _app.Settings.Update(x => x.KeepNoticesLonger = v)));

        AddSettingRow("Group notifications", "Combine multiple notifications from the same app with a +N badge.",
            MakeToggle(s.GroupNotifications, v => _app.Settings.Update(x => x.GroupNotifications = v)));

        AddSettingRow("Show application icon", "Display the originating application's badge/icon inside banners and history.",
            MakeToggle(s.ShowNotificationAppIcon, v => _app.Settings.Update(x => x.ShowNotificationAppIcon = v)));

        AddSettingRow("Show notification history", "Keep dismissed and past notifications listed inside the Notifications tab.",
            MakeToggle(s.ShowNotificationHistory, v => _app.Settings.Update(x => x.ShowNotificationHistory = v)));

        AddSettingRow("Enable notification sounds", "Play a soft chime when a new banner arrives on the island.",
            MakeToggle(s.EnableNotificationSounds, v => _app.Settings.Update(x => x.EnableNotificationSounds = v)));

        AddSettingRow("Hide sensitive notification content", "Mask notification message bodies inside banners and the Notifications tab.",
            MakeToggle(s.HideSensitiveNotificationContent, v => _app.Settings.Update(x => x.HideSensitiveNotificationContent = v)));

        var testNotifBtn = new Button { Style = (Style)Application.Current.FindResource("WhitePillButtonStyle"), Content = "Test Notification" };
        testNotifBtn.Click += (_, _) => _app.Notifications.PushInternalNotice("Messages", "Smart Notification Preview", "Incoming Windows alerts expand smoothly inside Mac Island.", "#0A84FF");
        AddSettingRow("Preview notification banner", "Send a test banner through the priority Notification Queue.", testNotifBtn);

        AddGroupHeader("HISTORY");
        AddSettingRow("Clipboard history limit", "Maximum copied items kept in the Clipboard carousel.",
            MakeSlider(10, 200, s.MaxClipboardItems, v => $"{v}", v => _app.Settings.Update(x => x.MaxClipboardItems = v)), isLast: true);
    }

    // ==================== PAGE 7: WIDGETS ====================
    private void BuildWidgetsPage()
    {
        var s = _app.Settings.Current;
        AddPageHeader("SETTINGS", "Widgets");
        AddGroupHeader("ACTIVE WIDGET SLOTS (MAX 4)");

        bool slotsFull = s.ActiveWidgets.Count >= 4;
        foreach (var kind in Enum.GetValues<WidgetKind>())
        {
            bool active = s.ActiveWidgets.Contains(kind);
            var toggle = MakeToggle(active, v =>
            {
                _app.Settings.Update(x =>
                {
                    if (v && !x.ActiveWidgets.Contains(kind) && x.ActiveWidgets.Count < 4)
                        x.ActiveWidgets.Add(kind);
                    else if (!v && x.ActiveWidgets.Count > 1)
                        x.ActiveWidgets.Remove(kind);
                });
                RefreshCurrentPageDeferred();
            });

            if (!active && slotsFull)
            {
                toggle.IsEnabled = false;
                // Exact native Windows tooltip caught in frame f_0248 of the user's video!
                ToolTipService.SetShowOnDisabled(toggle, true);
                toggle.ToolTip = "Remove one to add another";
            }

            AddSettingRow(kind.ToString(), active ? "Shown in the 2×2 Widgets dashboard." : "Available widget slot.", toggle, dimmed: !active && slotsFull);
        }

        AddGroupHeader("WEATHER & FOCUS");
        var cityBox = new TextBox
        {
            Width = 180,
            Height = 32,
            Padding = new Thickness(10, 5, 10, 5),
            Background = new SolidColorBrush(Color.FromRgb(48, 48, 54)),
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromRgb(78, 78, 86)),
            Text = s.WeatherCity
        };
        cityBox.LostFocus += (_, _) =>
        {
            var city = string.IsNullOrWhiteSpace(cityBox.Text) ? "Auto" : cityBox.Text.Trim();
            _app.Settings.Update(x => x.WeatherCity = city);
            _ = _app.Weather.RefreshAsync(city);
        };
        AddSettingRow("Weather city", "Use 'Auto' for IP geolocation or type a city name.", cityBox);

        AddSettingRow("Temperature unit", "Switch between Celsius and Fahrenheit.",
            MakeSegmented(["°C", "°F"], s.WeatherUseFahrenheit ? 1 : 0, idx => _app.Settings.Update(x => x.WeatherUseFahrenheit = idx == 1)));

        AddSettingRow("Focus work duration", "Default focus block length in minutes.",
            MakeSlider(5, 90, s.FocusWorkMinutes, v => $"{v} min", v => _app.Settings.Update(x => x.FocusWorkMinutes = v)));

        AddSettingRow("Show GPU temperature", "Display thermal temperature beside GPU utilization.",
            MakeToggle(s.ShowGpuTemperature, v => _app.Settings.Update(x => x.ShowGpuTemperature = v)), isLast: true);
    }

    // ==================== PAGE 8: WALLPAPER ====================
    private void BuildWallpaperPage()
    {
        var s = _app.Settings.Current;
        AddPageHeader("SETTINGS", "Wallpaper");
        AddGroupHeader("AMBIENT HARMONY");

        AddSettingRow("Sync idle tint with wallpaper", "Subtly harmonize the resting island glow with your desktop aesthetic.",
            MakeToggle(s.SyncIdleTintWithWallpaper, v => _app.Settings.Update(x => x.SyncIdleTintWithWallpaper = v)), isLast: true);
    }

    // ==================== PAGE 9: CALLS ====================
    private void BuildCallsPage()
    {
        var s = _app.Settings.Current;
        AddPageHeader("SETTINGS", "Calls");
        AddGroupHeader("MEETING READINESS");

        AddSettingRow("Auto-show on active call", "Surface call mic status on the resting pill whenever an app activates your microphone.",
            MakeToggle(s.AutoShowOnActiveCall, v => _app.Settings.Update(x => x.AutoShowOnActiveCall = v)));

        AddSettingRow("Mirror camera preview", "Flip the 'Check camera' video feed horizontally like a mirror.",
            MakeToggle(s.MirrorCameraPreview, v => _app.Settings.Update(x => x.MirrorCameraPreview = v)), isLast: true);
    }

    // ==================== PAGE 10: STREAMING ====================
    private void BuildStreamingPage()
    {
        var s = _app.Settings.Current;
        AddPageHeader("SETTINGS", "Streaming");
        AddGroupHeader("PRIVACY & CAPTURE EXCLUSION");

        AddSettingRow(
            "Hide from screen capture",
            "Excludes the island and Settings window from OBS, Discord, Teams, and screen recorders using Windows capture protection (WDA_EXCLUDEFROMCAPTURE).",
            MakeToggle(s.HideFromScreenCapture, v => _app.Settings.Update(x => x.HideFromScreenCapture = v)));

        AddSettingRow(
            "Protect private panels while sharing",
            "Keep clipboard snippets and notification bodies discreet during screen-sharing sessions.",
            MakeToggle(s.BlurPrivateContentWhenSharing, v => _app.Settings.Update(x => x.BlurPrivateContentWhenSharing = v)), isLast: true);
    }

    // ==================== PAGE 11: GAMING ====================
    private void BuildGamingPage()
    {
        var s = _app.Settings.Current;
        AddPageHeader("SETTINGS", "Gaming");
        AddGroupHeader("GAME DETECTION");

        AddSettingRow("Hide in fullscreen games", "Automatically hide the island whenever a fullscreen game takes focus.",
            MakeToggle(s.HideInFullscreenGames, v => _app.Settings.Update(x => x.HideInFullscreenGames = v)));

        AddSettingRow("Silence notices during gameplay", "Suppress transient toast popups while playing fullscreen games.",
            MakeToggle(s.SilenceNoticesDuringGaming, v => _app.Settings.Update(x => x.SilenceNoticesDuringGaming = v)), isLast: true);
    }

    // ==================== PAGE 12: AI AGENTS ====================
    private void BuildAiAgentsPage()
    {
        var s = _app.Settings.Current;
        AddPageHeader("SETTINGS", "AI agents");
        AddGroupHeader("LOCAL AGENT HOOKS");

        AddSettingRow("Enable AI agent monitor",
            $"Listens on http://127.0.0.1:{s.AiAgentWebhookPort}/ for JSON status updates ({{\"agent\":\"Antigravity\",\"status\":\"finished\",\"message\":\"Build passed\"}}).",
            MakeToggle(s.EnableAiAgentMonitor, v => _app.Settings.Update(x => x.EnableAiAgentMonitor = v)));

        AddSettingRow("Notify on completion", "Show a notice on the island and in Notifications when an AI agent finishes a run.",
            MakeToggle(s.NotifyOnAgentCompletion, v => _app.Settings.Update(x => x.NotifyOnAgentCompletion = v)));

        var testBtn = new Button
        {
            Style = (Style)Application.Current.FindResource("WhitePillButtonStyle"),
            Content = "Send test notice"
        };
        testBtn.Click += (_, _) => _app.AiAgents.SimulateAgentNotice("Antigravity", "Agent finished: Run The Code");
        AddSettingRow("Test agent notice", "Preview how AI agent completions appear on the island and Notifications tab.", testBtn, isLast: true);
    }

    // ==================== PAGE 13: TOOLS ====================
    private void BuildToolsPage()
    {
        var s = _app.Settings.Current;
        AddPageHeader("SETTINGS", "Tools");
        AddGroupHeader("CAPTURE & RECORDING");

        AddSettingRow("Auto-copy screenshots", "Copy every Screenshot and Snip directly to the Windows clipboard.",
            MakeToggle(s.AutoCopyScreenshots, v => _app.Settings.Update(x => x.AutoCopyScreenshots = v)));

        AddSettingRow("Recording frame rate", "Capture smoothness for screen recordings.",
            MakeSegmented(["30 FPS", "60 FPS"], s.RecordingFps >= 45 ? 1 : 0, idx => _app.Settings.Update(x => x.RecordingFps = idx == 0 ? 30 : 60)));

        var openFolderBtn = new Button
        {
            Style = (Style)Application.Current.FindResource("IslandPillButtonStyle"),
            Content = "Open folder"
        };
        openFolderBtn.Click += (_, _) =>
        {
            var dir = _app.Capture.ResolveOutputFolder(s.CaptureSaveFolder);
            Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
        };
        AddSettingRow("Screenshots & recordings folder", _app.Capture.ResolveOutputFolder(s.CaptureSaveFolder), openFolderBtn, isLast: true);
    }

    // ==================== PAGE 14: KEYS ====================
    private void BuildKeysPage()
    {
        var s = _app.Settings.Current;
        AddPageHeader("SETTINGS", "Keys");
        AddGroupHeader("GLOBAL KEYBOARD SHORTCUTS");

        var mono = (FontFamily)Application.Current.FindResource("MonoFont");
        foreach (var binding in s.Shortcuts)
        {
            var box = new TextBox
            {
                Width = 170,
                Height = 30,
                FontFamily = mono,
                FontSize = 12,
                TextAlignment = TextAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(Color.FromRgb(42, 42, 48)),
                Foreground = Brushes.White,
                CaretBrush = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(78, 78, 86)),
                Text = binding.Keys
            };
            var actionId = binding.ActionId;
            box.LostFocus += (_, _) =>
            {
                _app.Settings.Update(x =>
                {
                    var item = x.Shortcuts.FirstOrDefault(k => k.ActionId == actionId);
                    if (item is not null) item.Keys = box.Text.Trim();
                });
            };
            AddSettingRow(binding.Label, $"Action ID: {binding.ActionId}", box);
        }
    }

    // ==================== PAGE 15: ABOUT ====================
    private void BuildAboutPage()
    {
        var s = _app.Settings.Current;
        AddPageHeader("SETTINGS", "About");
        AddGroupHeader("MAC ISLAND");

        AddSettingRow("Version", $"Mac Island 1.0.0.0 · .NET 10 · Renderer: {(s.DrawWithProcessor ? "Processor (CPU)" : "Hardware Accelerated")}",
            new TextBlock
            {
                Text = "1.0.0.0",
                FontFamily = (FontFamily)Application.Current.FindResource("MonoFont"),
                Foreground = new SolidColorBrush(Color.FromRgb(180, 180, 188)),
                FontSize = 13
            });

        var exportBtn = new Button { Style = (Style)Application.Current.FindResource("IslandPillButtonStyle"), Content = "Export JSON" };
        exportBtn.Click += (_, _) =>
        {
            var dlg = new Microsoft.Win32.SaveFileDialog { FileName = "mac-island-settings.json", Filter = "JSON (*.json)|*.json" };
            if (dlg.ShowDialog() == true)
                File.WriteAllText(dlg.FileName, _app.Settings.ExportJson());
        };
        AddSettingRow("Export settings", "Save a backup of all preferences, bookmarks, and shortcuts.", exportBtn);

        var importBtn = new Button { Style = (Style)Application.Current.FindResource("IslandPillButtonStyle"), Content = "Import JSON" };
        importBtn.Click += (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "JSON (*.json)|*.json" };
            if (dlg.ShowDialog() == true && _app.Settings.TryImportJson(File.ReadAllText(dlg.FileName)))
                SelectPage("About");
        };
        AddSettingRow("Import settings", "Restore a previously exported Mac Island configuration file.", importBtn);

        var resetBtn = new Button
        {
            Style = (Style)Application.Current.FindResource("IslandPillButtonStyle"),
            Content = "Reset all settings",
            Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113))
        };
        resetBtn.Click += (_, _) =>
        {
            _app.Settings.ResetToDefaults();
            SelectPage("General");
        };
        AddSettingRow("Reset to defaults", "Restore every setting back to factory defaults.", resetBtn, isLast: true);
    }

    // ==================== REUSABLE MONOCHROME SETTINGS ROW BUILDERS ====================

    private void AddPageHeader(string overline, string title)
    {
        PageContentStack.Children.Add(new TextBlock
        {
            Text = overline,
            FontFamily = (FontFamily)Application.Current.FindResource("MonoFont"),
            Foreground = new SolidColorBrush(Color.FromRgb(138, 138, 146)),
            FontSize = 11,
            Margin = new Thickness(0, 4, 0, 2)
        });
        PageContentStack.Children.Add(new TextBlock
        {
            Text = title,
            Foreground = Brushes.White,
            FontSize = 36,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 14)
        });
    }

    private void AddGroupHeader(string label)
    {
        PageContentStack.Children.Add(new TextBlock
        {
            Text = label,
            FontFamily = (FontFamily)Application.Current.FindResource("MonoFont"),
            Foreground = new SolidColorBrush(Color.FromRgb(138, 138, 146)),
            FontSize = 11,
            Margin = new Thickness(0, 22, 0, 8)
        });
        AddDivider();
    }

    private void AddDivider()
    {
        PageContentStack.Children.Add(new Border
        {
            Height = 1,
            Background = new SolidColorBrush(Color.FromRgb(62, 62, 66))
        });
    }

    private void AddSettingRow(string label, string description, FrameworkElement control, bool dimmed = false, bool isLast = false)
    {
        var row = new Grid { Margin = new Thickness(0, 16, 0, 16), Opacity = dimmed ? 0.45 : 1.0 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(new TextBlock
        {
            Text = label,
            Foreground = Brushes.White,
            FontSize = 16,
            FontWeight = FontWeights.SemiBold
        });
        left.Children.Add(new TextBlock
        {
            Text = description,
            Foreground = new SolidColorBrush(_app.EffectiveHighContrast ? Color.FromRgb(212, 212, 220) : Color.FromRgb(168, 168, 176)),
            FontSize = 13.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0)
        });
        Grid.SetColumn(left, 0);
        row.Children.Add(left);

        control.VerticalAlignment = VerticalAlignment.Center;
        control.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(control, 2);
        row.Children.Add(control);

        PageContentStack.Children.Add(row);
        if (!isLast) AddDivider();
    }

    private static CheckBox MakeToggle(bool value, Action<bool> onChanged)
    {
        var cb = new CheckBox
        {
            Style = (Style)Application.Current.FindResource("MonochromeToggleStyle"),
            IsChecked = value
        };
        cb.Checked += (_, _) => onChanged(true);
        cb.Unchecked += (_, _) => onChanged(false);
        return cb;
    }

    private static ComboBox MakeDropdown(string[] options, string current, Action<string> onChanged)
    {
        var combo = new ComboBox
        {
            Style = (Style)Application.Current.FindResource("DarkComboBoxStyle"),
            Width = 228,
            ItemsSource = options,
            SelectedItem = options.Contains(current) ? current : options[0]
        };
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is string s) onChanged(s);
        };
        return combo;
    }

    private static ComboBox MakeTriStateDropdown(TriStateSystemMode mode, Action<TriStateSystemMode> onChanged)
    {
        string[] opts = ["Same as Windows", "On", "Off"];
        string cur = mode switch { TriStateSystemMode.On => "On", TriStateSystemMode.Off => "Off", _ => "Same as Windows" };
        return MakeDropdown(opts, cur, s => onChanged(s switch
        {
            "On" => TriStateSystemMode.On,
            "Off" => TriStateSystemMode.Off,
            _ => TriStateSystemMode.SameAsWindows
        }));
    }

    private static Border MakeSegmented(string[] options, int selectedIndex, Action<int> onSelected, bool enabled = true)
    {
        var pill = new Border
        {
            CornerRadius = new CornerRadius(17),
            Background = new SolidColorBrush(Color.FromRgb(34, 34, 38)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(74, 74, 80)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(3),
            IsEnabled = enabled
        };

        var stack = new StackPanel { Orientation = Orientation.Horizontal };
        var buttons = new List<Button>();

        void StyleButtons(int activeIdx)
        {
            for (int i = 0; i < buttons.Count; i++)
            {
                bool sel = i == activeIdx;
                buttons[i].Background = sel ? new SolidColorBrush(Color.FromRgb(245, 245, 245)) : Brushes.Transparent;
                buttons[i].Foreground = sel ? new SolidColorBrush(Color.FromRgb(18, 18, 22)) : new SolidColorBrush(Color.FromRgb(204, 204, 212));
            }
        }

        for (int i = 0; i < options.Length; i++)
        {
            int idx = i;
            var btn = new Button
            {
                Style = (Style)Application.Current.FindResource("IconButtonStyle"),
                Content = options[i],
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Padding = new Thickness(14, 5, 14, 5)
            };
            btn.Click += (_, _) =>
            {
                StyleButtons(idx);
                onSelected(idx);
            };
            buttons.Add(btn);
            stack.Children.Add(btn);
        }

        StyleButtons(Math.Clamp(selectedIndex, 0, options.Length - 1));
        pill.Child = stack;
        return pill;
    }

    private static StackPanel MakeSlider(int min, int max, int value, Func<int, string> format, Action<int> onChanged, bool enabled = true, double valueWidth = 56, int tickFrequency = 1)
    {
        var mono = (FontFamily)Application.Current.FindResource("MonoFont");
        var stack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var valText = new TextBlock
        {
            Text = format(value),
            FontFamily = mono,
            Foreground = new SolidColorBrush(Color.FromRgb(220, 220, 228)),
            FontSize = 13,
            Width = valueWidth,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0)
        };
        var slider = new Slider
        {
            Style = (Style)Application.Current.FindResource("MonochromeSliderStyle"),
            Width = valueWidth > 72 ? 156 : 178,
            Minimum = min,
            Maximum = max,
            Value = Math.Clamp(value, min, max),
            IsSnapToTickEnabled = true,
            TickFrequency = Math.Max(1, tickFrequency),
            IsEnabled = enabled
        };
        slider.ValueChanged += (_, e) =>
        {
            int v = (int)Math.Round(e.NewValue);
            valText.Text = format(v);
            onChanged(v);
        };
        stack.Children.Add(slider);
        stack.Children.Add(valText);
        return stack;
    }

    private static StackPanel MakeDoubleSlider(double min, double max, double step, double value, Func<double, string> format, Action<double> onChanged, bool enabled = true, double valueWidth = 64)
    {
        var mono = (FontFamily)Application.Current.FindResource("MonoFont");
        var stack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var valText = new TextBlock
        {
            Text = format(value),
            FontFamily = mono,
            Foreground = new SolidColorBrush(Color.FromRgb(220, 220, 228)),
            FontSize = 13,
            Width = valueWidth,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0)
        };
        var slider = new Slider
        {
            Style = (Style)Application.Current.FindResource("MonochromeSliderStyle"),
            Width = valueWidth > 72 ? 156 : 178,
            Minimum = min,
            Maximum = max,
            Value = Math.Clamp(value, min, max),
            IsSnapToTickEnabled = true,
            TickFrequency = step,
            IsEnabled = enabled
        };
        slider.ValueChanged += (_, e) =>
        {
            double v = Math.Round(e.NewValue / step) * step;
            valText.Text = format(v);
            onChanged(v);
        };
        stack.Children.Add(slider);
        stack.Children.Add(valText);
        return stack;
    }

    private static TextBlock MakeFooterLink(string text, Action onClick)
    {
        var tb = new TextBlock
        {
            Text = text,
            Foreground = new SolidColorBrush(Color.FromRgb(152, 152, 160)),
            FontSize = 13,
            Margin = new Thickness(0, 12, 0, 0),
            Cursor = Cursors.Hand
        };
        tb.MouseLeftButtonUp += (_, _) => onClick();
        return tb;
    }
}
