using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Media.Imaging;

namespace NotchIsland.Platform.Services;

/// <summary>
/// Provides full-screen Screenshot, Region Snip save/copy, and a zero-dependency
/// MJPEG-AVI screen recorder with real-time elapsed duration notifications.
/// </summary>
public sealed class ScreenCaptureService : IDisposable
{
    private CancellationTokenSource? _recordCts;
    private Task? _recordTask;
    private DateTime _recordStartUtc;

    public bool IsRecording => _recordCts is not null && !_recordCts.IsCancellationRequested;
    public string ElapsedText => IsRecording ? (DateTime.UtcNow - _recordStartUtc).ToString(@"mm\:ss") : "00:00";

    public event Action<bool, string?>? RecordingStateChanged;

    public string ResolveOutputFolder(string configured)
    {
        string folder = !string.IsNullOrWhiteSpace(configured)
            ? configured
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");
        Directory.CreateDirectory(folder);
        return folder;
    }

    public string CaptureFullScreen(string configuredFolder, bool copyToClipboard)
    {
        var bounds = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
        return CaptureRegion(bounds, configuredFolder, copyToClipboard);
    }

    public string CaptureRegion(Rectangle region, string configuredFolder, bool copyToClipboard)
    {
        if (region.Width < 2 || region.Height < 2)
            region = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);

        using var bmp = new Bitmap(region.Width, region.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.CopyFromScreen(region.Location, System.Drawing.Point.Empty, region.Size, CopyPixelOperation.SourceCopy);
        }

        string folder = ResolveOutputFolder(configuredFolder);
        string file = Path.Combine(folder, $"MacIsland_{DateTime.Now:yyyyMMdd_HHmmss}.png");
        bmp.Save(file, ImageFormat.Png);

        if (copyToClipboard)
        {
            try
            {
                using var ms = new MemoryStream();
                bmp.Save(ms, ImageFormat.Png);
                ms.Position = 0;
                var img = new BitmapImage();
                img.BeginInit();
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.StreamSource = ms;
                img.EndInit();
                img.Freeze();
                System.Windows.Application.Current?.Dispatcher.Invoke(() => System.Windows.Clipboard.SetImage(img));
            }
            catch { }
        }

        return file;
    }

    public void ToggleRecording(string configuredFolder, int fps = 15)
    {
        if (IsRecording)
        {
            StopRecording();
        }
        else
        {
            StartRecording(configuredFolder, fps);
        }
    }

    public void StartRecording(string configuredFolder, int fps = 15)
    {
        if (IsRecording) return;
        string folder = ResolveOutputFolder(configuredFolder);
        string outputPath = Path.Combine(folder, $"MacIsland_Rec_{DateTime.Now:yyyyMMdd_HHmmss}.avi");
        int targetFps = Math.Clamp(fps, 10, 30);

        _recordStartUtc = DateTime.UtcNow;
        _recordCts = new CancellationTokenSource();
        var ct = _recordCts.Token;

        RecordingStateChanged?.Invoke(true, outputPath);

        _recordTask = Task.Run(() => RecordLoop(outputPath, targetFps, ct), ct);
    }

    public void StopRecording()
    {
        if (_recordCts is null) return;
        try { _recordCts.Cancel(); } catch { }
        try { _recordTask?.Wait(2500); } catch { }
        _recordCts.Dispose();
        _recordCts = null;
        _recordTask = null;
        RecordingStateChanged?.Invoke(false, null);
    }

    private static void RecordLoop(string outputPath, int fps, CancellationToken ct)
    {
        var bounds = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
        int outW = Math.Min(bounds.Width, 1280);
        int outH = (int)Math.Round(bounds.Height * (outW / (double)bounds.Width));
        outH -= outH % 2;

        var jpegCodec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
        using var encParams = new EncoderParameters(1);
        encParams.Param[0] = new EncoderParameter(Encoder.Quality, 78L);

        using var writer = new SimpleMjpegAviWriter(outputPath, outW, outH, fps);
        using var fullBmp = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format24bppRgb);
        using var scaledBmp = new Bitmap(outW, outH, PixelFormat.Format24bppRgb);
        using var gFull = Graphics.FromImage(fullBmp);
        using var gScaled = Graphics.FromImage(scaledBmp);
        gScaled.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear;

        var frameInterval = TimeSpan.FromMilliseconds(1000.0 / fps);

        while (!ct.IsCancellationRequested)
        {
            var t0 = DateTime.UtcNow;
            try
            {
                gFull.CopyFromScreen(bounds.Location, System.Drawing.Point.Empty, bounds.Size);
                gScaled.DrawImage(fullBmp, 0, 0, outW, outH);
                using var ms = new MemoryStream();
                scaledBmp.Save(ms, jpegCodec, encParams);
                writer.WriteFrame(ms.ToArray());
            }
            catch { }

            var wait = frameInterval - (DateTime.UtcNow - t0);
            if (wait > TimeSpan.Zero)
            {
                try { Task.Delay(wait, ct).Wait(ct); } catch { break; }
            }
        }
    }

    public void Dispose() => StopRecording();

    /// <summary>
    /// Minimal RIFF Motion-JPEG AVI writer (playable in Windows Media Player, VLC, Chrome) with zero external codecs.
    /// </summary>
    private sealed class SimpleMjpegAviWriter : IDisposable
    {
        private readonly FileStream _fs;
        private readonly BinaryWriter _bw;
        private readonly int _width, _height, _fps;
        private readonly List<(uint Offset, uint Length)> _index = [];
        private long _moviListSizePos;
        private long _moviDataStart;
        private long _avihFramesPos;
        private long _strhFramesPos;

        public SimpleMjpegAviWriter(string path, int width, int height, int fps)
        {
            _width = width;
            _height = height;
            _fps = fps;
            _fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
            _bw = new BinaryWriter(_fs);
            WriteHeaders();
        }

        private void WriteFourCc(string cc) => _bw.Write(System.Text.Encoding.ASCII.GetBytes(cc));

        private void WriteHeaders()
        {
            WriteFourCc("RIFF");
            _bw.Write(0u); // patched on dispose
            WriteFourCc("AVI ");

            WriteFourCc("LIST");
            long hdrlSizePos = _fs.Position;
            _bw.Write(0u);
            long hdrlStart = _fs.Position;
            WriteFourCc("hdrl");

            // avih
            WriteFourCc("avih");
            _bw.Write(56u);
            _bw.Write((uint)(1_000_000 / _fps));
            _bw.Write(0u);
            _bw.Write(0u);
            _bw.Write(0x10u); // AVIF_HASINDEX
            _avihFramesPos = _fs.Position;
            _bw.Write(0u);
            _bw.Write(0u);
            _bw.Write(1u); // 1 stream
            _bw.Write(0u);
            _bw.Write((uint)_width);
            _bw.Write((uint)_height);
            _bw.Write(0u); _bw.Write(0u); _bw.Write(0u); _bw.Write(0u);

            // strl
            WriteFourCc("LIST");
            long strlSizePos = _fs.Position;
            _bw.Write(0u);
            long strlStart = _fs.Position;
            WriteFourCc("strl");

            // strh
            WriteFourCc("strh");
            _bw.Write(56u);
            WriteFourCc("vids");
            WriteFourCc("MJPG");
            _bw.Write(0u);
            _bw.Write((ushort)0); _bw.Write((ushort)0);
            _bw.Write(0u);
            _bw.Write(1u); // scale
            _bw.Write((uint)_fps); // rate
            _bw.Write(0u);
            _strhFramesPos = _fs.Position;
            _bw.Write(0u); // length
            _bw.Write(0u);
            _bw.Write(0u);
            _bw.Write(0u);
            _bw.Write((short)0); _bw.Write((short)0); _bw.Write((short)_width); _bw.Write((short)_height);

            // strf (BITMAPINFOHEADER)
            WriteFourCc("strf");
            _bw.Write(40u);
            _bw.Write(40u);
            _bw.Write(_width);
            _bw.Write(_height);
            _bw.Write((ushort)1);
            _bw.Write((ushort)24);
            WriteFourCc("MJPG");
            _bw.Write((uint)(_width * _height * 3));
            _bw.Write(0); _bw.Write(0); _bw.Write(0u); _bw.Write(0u);

            long endStrl = _fs.Position;
            _fs.Position = strlSizePos; _bw.Write((uint)(endStrl - strlStart));
            _fs.Position = hdrlSizePos; _bw.Write((uint)(endStrl - hdrlStart));
            _fs.Position = endStrl;

            // movi
            WriteFourCc("LIST");
            _moviListSizePos = _fs.Position;
            _bw.Write(0u);
            _moviDataStart = _fs.Position;
            WriteFourCc("movi");
        }

        public void WriteFrame(byte[] jpegBytes)
        {
            uint offsetFromMovi = (uint)(_fs.Position - _moviDataStart);
            WriteFourCc("00dc");
            _bw.Write((uint)jpegBytes.Length);
            _bw.Write(jpegBytes);
            if ((jpegBytes.Length & 1) == 1) _bw.Write((byte)0);
            _index.Add((offsetFromMovi, (uint)jpegBytes.Length));
        }

        public void Dispose()
        {
            try
            {
                long endMovi = _fs.Position;
                // Write idx1 chunk
                WriteFourCc("idx1");
                _bw.Write((uint)(_index.Count * 16));
                foreach (var (offset, len) in _index)
                {
                    WriteFourCc("00dc");
                    _bw.Write(0x10u); // AVIIF_KEYFRAME
                    _bw.Write(offset);
                    _bw.Write(len);
                }

                long fileEnd = _fs.Position;
                _fs.Position = 4; _bw.Write((uint)(fileEnd - 8));
                _fs.Position = _moviListSizePos; _bw.Write((uint)(endMovi - _moviDataStart));
                _fs.Position = _avihFramesPos; _bw.Write((uint)_index.Count);
                _fs.Position = _strhFramesPos; _bw.Write((uint)_index.Count);
            }
            catch { }
            finally
            {
                _bw.Dispose();
                _fs.Dispose();
            }
        }
    }
}
