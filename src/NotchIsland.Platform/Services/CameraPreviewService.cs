using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;

namespace NotchIsland.Platform.Services;

/// <summary>
/// Captures live webcam frames using WinRT MediaCapture + MediaFrameReader for Calls -> "Check camera".
/// Gracefully reports status if no camera is present or permission is denied.
/// </summary>
public sealed class CameraPreviewService : IDisposable
{
    private MediaCapture? _capture;
    private MediaFrameReader? _reader;
    private bool _isRunning;
    private bool _disposed;

    public bool IsRunning => _isRunning;
    public string? LastError { get; private set; }
    public event Action<BitmapSource>? FrameAvailable;

    public async Task<bool> StartAsync()
    {
        if (_isRunning) return true;
        LastError = null;
        try
        {
            var groups = await MediaFrameSourceGroup.FindAllAsync();
            var group = groups.FirstOrDefault(g => g.SourceInfos.Any(si => si.SourceKind == MediaFrameSourceKind.Color));
            if (group is null)
            {
                LastError = "No camera detected on this PC.";
                return false;
            }

            _capture = new MediaCapture();
            await _capture.InitializeAsync(new MediaCaptureInitializationSettings
            {
                SourceGroup = group,
                StreamingCaptureMode = StreamingCaptureMode.Video,
                MemoryPreference = MediaCaptureMemoryPreference.Cpu,
                SharingMode = MediaCaptureSharingMode.SharedReadOnly
            });

            var colorInfo = group.SourceInfos.First(si => si.SourceKind == MediaFrameSourceKind.Color);
            var source = _capture.FrameSources[colorInfo.Id];
            _reader = await _capture.CreateFrameReaderAsync(source);
            _reader.FrameArrived += OnFrameArrived;

            var status = await _reader.StartAsync();
            if (status != MediaFrameReaderStartStatus.Success)
            {
                LastError = $"Camera busy or unavailable ({status}).";
                await StopAsync();
                return false;
            }

            _isRunning = true;
            return true;
        }
        catch (Exception ex)
        {
            LastError = $"Camera unavailable: {ex.Message}";
            await StopAsync();
            return false;
        }
    }

    private void OnFrameArrived(MediaFrameReader sender, MediaFrameArrivedEventArgs args)
    {
        try
        {
            using var frame = sender.TryAcquireLatestFrame();
            var sbmp = frame?.VideoMediaFrame?.SoftwareBitmap;
            if (sbmp is null) return;

            using var bgra = SoftwareBitmap.Convert(sbmp, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
            int w = bgra.PixelWidth;
            int h = bgra.PixelHeight;
            int stride = w * 4;
            var pixels = new byte[stride * h];
            var ibuf = Windows.Security.Cryptography.CryptographicBuffer.CreateFromByteArray(pixels);
            bgra.CopyToBuffer(ibuf);
            Windows.Security.Cryptography.CryptographicBuffer.CopyToByteArray(ibuf, out var outBytes);

            var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, outBytes, stride);
            bmp.Freeze();
            FrameAvailable?.Invoke(bmp);
        }
        catch { }
    }

    public async Task StopAsync()
    {
        _isRunning = false;
        if (_reader is not null)
        {
            try
            {
                _reader.FrameArrived -= OnFrameArrived;
                await _reader.StopAsync();
                _reader.Dispose();
            }
            catch { }
            _reader = null;
        }
        if (_capture is not null)
        {
            try { _capture.Dispose(); } catch { }
            _capture = null;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _ = StopAsync();
    }
}
