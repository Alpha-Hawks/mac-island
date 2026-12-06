namespace NotchIsland.Core.Models;

public readonly record struct RgbColor(byte R, byte G, byte B)
{
    public string ToHex() => $"#{R:X2}{G:X2}{B:X2}";

    public static RgbColor FromHex(string hex, RgbColor fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        hex = hex.Trim().TrimStart('#');
        if (hex.Length == 6 &&
            byte.TryParse(hex[..2], System.Globalization.NumberStyles.HexNumber, null, out var r) &&
            byte.TryParse(hex[2..4], System.Globalization.NumberStyles.HexNumber, null, out var g) &&
            byte.TryParse(hex[4..6], System.Globalization.NumberStyles.HexNumber, null, out var b))
        {
            return new RgbColor(r, g, b);
        }
        return fallback;
    }
}

public sealed record AlbumPalette(
    RgbColor PrimaryGlow,
    RgbColor SecondaryGlow,
    RgbColor AccentVisualizer,
    RgbColor ScrubberTint)
{
    /// <summary>
    /// Neutral dark obsidian fallback when no artwork is present or artwork is purely monochrome.
    /// </summary>
    public static readonly AlbumPalette NeutralObsidian = new(
        new RgbColor(22, 24, 30),
        new RgbColor(14, 16, 22),
        new RgbColor(232, 234, 242),
        new RgbColor(224, 226, 235));

    public static readonly AlbumPalette Default = NeutralObsidian;

    public static readonly AlbumPalette PreviewNeonHarbor = new(
        new RgbColor(204, 34, 92),
        new RgbColor(124, 58, 178),
        new RgbColor(244, 114, 156),
        new RgbColor(245, 130, 174));

    public static RgbColor LerpRgb(RgbColor a, RgbColor b, double t)
    {
        t = Math.Clamp(t, 0.0, 1.0);
        return new RgbColor(
            (byte)Math.Clamp(Math.Round(a.R + (b.R - a.R) * t), 0, 255),
            (byte)Math.Clamp(Math.Round(a.G + (b.G - a.G) * t), 0, 255),
            (byte)Math.Clamp(Math.Round(a.B + (b.B - a.B) * t), 0, 255));
    }

    public static AlbumPalette Lerp(AlbumPalette from, AlbumPalette to, double t) => new(
        LerpRgb(from.PrimaryGlow, to.PrimaryGlow, t),
        LerpRgb(from.SecondaryGlow, to.SecondaryGlow, t),
        LerpRgb(from.AccentVisualizer, to.AccentVisualizer, t),
        LerpRgb(from.ScrubberTint, to.ScrubberTint, t));
}

public sealed class MediaPlaybackState
{
    public bool HasSession { get; init; }
    public bool IsPlaying { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Artist { get; init; } = string.Empty;
    public string AlbumTitle { get; init; } = string.Empty;
    public string SourceAppId { get; init; } = string.Empty;
    public string SourceAppName { get; init; } = string.Empty;
    public TimeSpan Position { get; init; }
    public TimeSpan Duration { get; init; }
    public DateTimeOffset LastUpdatedUtc { get; init; } = DateTimeOffset.UtcNow;
    public byte[]? ArtworkBytes { get; init; }
    public AlbumPalette Palette { get; init; } = AlbumPalette.Default;
    public bool CanSeek { get; init; } = true;

    public TimeSpan InterpolatedPosition(DateTimeOffset nowUtc)
    {
        if (!IsPlaying || Duration <= TimeSpan.Zero)
            return Position;
        var elapsed = nowUtc - LastUpdatedUtc;
        if (elapsed < TimeSpan.Zero) return Position;
        var p = Position + elapsed;
        return p > Duration ? Duration : p;
    }

    public double ProgressFraction(DateTimeOffset nowUtc)
    {
        if (Duration <= TimeSpan.Zero) return 0;
        return Math.Clamp(InterpolatedPosition(nowUtc).TotalSeconds / Duration.TotalSeconds, 0, 1);
    }
}

public sealed class NotificationEntry
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string AppKey { get; init; } = "System";
    public string AppDisplayName { get; init; } = "System";
    public string Title { get; init; } = string.Empty;
    public string Body { get; init; } = string.Empty;
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.Now;
    public string AccentHex { get; init; } = "#EAB308";
    public byte[]? IconPng { get; init; }
    public uint? NativeNotificationId { get; init; }
}

public sealed class NotificationGroup
{
    public string AppKey { get; init; } = string.Empty;
    public NotificationEntry Latest { get; init; } = new();
    public List<NotificationEntry> Entries { get; init; } = [];
    public int AdditionalCount => Math.Max(0, Entries.Count - 1);

    public static string FormatRelativeTime(DateTimeOffset ts, DateTimeOffset now)
    {
        var diff = now - ts;
        if (diff.TotalSeconds < 60) return "now";
        if (diff.TotalMinutes < 60) return $"{(int)diff.TotalMinutes}m";
        if (diff.TotalHours < 24) return $"{(int)diff.TotalHours}h";
        return $"{(int)diff.TotalDays}d";
    }
}

public enum ClipboardItemKind
{
    Image,
    File,
    Snippet
}

public sealed class ClipboardItem
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public ClipboardItemKind Kind { get; init; }
    public DateTimeOffset CapturedAt { get; init; } = DateTimeOffset.Now;
    public string? TextContent { get; init; }
    public List<string> FilePaths { get; init; } = [];
    public string? ImageCachePath { get; init; }
    public int ImageWidth { get; init; }
    public int ImageHeight { get; init; }
    public string ContentHash { get; init; } = string.Empty;
    public bool Pinned { get; set; }

    public string FooterLabel => Kind switch
    {
        ClipboardItemKind.Image => $"{ImageWidth} × {ImageHeight}",
        ClipboardItemKind.File => FilePaths.Count == 1
            ? Path.GetFileName(FilePaths[0])
            : $"{FilePaths.Count} files",
        _ => $"{TextContent?.Length ?? 0} chars"
    };
}

public sealed class ShelfFileItem
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string FullPath { get; init; } = string.Empty;
    public string FileName => Path.GetFileName(FullPath);
    public long SizeBytes { get; init; }
    public DateTimeOffset AddedAt { get; init; } = DateTimeOffset.Now;

    public string FormattedSize => FormatBytes(SizeBytes);

    public static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB"];
        double val = bytes;
        int idx = 0;
        while (val >= 1024 && idx < units.Length - 1)
        {
            val /= 1024;
            idx++;
        }
        return idx == 0 ? $"{bytes} B" : $"{val:0.#} {units[idx]}";
    }
}

public sealed class SystemMetricsSnapshot
{
    public double CpuPercent { get; init; }
    public double GpuPercent { get; init; }
    public double? GpuTempCelsius { get; init; }
    public double RamPercent { get; init; }
    public double DownloadKBps { get; init; }
    public double UploadKBps { get; init; }
    public IReadOnlyList<float> CpuHistory { get; init; } = [];
    public IReadOnlyList<float> GpuHistory { get; init; } = [];
    public IReadOnlyList<float> RamHistory { get; init; } = [];

    public static string FormatRate(double kbps) =>
        kbps >= 1024 ? $"{kbps / 1024.0:0.0} MB/s" : $"{Math.Max(0, kbps):0} KB/s";
}

public sealed class WeatherSnapshot
{
    public double TemperatureCelsius { get; init; } = 22;
    public double HighCelsius { get; init; } = 27;
    public double LowCelsius { get; init; } = 17;
    public string Condition { get; init; } = "Clear";
    public string LocationName { get; init; } = "Local";
    public bool IsNight { get; init; } = true;
    public int WeatherCode { get; init; } = 0;
    public DateTimeOffset UpdatedAt { get; init; } = DateTimeOffset.Now;

    public double DisplayTemp(bool f) => f ? TemperatureCelsius * 9 / 5 + 32 : TemperatureCelsius;
    public double DisplayHigh(bool f) => f ? HighCelsius * 9 / 5 + 32 : HighCelsius;
    public double DisplayLow(bool f) => f ? LowCelsius * 9 / 5 + 32 : LowCelsius;
}

public sealed class AudioEndpointInfo
{
    public string Id { get; init; } = string.Empty;
    public string FriendlyName { get; init; } = string.Empty;
    public bool IsDefault { get; init; }
    public bool IsInput { get; init; }
}

public sealed class SystemControlState
{
    public int BrightnessPercent { get; init; } = 100;
    public bool BrightnessSupported { get; init; } = true;
    public int VolumePercent { get; init; } = 50;
    public bool IsMuted { get; init; }
    public bool WifiEnabled { get; init; } = true;
    public bool WifiAvailable { get; init; } = true;
    public bool BluetoothEnabled { get; init; } = true;
    public bool BluetoothAvailable { get; init; } = true;
    public bool NightLightEnabled { get; init; }
    public bool FocusAssistEnabled { get; init; }
    public int BatteryPercent { get; init; } = 100;
    public bool IsPluggedIn { get; init; } = true;
    public bool HasBattery { get; init; } = true;
    public PowerPlanMode PowerMode { get; init; } = PowerPlanMode.Balanced;
}

public sealed class TransientNotice
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Title { get; init; } = string.Empty;
    public string Subtitle { get; init; } = string.Empty;
    public string AccentHex { get; init; } = "#FFFFFF";
    public DateTimeOffset ExpiresAtUtc { get; init; }
}

public sealed class AiAgentActivity
{
    public string AgentName { get; init; } = string.Empty;
    public string Status { get; init; } = "idle"; // running | finished | error
    public string Message { get; init; } = string.Empty;
    public DateTimeOffset UpdatedAt { get; init; } = DateTimeOffset.Now;
}
