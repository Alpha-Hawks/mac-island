using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NotchIsland.Core.Graphics;
using NotchIsland.Core.Models;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace NotchIsland.Platform.Services;

/// <summary>
/// Connects to Windows GlobalSystemMediaTransportControls (SMTC) for real-time album art,
/// track metadata, source app identification, scrubbing, and transport controls, paired with
/// a low-overhead WASAPI loopback peak/band analyzer for the Pixels & Bars visualizers.
/// </summary>
public sealed class MediaSessionService : IDisposable
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private WasapiLoopbackCapture? _loopback;
    private readonly object _bandGate = new();
    private readonly float[] _bands = [0.15f, 0.2f, 0.2f, 0.15f, 0.12f];
    private readonly float[] _smoothed = [0.15f, 0.2f, 0.2f, 0.15f, 0.12f];
    private bool _disposed;
    private double _syntheticPhase;
    private string _lastTrackKey = string.Empty;
    private TimeSpan? _pendingSeekTarget;
    private DateTimeOffset _pendingSeekSetUtc;
    private DateTimeOffset _pendingSeekExpiresUtc;
    private CancellationTokenSource? _thumbRetryCts;

    public MediaPlaybackState CurrentState { get; private set; } = new();
    public event Action<MediaPlaybackState>? StateChanged;

    public async Task InitializeAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _manager.CurrentSessionChanged += OnCurrentSessionChanged;
            _manager.SessionsChanged += OnSessionsChanged;
            AttachBestSession();
            await RefreshStateAsync();
        }
        catch
        {
            // SMTC unavailable in restricted sessions
        }

        StartLoopbackVisualizer();
    }

    public float[] SampleVisualizerBands(double dtSeconds)
    {
        var output = new float[5];
        if (!CurrentState.IsPlaying)
        {
            for (int i = 0; i < 5; i++)
            {
                _smoothed[i] = Math.Max(0.08f, _smoothed[i] * 0.85f);
                output[i] = _smoothed[i];
            }
            return output;
        }

        lock (_bandGate)
        {
            float energy = _bands[0] + _bands[1] + _bands[2] + _bands[3] + _bands[4];
            if (energy < 0.04f)
            {
                // Gentle musical pulse fallback when WASAPI loopback is silent (e.g. Bluetooth Hands-Free or paused buffer)
                _syntheticPhase += dtSeconds * 6.5;
                for (int i = 0; i < 5; i++)
                {
                    float target = 0.28f + 0.52f * MathF.Abs(MathF.Sin((float)_syntheticPhase + i * 0.95f));
                    _smoothed[i] += (target - _smoothed[i]) * 0.25f;
                    output[i] = Math.Clamp(_smoothed[i], 0.12f, 1.0f);
                }
            }
            else
            {
                for (int i = 0; i < 5; i++)
                {
                    float target = Math.Clamp(_bands[i], 0.1f, 1.0f);
                    float rate = target > _smoothed[i] ? 0.55f : 0.22f;
                    _smoothed[i] += (target - _smoothed[i]) * rate;
                    output[i] = _smoothed[i];
                }
            }
        }
        return output;
    }

    private void StartLoopbackVisualizer()
    {
        try
        {
            _loopback = new WasapiLoopbackCapture();
            _loopback.DataAvailable += OnLoopbackData;
            _loopback.StartRecording();
        }
        catch
        {
            _loopback = null;
        }
    }

    private void OnLoopbackData(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded < 16 || _loopback is null) return;
        int channels = Math.Max(1, _loopback.WaveFormat.Channels);
        int bytesPerSample = _loopback.WaveFormat.BitsPerSample / 8;
        if (bytesPerSample != 4) return; // WASAPI loopback is IEEE float32

        int frameStride = channels * 4;
        int frameCount = e.BytesRecorded / frameStride;
        if (frameCount < 20) return;

        // Fast 5-band zero-allocation energy split (time-domain sub-bands + slope weighting)
        int chunk = Math.Max(1, frameCount / 5);
        float[] local = new float[5];
        float prev = 0;

        for (int b = 0; b < 5; b++)
        {
            double sumSq = 0;
            double diffSq = 0;
            int start = b * chunk;
            int end = Math.Min(frameCount, start + chunk);
            for (int f = start; f < end; f++)
            {
                float sample = BitConverter.ToSingle(e.Buffer, f * frameStride);
                sumSq += sample * sample;
                float diff = sample - prev;
                diffSq += diff * diff;
                prev = sample;
            }
            int n = Math.Max(1, end - start);
            double rms = Math.Sqrt(sumSq / n);
            double hf = Math.Sqrt(diffSq / n);
            double mix = b switch
            {
                0 => rms * 3.8,
                1 => (rms * 3.2 + hf * 1.4),
                2 => (rms * 2.6 + hf * 2.4),
                3 => (rms * 2.1 + hf * 3.2),
                _ => (rms * 1.8 + hf * 3.8)
            };
            local[b] = (float)Math.Clamp(Math.Pow(mix, 0.72), 0.0, 1.0);
        }

        lock (_bandGate)
        {
            Array.Copy(local, _bands, 5);
        }
    }

    private void OnCurrentSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args)
    {
        AttachBestSession();
        _ = RefreshStateAsync();
    }

    private void OnSessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, SessionsChangedEventArgs args)
    {
        AttachBestSession();
        _ = RefreshStateAsync();
    }

    private void AttachBestSession()
    {
        if (_manager is null) return;
        var next = _manager.GetCurrentSession();
        if (next is null)
        {
            var sessions = _manager.GetSessions();
            next = sessions.FirstOrDefault(s =>
                s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                ?? sessions.FirstOrDefault();
        }

        if (ReferenceEquals(next, _session)) return;

        if (_session is not null)
        {
            _session.MediaPropertiesChanged -= OnSessionChanged;
            _session.PlaybackInfoChanged -= OnSessionChanged;
            _session.TimelinePropertiesChanged -= OnSessionChanged;
        }

        _session = next;
        if (_session is not null)
        {
            _session.MediaPropertiesChanged += OnSessionChanged;
            _session.PlaybackInfoChanged += OnSessionChanged;
            _session.TimelinePropertiesChanged += OnSessionChanged;
        }
    }

    private void OnSessionChanged(GlobalSystemMediaTransportControlsSession sender, object args)
    {
        _ = RefreshStateAsync();
    }

    public async Task RefreshStateAsync()
    {
        try
        {
            var session = _session;
            if (session is null)
            {
                CurrentState = new MediaPlaybackState { HasSession = false };
                StateChanged?.Invoke(CurrentState);
                return;
            }

            var props = await session.TryGetMediaPropertiesAsync();
            var playback = session.GetPlaybackInfo();
            var timeline = session.GetTimelineProperties();

            byte[]? artBytes = null;
            AlbumPalette palette = AlbumPalette.Default;

            if (props?.Thumbnail is not null)
            {
                artBytes = await ReadRandomAccessStreamAsync(props.Thumbnail);
                if (artBytes is { Length: > 32 })
                    palette = ExtractPaletteFromImageBytes(artBytes);
            }

            string appId = session.SourceAppUserModelId ?? string.Empty;
            string title = props?.Title ?? string.Empty;
            string artist = !string.IsNullOrWhiteSpace(props?.Artist) ? props.Artist : (props?.AlbumArtist ?? string.Empty);
            bool isPlaying = playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            bool canSeek = playback?.Controls?.IsPlaybackPositionEnabled ?? true;
            TimeSpan duration = timeline?.EndTime ?? TimeSpan.Zero;
            TimeSpan reportedPos = timeline?.Position ?? TimeSpan.Zero;
            DateTimeOffset reportedUpdated = timeline?.LastUpdatedTime ?? DateTimeOffset.UtcNow;

            // Pending-seek anti-snapback guard (covers Chrome/YouTube, Spotify, Windows Media Player)
            if (_pendingSeekTarget.HasValue)
            {
                var nowUtc = DateTimeOffset.UtcNow;
                var expectedNow = _pendingSeekTarget.Value + (isPlaying ? (nowUtc - _pendingSeekSetUtc) : TimeSpan.Zero);
                if (nowUtc < _pendingSeekExpiresUtc && Math.Abs((reportedPos - expectedNow).TotalSeconds) > 2.2)
                {
                    reportedPos = expectedNow > duration && duration > TimeSpan.Zero ? duration : expectedNow;
                    reportedUpdated = nowUtc;
                }
                else if (Math.Abs((reportedPos - expectedNow).TotalSeconds) <= 2.2 || nowUtc >= _pendingSeekExpiresUtc)
                {
                    _pendingSeekTarget = null;
                }
            }

            // Preserve existing real artwork briefly if Chrome/Edge sends a transient empty thumbnail mid-update for the same track
            string trackKey = $"{appId}|{title}|{artist}";
            bool sameTrack = trackKey == _lastTrackKey && !string.IsNullOrWhiteSpace(title);
            if (artBytes is null && sameTrack && CurrentState.ArtworkBytes is { Length: > 32 })
            {
                artBytes = CurrentState.ArtworkBytes;
                palette = CurrentState.Palette;
            }
            _lastTrackKey = trackKey;

            var state = new MediaPlaybackState
            {
                HasSession = !string.IsNullOrWhiteSpace(title),
                IsPlaying = isPlaying,
                Title = title,
                Artist = artist,
                AlbumTitle = props?.AlbumTitle ?? string.Empty,
                SourceAppId = appId,
                SourceAppName = ResolveFriendlyAppName(appId),
                Position = reportedPos,
                Duration = duration,
                LastUpdatedUtc = reportedUpdated,
                ArtworkBytes = artBytes,
                Palette = palette,
                CanSeek = canSeek
            };

            CurrentState = state;
            StateChanged?.Invoke(state);

            // Chrome/YouTube often populates the actual video/album thumbnail 400-1200ms after MediaPropertiesChanged!
            if (!sameTrack && state.HasSession && (appId.Contains("chrome", StringComparison.OrdinalIgnoreCase) || appId.Contains("edge", StringComparison.OrdinalIgnoreCase)))
            {
                ScheduleDelayedThumbnailRefresh(trackKey);
            }
        }
        catch
        {
            // Session may close mid-query
        }
    }

    private void ScheduleDelayedThumbnailRefresh(string expectedTrackKey)
    {
        try
        {
            _thumbRetryCts?.Cancel();
            _thumbRetryCts?.Dispose();
            var cts = new CancellationTokenSource();
            _thumbRetryCts = cts;
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(500, cts.Token);
                    if (_lastTrackKey == expectedTrackKey && !_disposed)
                        await RefreshStateAsync();
                    await Task.Delay(950, cts.Token);
                    if (_lastTrackKey == expectedTrackKey && !_disposed)
                        await RefreshStateAsync();
                }
                catch { }
            });
        }
        catch { }
    }

    public async Task TogglePlayPauseAsync()
    {
        try
        {
            if (_session is not null)
                await _session.TryTogglePlayPauseAsync();
        }
        catch { }
    }

    public async Task NextTrackAsync()
    {
        try
        {
            if (_session is not null)
                await _session.TrySkipNextAsync();
        }
        catch { }
    }

    public async Task PreviousTrackAsync()
    {
        try
        {
            if (_session is not null)
                await _session.TrySkipPreviousAsync();
        }
        catch { }
    }

    public async Task SeekAsync(double fraction)
    {
        try
        {
            if (_session is null || CurrentState.Duration <= TimeSpan.Zero || !CurrentState.CanSeek) return;
            var clamped = Math.Clamp(fraction, 0.0, 1.0);
            var targetPos = TimeSpan.FromTicks((long)(CurrentState.Duration.Ticks * clamped));
            await SeekToPositionAsync(targetPos);
        }
        catch { }
    }

    public async Task SeekByDeltaSecondsAsync(double deltaSeconds)
    {
        if (_session is null || CurrentState.Duration <= TimeSpan.Zero || !CurrentState.CanSeek) return;
        var cur = CurrentState.InterpolatedPosition(DateTimeOffset.UtcNow);
        var next = cur + TimeSpan.FromSeconds(deltaSeconds);
        if (next < TimeSpan.Zero) next = TimeSpan.Zero;
        if (next > CurrentState.Duration) next = CurrentState.Duration;
        await SeekToPositionAsync(next);
    }

    public async Task SeekToPositionAsync(TimeSpan targetPos)
    {
        try
        {
            if (_session is null || CurrentState.Duration <= TimeSpan.Zero || !CurrentState.CanSeek) return;
            if (targetPos < TimeSpan.Zero) targetPos = TimeSpan.Zero;
            if (targetPos > CurrentState.Duration) targetPos = CurrentState.Duration;

            var nowUtc = DateTimeOffset.UtcNow;
            _pendingSeekTarget = targetPos;
            _pendingSeekSetUtc = nowUtc;
            _pendingSeekExpiresUtc = nowUtc.AddSeconds(1.85);

            // Optimistically update CurrentState immediately so UI & scrubber never snap back
            CurrentState = new MediaPlaybackState
            {
                HasSession = CurrentState.HasSession,
                IsPlaying = CurrentState.IsPlaying,
                Title = CurrentState.Title,
                Artist = CurrentState.Artist,
                AlbumTitle = CurrentState.AlbumTitle,
                SourceAppId = CurrentState.SourceAppId,
                SourceAppName = CurrentState.SourceAppName,
                Position = targetPos,
                Duration = CurrentState.Duration,
                LastUpdatedUtc = nowUtc,
                ArtworkBytes = CurrentState.ArtworkBytes,
                Palette = CurrentState.Palette,
                CanSeek = CurrentState.CanSeek
            };
            StateChanged?.Invoke(CurrentState);

            await _session.TryChangePlaybackPositionAsync(targetPos.Ticks);
        }
        catch { }
    }

    private static async Task<byte[]?> ReadRandomAccessStreamAsync(IRandomAccessStreamReference streamRef)
    {
        try
        {
            using var stream = await streamRef.OpenReadAsync();
            if (stream.Size == 0 || stream.Size > 15_000_000) return null;
            var buffer = new byte[stream.Size];
            using var reader = new DataReader(stream.GetInputStreamAt(0));
            await reader.LoadAsync((uint)stream.Size);
            reader.ReadBytes(buffer);
            return buffer;
        }
        catch
        {
            return null;
        }
    }

    private static AlbumPalette ExtractPaletteFromImageBytes(byte[] bytes)
    {
        try
        {
            using var ms = new MemoryStream(bytes);
            using var bmp = new Bitmap(ms);
            using var scaled = new Bitmap(bmp, new Size(48, 48));
            var rect = new Rectangle(0, 0, scaled.Width, scaled.Height);
            var data = scaled.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int byteCount = Math.Abs(data.Stride) * scaled.Height;
                var pixels = new byte[byteCount];
                Marshal.Copy(data.Scan0, pixels, 0, byteCount);
                return ColorExtractor.ExtractFromBgra(pixels, scaled.Width * scaled.Height);
            }
            finally
            {
                scaled.UnlockBits(data);
            }
        }
        catch
        {
            return AlbumPalette.Default;
        }
    }

    private static string ResolveFriendlyAppName(string aumid)
    {
        if (string.IsNullOrWhiteSpace(aumid)) return "Media";
        string lower = aumid.ToLowerInvariant();
        if (lower.Contains("chrome")) return "Chrome";
        if (lower.Contains("msedge") || lower.Contains("edge")) return "Edge";
        if (lower.Contains("firefox")) return "Firefox";
        if (lower.Contains("brave")) return "Brave";
        if (lower.Contains("spotify")) return "Spotify";
        if (lower.Contains("applemusic")) return "Apple Music";
        if (lower.Contains("vlc")) return "VLC";
        if (lower.Contains("zunemusic") || lower.Contains("mediaplayer")) return "Media Player";
        int bang = aumid.IndexOf('!');
        return bang > 0 ? aumid[..bang] : aumid;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _thumbRetryCts?.Cancel(); _thumbRetryCts?.Dispose(); } catch { }
        try
        {
            if (_loopback is not null)
            {
                _loopback.DataAvailable -= OnLoopbackData;
                _loopback.StopRecording();
                _loopback.Dispose();
            }
        }
        catch { }

        if (_session is not null)
        {
            _session.MediaPropertiesChanged -= OnSessionChanged;
            _session.PlaybackInfoChanged -= OnSessionChanged;
            _session.TimelinePropertiesChanged -= OnSessionChanged;
        }
        if (_manager is not null)
        {
            _manager.CurrentSessionChanged -= OnCurrentSessionChanged;
            _manager.SessionsChanged -= OnSessionsChanged;
        }
    }
}
