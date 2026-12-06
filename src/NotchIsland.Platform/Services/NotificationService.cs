using NotchIsland.Core.Models;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace NotchIsland.Platform.Services;

/// <summary>
/// Aggregates native Windows UserNotificationListener toasts (when permitted) alongside
/// internal NotchPixel notices (Screenshots, Startup, Focus Timer, AI Agents), grouped by app.
/// </summary>
public sealed class NotificationService : IDisposable
{
    private readonly List<NotificationEntry> _entries = [];
    private readonly object _gate = new();
    private UserNotificationListener? _listener;
    private System.Threading.Timer? _pollTimer;
    private bool _disposed;

    public bool NativeListenerConnected { get; private set; }
    public event Action? NotificationsChanged;
    public event Action<NotificationEntry>? NewNotificationArrived;

    public async Task InitializeAsync()
    {
        // Seed an initial welcome/startup notice so the user sees live grouping immediately
        PushInternalNotice(
            "Mac Island",
            "Mac Island is ready",
            "Hover the top notch or press Ctrl+Alt+Space to expand.",
            "#EAB308");

        try
        {
            _listener = UserNotificationListener.Current;
            var access = await _listener.RequestAccessAsync();
            if (access == UserNotificationListenerAccessStatus.Allowed)
            {
                NativeListenerConnected = true;
                _listener.NotificationChanged += OnNativeNotificationChanged;
                await SyncNativeNotificationsAsync();
                _pollTimer = new System.Threading.Timer(_ => _ = SyncNativeNotificationsAsync(), null, 5000, 8000);
            }
        }
        catch
        {
            // Unpackaged Win32 builds gracefully operate with internal + AI agent notices
            NativeListenerConnected = false;
        }
    }

    private void OnNativeNotificationChanged(UserNotificationListener sender, UserNotificationChangedEventArgs args)
    {
        _ = SyncNativeNotificationsAsync();
    }

    private async Task SyncNativeNotificationsAsync()
    {
        if (_listener is null || !NativeListenerConnected) return;
        try
        {
            var nativeList = await _listener.GetNotificationsAsync(NotificationKinds.Toast);
            bool changed = false;

            lock (_gate)
            {
                var existingIds = _entries.Where(e => e.NativeNotificationId.HasValue)
                    .Select(e => e.NativeNotificationId!.Value)
                    .ToHashSet();

                foreach (var n in nativeList)
                {
                    if (existingIds.Contains(n.Id)) continue;
                    var binding = n.Notification?.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric);
                    var texts = binding?.GetTextElements()?.Select(t => t.Text).Where(t => !string.IsNullOrWhiteSpace(t)).ToList() ?? [];
                    string title = texts.Count > 0 ? texts[0] : (n.AppInfo?.DisplayInfo?.DisplayName ?? "Notification");
                    string body = texts.Count > 1 ? string.Join(" ", texts.Skip(1)) : string.Empty;
                    string appName = n.AppInfo?.DisplayInfo?.DisplayName ?? "Windows";

                    var entry = new NotificationEntry
                    {
                        AppKey = appName.ToLowerInvariant(),
                        AppDisplayName = appName,
                        Title = title,
                        Body = body,
                        Timestamp = n.CreationTime,
                        AccentHex = PickAccentHex(appName),
                        NativeNotificationId = n.Id
                    };
                    _entries.Insert(0, entry);
                    changed = true;
                    NewNotificationArrived?.Invoke(entry);
                }
            }

            if (changed) NotificationsChanged?.Invoke();
        }
        catch { }
    }

    public void PushInternalNotice(string appName, string title, string body, string? accentHex = null)
    {
        var entry = new NotificationEntry
        {
            AppKey = appName.ToLowerInvariant(),
            AppDisplayName = appName,
            Title = title,
            Body = body,
            Timestamp = DateTimeOffset.Now,
            AccentHex = accentHex ?? PickAccentHex(appName)
        };

        lock (_gate)
        {
            _entries.Insert(0, entry);
            if (_entries.Count > 60)
                _entries.RemoveRange(60, _entries.Count - 60);
        }

        NotificationsChanged?.Invoke();
        NewNotificationArrived?.Invoke(entry);
    }

    public IReadOnlyList<NotificationGroup> GetGrouped()
    {
        lock (_gate)
        {
            return GroupEntries(_entries);
        }
    }

    public int TotalCount
    {
        get { lock (_gate) return _entries.Count; }
    }

    public void DismissGroup(string appKey)
    {
        List<uint> nativeIds = [];
        lock (_gate)
        {
            nativeIds.AddRange(_entries
                .Where(e => e.AppKey.Equals(appKey, StringComparison.OrdinalIgnoreCase) && e.NativeNotificationId.HasValue)
                .Select(e => e.NativeNotificationId!.Value));
            _entries.RemoveAll(e => e.AppKey.Equals(appKey, StringComparison.OrdinalIgnoreCase));
        }

        if (_listener is not null && NativeListenerConnected)
        {
            foreach (var id in nativeIds)
            {
                try { _listener.RemoveNotification(id); } catch { }
            }
        }
        NotificationsChanged?.Invoke();
    }

    public void ClearAll()
    {
        List<uint> nativeIds = [];
        lock (_gate)
        {
            nativeIds.AddRange(_entries.Where(e => e.NativeNotificationId.HasValue).Select(e => e.NativeNotificationId!.Value));
            _entries.Clear();
        }
        if (_listener is not null && NativeListenerConnected)
        {
            foreach (var id in nativeIds)
            {
                try { _listener.RemoveNotification(id); } catch { }
            }
        }
        NotificationsChanged?.Invoke();
    }

    public static IReadOnlyList<NotificationGroup> GroupEntries(IEnumerable<NotificationEntry> entries)
    {
        return entries
            .OrderByDescending(e => e.Timestamp)
            .GroupBy(e => e.AppKey, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var ordered = g.OrderByDescending(e => e.Timestamp).ToList();
                return new NotificationGroup
                {
                    AppKey = g.Key,
                    Latest = ordered[0],
                    Entries = ordered
                };
            })
            .OrderByDescending(g => g.Latest.Timestamp)
            .ToList();
    }

    private static string PickAccentHex(string appName)
    {
        string[] palette = ["#0A84FF", "#34D399", "#EAB308", "#A855F7", "#F43F5E", "#38BDF8"];
        int hash = Math.Abs(appName.GetHashCode(StringComparison.OrdinalIgnoreCase));
        return palette[hash % palette.Length];
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _pollTimer?.Dispose();
        if (_listener is not null)
        {
            try { _listener.NotificationChanged -= OnNativeNotificationChanged; } catch { }
        }
    }
}
