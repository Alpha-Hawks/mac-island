using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using NotchIsland.App.Services;
using NotchIsland.App.Views;

namespace NotchIsland.App;

public partial class App : Application
{
    private AppController? _controller;
    private IslandWindow? _islandWindow;
    private SettingsWindow? _settingsWindow;
    private TrayIconManager? _tray;
    private SingleInstanceIpcService? _ipc;
    private System.Threading.Mutex? _singleInstanceMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Global crash safety net: log any unexpected UI/background exception instead of silently terminating
        DispatcherUnhandledException += (_, exArgs) =>
        {
            LogException("DispatcherUnhandledException", exArgs.Exception);
            exArgs.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, exArgs) =>
        {
            if (exArgs.ExceptionObject is Exception ex)
                LogException("AppDomainUnhandledException", ex);
        };
        TaskScheduler.UnobservedTaskException += (_, exArgs) =>
        {
            LogException("UnobservedTaskException", exArgs.Exception);
            exArgs.SetObserved();
        };

        string cliCmd = ResolveCliCommand(e.Args);

        // Strictly standalone single-instance isolation (Global\MacIsland_Standalone_Mutex_v2)
        // Guarantees zero interaction or collision with any other notch/island app installed on Windows!
        _singleInstanceMutex = new System.Threading.Mutex(true, SingleInstanceIpcService.MutexName, out bool isFirstInstance);
        if (!isFirstInstance)
        {
            SingleInstanceIpcService.TrySendCommand(string.IsNullOrEmpty(cliCmd) ? "toggle" : cliCmd);
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            Shutdown(0);
            return;
        }

        // If asked to close/quit/hide when Mac Island is not running, exit cleanly without launching.
        if (cliCmd is "quit" or "close" or "hide")
        {
            _singleInstanceMutex.ReleaseMutex();
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            Shutdown(0);
            return;
        }

        _controller = new AppController();

        // Honor "Draw with the processor" setting immediately on startup
        if (_controller.Settings.Current.DrawWithProcessor)
        {
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        }

        _islandWindow = new IslandWindow(_controller);
        _controller.OpenSettingsRequested += () => Dispatcher.Invoke(ShowSettingsWindow);
        _controller.TriggerSnipRequested += () => Dispatcher.Invoke(RunRegionSnip);
        _controller.QuitAppRequested += () => Dispatcher.Invoke(ShutdownGracefully);

        _tray = new TrayIconManager(
            _controller,
            onToggleIsland: () => Dispatcher.Invoke(() => _islandWindow?.ToggleOpenClose()),
            onOpenSettings: () => Dispatcher.Invoke(ShowSettingsWindow),
            onQuit: () => Dispatcher.Invoke(ShutdownGracefully));

        _ipc = new SingleInstanceIpcService();
        _ipc.CommandReceived += cmd => Dispatcher.Invoke(() => ExecuteCommand(cmd));
        _ipc.StartServer();

        _islandWindow.Show();

        if (!string.IsNullOrEmpty(cliCmd))
        {
            if (_islandWindow.IsLoaded)
            {
                Dispatcher.BeginInvoke(() => ExecuteCommand(cliCmd));
            }
            else
            {
                RoutedEventHandler? onLoadedOnce = null;
                onLoadedOnce = (_, _) =>
                {
                    _islandWindow.Loaded -= onLoadedOnce;
                    Dispatcher.BeginInvoke(() => ExecuteCommand(cliCmd));
                };
                _islandWindow.Loaded += onLoadedOnce;
            }
        }
    }

    private static string ResolveCliCommand(string[] args)
    {
        foreach (var raw in args)
        {
            var a = raw.Trim().TrimStart('-', '/').ToLowerInvariant();
            if (a is "open" or "expand" or "close" or "collapse" or "toggle" or "hide" or "show" or "settings" or "quit" or "exit")
                return a switch
                {
                    "expand" => "open",
                    "collapse" => "close",
                    "exit" => "quit",
                    _ => a
                };
        }
        return string.Empty;
    }

    private void ExecuteCommand(string cmd)
    {
        if (_controller is null || _islandWindow is null) return;
        switch (cmd)
        {
            case "open":
                _controller.Settings.Update(s => s.IslandVisible = true);
                _islandWindow.ExpandIsland();
                break;
            case "close":
                _islandWindow.CollapseIsland();
                break;
            case "toggle":
                if (!_controller.Settings.Current.IslandVisible)
                    _controller.Settings.Update(s => s.IslandVisible = true);
                _islandWindow.ToggleOpenClose();
                break;
            case "hide":
                _controller.Settings.Update(s => s.IslandVisible = false);
                break;
            case "show":
                _controller.Settings.Update(s => s.IslandVisible = true);
                break;
            case "settings":
                ShowSettingsWindow();
                break;
            case "quit":
                ShutdownGracefully();
                break;
        }
    }

    private void ShowSettingsWindow()
    {
        if (_controller is null) return;
        _settingsWindow ??= new SettingsWindow(_controller);
        if (!_settingsWindow.IsVisible)
            _settingsWindow.Show();
        if (_settingsWindow.WindowState == WindowState.Minimized)
            _settingsWindow.WindowState = WindowState.Normal;
        _settingsWindow.Activate();
    }

    private void RunRegionSnip()
    {
        if (_controller is null) return;
        _islandWindow?.CollapseIsland();
        var snip = new SnipOverlayWindow();
        if (snip.ShowDialog() == true && snip.SelectedPhysicalRegion is { } rect)
        {
            var file = _controller.Capture.CaptureRegion(
                rect,
                _controller.Settings.Current.CaptureSaveFolder,
                _controller.Settings.Current.AutoCopyScreenshots);
            _controller.Notifications.PushInternalNotice("Snipping", "Screenshot copied to clipboard", "Automatically saved to screenshots folder.", "#34D399");
            _controller.ShowTransientNotice("Snip saved", System.IO.Path.GetFileName(file), "#34D399");
        }
    }

    private void ShutdownGracefully()
    {
        _ipc?.Dispose();
        _tray?.Dispose();
        _settingsWindow?.Hide();
        _islandWindow?.Close();
        _controller?.Dispose();
        ReleaseSingleInstanceMutex();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _ipc?.Dispose();
        _tray?.Dispose();
        _controller?.Dispose();
        ReleaseSingleInstanceMutex();
        base.OnExit(e);
    }

    private static void LogException(string source, Exception ex)
    {
        try
        {
            var dir = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MacIsland");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.AppendAllText(
                System.IO.Path.Combine(dir, "crash.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {source}: {ex}\r\n\r\n");
        }
        catch { }
    }

    private void ReleaseSingleInstanceMutex()
    {
        if (_singleInstanceMutex is null) return;
        try { _singleInstanceMutex.ReleaseMutex(); } catch { }
        try { _singleInstanceMutex.Dispose(); } catch { }
        _singleInstanceMutex = null;
    }
}
