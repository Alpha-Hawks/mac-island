using NotchIsland.Core.Models;

namespace NotchIsland.Core.Services;

public sealed class QueuedNotificationBanner
{
    public NotificationEntry Entry { get; init; } = new();
    public NotificationPriority Priority { get; init; } = NotificationPriority.Normal;
    public int GroupedCount { get; set; } = 1;
    public DateTimeOffset EnqueuedUtc { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresAtUtc { get; set; }
}

/// <summary>
/// Priority-ordered, non-overlapping notification banner queue for the island.
/// Prevents consecutive bursts from interrupting each other abruptly while letting
/// incoming Calls and Critical system alerts preempt standard application toasts.
/// </summary>
public sealed class NotificationQueue
{
    private readonly List<QueuedNotificationBanner> _pending = [];
    private readonly object _gate = new();

    public QueuedNotificationBanner? Active { get; private set; }
    public event Action<QueuedNotificationBanner?>? ActiveBannerChanged;

    public static NotificationPriority ClassifyPriority(NotificationEntry entry)
    {
        string combined = $"{entry.AppDisplayName} {entry.Title} {entry.Body}".ToLowerInvariant();
        if (combined.Contains("incoming call") || combined.Contains("calling") || combined.Contains("ringing"))
            return NotificationPriority.Call;
        if (combined.Contains("battery low") || combined.Contains("critical") || combined.Contains("security") || combined.Contains("error"))
            return NotificationPriority.Critical;
        return NotificationPriority.Normal;
    }

    public void Enqueue(NotificationEntry entry, double displaySeconds, bool groupSameApp)
    {
        var priority = ClassifyPriority(entry);
        var now = DateTimeOffset.UtcNow;
        var dur = TimeSpan.FromSeconds(Math.Clamp(displaySeconds, 1.5, 25.0));

        QueuedNotificationBanner? toEmit = null;
        lock (_gate)
        {
            // Group onto active banner if from the same app
            if (groupSameApp && Active is not null &&
                Active.Entry.AppKey.Equals(entry.AppKey, StringComparison.OrdinalIgnoreCase))
            {
                Active = new QueuedNotificationBanner
                {
                    Entry = entry,
                    Priority = (NotificationPriority)Math.Max((int)Active.Priority, (int)priority),
                    GroupedCount = Active.GroupedCount + 1,
                    EnqueuedUtc = now,
                    ExpiresAtUtc = now + dur
                };
                toEmit = Active;
            }
            else if (Active is null)
            {
                Active = new QueuedNotificationBanner
                {
                    Entry = entry,
                    Priority = priority,
                    GroupedCount = 1,
                    EnqueuedUtc = now,
                    ExpiresAtUtc = now + dur
                };
                toEmit = Active;
            }
            else if (priority > Active.Priority)
            {
                // Preempt lower priority notification, keeping the displaced one in queue
                _pending.Insert(0, Active);
                Active = new QueuedNotificationBanner
                {
                    Entry = entry,
                    Priority = priority,
                    GroupedCount = 1,
                    EnqueuedUtc = now,
                    ExpiresAtUtc = now + dur
                };
                toEmit = Active;
            }
            else
            {
                // Group inside pending queue if same app already queued
                var existing = groupSameApp
                    ? _pending.FirstOrDefault(p => p.Entry.AppKey.Equals(entry.AppKey, StringComparison.OrdinalIgnoreCase))
                    : null;
                if (existing is not null)
                {
                    existing.GroupedCount++;
                }
                else
                {
                    _pending.Add(new QueuedNotificationBanner
                    {
                        Entry = entry,
                        Priority = priority,
                        GroupedCount = 1,
                        EnqueuedUtc = now,
                        ExpiresAtUtc = now + dur
                    });
                    _pending.Sort((a, b) =>
                    {
                        int p = b.Priority.CompareTo(a.Priority);
                        return p != 0 ? p : a.EnqueuedUtc.CompareTo(b.EnqueuedUtc);
                    });
                }
            }
        }

        if (toEmit is not null)
            ActiveBannerChanged?.Invoke(toEmit);
    }

    public void Tick(DateTimeOffset nowUtc, double displaySeconds)
    {
        QueuedNotificationBanner? nextToEmit = null;
        bool changed = false;

        lock (_gate)
        {
            if (Active is null) return;
            if (nowUtc < Active.ExpiresAtUtc) return;

            if (_pending.Count > 0)
            {
                Active = _pending[0];
                _pending.RemoveAt(0);
                Active.ExpiresAtUtc = nowUtc + TimeSpan.FromSeconds(Math.Clamp(displaySeconds, 1.5, 25.0));
                nextToEmit = Active;
            }
            else
            {
                Active = null;
                nextToEmit = null;
            }
            changed = true;
        }

        if (changed)
            ActiveBannerChanged?.Invoke(nextToEmit);
    }

    public void DismissActive(double displaySeconds)
    {
        QueuedNotificationBanner? next = null;
        lock (_gate)
        {
            if (_pending.Count > 0)
            {
                Active = _pending[0];
                _pending.RemoveAt(0);
                Active.ExpiresAtUtc = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(Math.Clamp(displaySeconds, 1.5, 25.0));
                next = Active;
            }
            else
            {
                Active = null;
            }
        }
        ActiveBannerChanged?.Invoke(next);
    }

    public void Clear()
    {
        lock (_gate)
        {
            _pending.Clear();
            Active = null;
        }
        ActiveBannerChanged?.Invoke(null);
    }
}
