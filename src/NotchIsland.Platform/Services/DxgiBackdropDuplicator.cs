using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using NotchIsland.Platform.Interop;

namespace NotchIsland.Platform.Services;

/// <summary>
/// Captured inflated BGRA backdrop patch around the island, ready for instant zero-copy latch
/// onto the next WPF composition tick.
/// </summary>
public sealed class CapturedBackdropPatch
{
    public required byte[] BgraPixels { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required int PadLeft { get; init; }
    public required int PadTop { get; init; }
    public required int PadRight { get; init; }
    public required int PadBottom { get; init; }
    public required long CaptureTimestampTicks { get; init; }
    public required double CaptureCopyMs { get; init; }
    public required bool FromDxgi { get; init; }
}

/// <summary>
/// Event-driven DXGI Desktop Duplication backdrop capturer (pure native D3D11/DXGI 1.2 COM interop,
/// zero extra NuGet dependencies):
/// - Blocks on IDXGIOutputDuplication::AcquireNextFrame until DWM presents a frame (~0% static CPU!)
/// - Inspects GetFrameDirtyRects & GetFrameMoveRects and ONLY copies when dirty/move rects intersect
///   the island's INFLATED screen rectangle (island bounds + max refraction reach + blur radius)
/// - Recreates automatically on DXGI_ERROR_ACCESS_LOST (UAC, lock screen, mode change, monitor switch)
/// - Falls back gracefully to inflated GDI BitBlt if DXGI duplication is unavailable
/// - Relies on WDA_EXCLUDEFROMCAPTURE on the island HWND so there is zero self-capture feedback loop
/// </summary>
public sealed unsafe class DxgiBackdropDuplicator : IDisposable
{
    private const int S_OK = 0;
    private const int DXGI_ERROR_WAIT_TIMEOUT = unchecked((int)0x887A0027);
    private const int DXGI_ERROR_ACCESS_LOST = unchecked((int)0x887A0026);
    private const int DXGI_ERROR_INVALID_CALL = unchecked((int)0x887A0001);
    private const int DXGI_ERROR_NOT_FOUND = unchecked((int)0x887A0002);

    private const uint D3D_DRIVER_TYPE_HARDWARE = 1;
    private const uint D3D11_CREATE_DEVICE_BGRA_SUPPORT = 0x20;
    private const uint D3D11_SDK_VERSION = 7;
    private const uint D3D11_USAGE_STAGING = 3;
    private const uint D3D11_CPU_ACCESS_READ = 0x20000;
    private const uint D3D11_MAP_READ = 1;
    private const uint DXGI_FORMAT_B8G8R8A8_UNORM = 87;

    private static readonly Guid IID_IDXGIDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    private static readonly Guid IID_IDXGIOutput1 = new("00cddea8-939b-4b83-a340-a685226666cc");
    private static readonly Guid IID_ID3D11Texture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");

    [DllImport("d3d11.dll", ExactSpelling = true)]
    private static extern int D3D11CreateDevice(
        IntPtr pAdapter,
        uint driverType,
        IntPtr software,
        uint flags,
        uint* pFeatureLevels,
        uint featureLevels,
        uint sdkVersion,
        out IntPtr ppDevice,
        out uint pFeatureLevel,
        out IntPtr ppImmediateContext);

    [StructLayout(LayoutKind.Sequential)]
    private struct DXGI_OUTPUT_DESC
    {
        public fixed char DeviceName[32];
        public NativeMethods.RECT DesktopCoordinates;
        public int AttachedToDesktop;
        public int Rotation;
        public IntPtr Monitor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DXGI_OUTDUPL_POINTER_POSITION
    {
        public NativeMethods.POINT Position;
        public int Visible;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DXGI_OUTDUPL_FRAME_INFO
    {
        public long LastPresentTime;
        public long LastMouseUpdateTime;
        public uint AccumulatedFrames;
        public int RectsCoalesced;
        public int ProtectedContentMaskedOut;
        public DXGI_OUTDUPL_POINTER_POSITION PointerPosition;
        public uint TotalMetadataBufferSize;
        public uint PointerShapeBufferSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DXGI_OUTDUPL_MOVE_RECT
    {
        public NativeMethods.POINT SourcePoint;
        public NativeMethods.RECT DestinationRect;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11_TEXTURE2D_DESC
    {
        public uint Width;
        public uint Height;
        public uint MipLevels;
        public uint ArraySize;
        public uint Format;
        public uint SampleCount;
        public uint SampleQuality;
        public uint Usage;
        public uint BindFlags;
        public uint CPUAccessFlags;
        public uint MiscFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11_BOX
    {
        public uint Left;
        public uint Top;
        public uint Front;
        public uint Right;
        public uint Bottom;
        public uint Back;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11_MAPPED_SUBRESOURCE
    {
        public IntPtr pData;
        public uint RowPitch;
        public uint DepthPitch;
    }

    private readonly object _regionLock = new();
    private NativeMethods.RECT _coreRectPx;
    private int _marginPx = 28;
    private IntPtr _targetMonitor;
    private volatile bool _active;
    private volatile bool _regionDirty = true;
    private volatile bool _disposed;

    private Thread? _workerThread;
    private readonly AutoResetEvent _wakeSignal = new(false);

    // Lock-free single-slot latest frame latch (UI consumes on next CompositionTarget.Rendering tick)
    private CapturedBackdropPatch? _latestPatch;

    // Native D3D11 / DXGI objects owned strictly by _workerThread
    private IntPtr _d3dDevice;
    private IntPtr _d3dContext;
    private IntPtr _duplication;
    private IntPtr _stagingTex;
    private int _stagingW;
    private int _stagingH;
    private IntPtr _boundMonitor;
    private NativeMethods.RECT _monitorBounds;
    private bool _dxgiAvailable = true;
    private bool _hasCapturedInitialFrame;

    // Reusable metadata scratch buffers on worker thread
    private NativeMethods.RECT[] _dirtyRectBuf = new NativeMethods.RECT[64];
    private DXGI_OUTDUPL_MOVE_RECT[] _moveRectBuf = new DXGI_OUTDUPL_MOVE_RECT[32];

    // Last published frame cache for SIMD byte-equality deduplication:
    // DWM marks our own island rect dirty in GetFrameDirtyRects when IslandWindow repaints
    // (even with WDA_EXCLUDEFROMCAPTURE). Comparing captured pixels breaks that self-repaint loop 100%!
    private byte[]? _lastPublishedPixels;
    private int _lastPublishedW;
    private int _lastPublishedH;
    private int _lastPublishedPadL;
    private int _lastPublishedPadT;
    private long _lastPublishTicks;

    public event Action? FrameReady;

    public bool IsUsingDxgi => _dxgiAvailable && _duplication != IntPtr.Zero;
    public long TotalFramesCaptured { get; private set; }
    public long TotalStaticTimeouts { get; private set; }
    public double LastCaptureCopyMs { get; private set; }

    public void SetActive(bool active)
    {
        if (_disposed) return;
        _active = active;
        if (active)
        {
            _regionDirty = true;
            EnsureWorkerRunning();
            _wakeSignal.Set();
        }
        else
        {
            _lastPublishedPixels = null;
            _wakeSignal.Set();
        }
    }

    public void UpdateTargetRegion(int leftPx, int topPx, int rightPx, int bottomPx, int marginPx, IntPtr monitorHandle)
    {
        if (_disposed) return;
        bool changed = false;
        lock (_regionLock)
        {
            if (_coreRectPx.Left != leftPx || _coreRectPx.Top != topPx ||
                _coreRectPx.Right != rightPx || _coreRectPx.Bottom != bottomPx ||
                _marginPx != marginPx || _targetMonitor != monitorHandle)
            {
                _coreRectPx = new NativeMethods.RECT { Left = leftPx, Top = topPx, Right = rightPx, Bottom = bottomPx };
                _marginPx = Math.Clamp(marginPx, 8, 64);
                _targetMonitor = monitorHandle;
                _regionDirty = true;
                changed = true;
            }
        }
        if (changed && _active)
            _wakeSignal.Set();
    }

    public void RequestImmediateRefresh()
    {
        _regionDirty = true;
        if (_active) _wakeSignal.Set();
    }

    /// <summary>
    /// Atomically dequeues the latest captured backdrop patch (returns null if no new frame arrived since last call).
    /// </summary>
    public CapturedBackdropPatch? TakeLatestPatch() => Interlocked.Exchange(ref _latestPatch, null);

    private void EnsureWorkerRunning()
    {
        if (_workerThread is { IsAlive: true }) return;
        _workerThread = new Thread(WorkerLoop)
        {
            Name = "MacIsland-DXGI-GlassCapture",
            IsBackground = true,
            Priority = ThreadPriority.AboveNormal
        };
        _workerThread.Start();
    }

    private void WorkerLoop()
    {
        try
        {
            while (!_disposed)
            {
                if (!_active)
                {
                    ReleaseDxgiResources();
                    _wakeSignal.WaitOne(250);
                    continue;
                }

                NativeMethods.RECT core;
                int margin;
                IntPtr mon;
                lock (_regionLock)
                {
                    core = _coreRectPx;
                    margin = _marginPx;
                    mon = _targetMonitor;
                }

                if (core.Right - core.Left < 4 || core.Bottom - core.Top < 4)
                {
                    _wakeSignal.WaitOne(40);
                    continue;
                }

                // Reinitialize DXGI duplication if unbound or monitor changed
                if (_dxgiAvailable && (_duplication == IntPtr.Zero || (mon != IntPtr.Zero && mon != _boundMonitor)))
                {
                    ReleaseDxgiResources();
                    if (!InitializeDxgiForMonitor(mon))
                    {
                        _dxgiAvailable = false;
                    }
                }

                if (_dxgiAvailable && _duplication != IntPtr.Zero)
                {
                    RunDxgiIteration(core, margin);
                }
                else
                {
                    // Fallback: inflated GDI BitBlt (only if DXGI duplication is unavailable, e.g. RDP)
                    if (_regionDirty)
                    {
                        _regionDirty = false;
                        CaptureViaGdiFallback(core, margin, forcePublish: true);
                    }
                    else
                    {
                        // In fallback mode poll lightly at 50ms and suppress unchanged frames via pixel diff
                        if (!_wakeSignal.WaitOne(50) && _active)
                            CaptureViaGdiFallback(core, margin, forcePublish: false);
                    }
                }
            }
        }
        catch
        {
            // Never crash process from background capture worker
        }
        finally
        {
            ReleaseDxgiResources();
        }
    }

    private void RunDxgiIteration(NativeMethods.RECT coreScreen, int margin)
    {
        // Compute inflated monitor-local capture rectangle clamped to monitor bounds
        int monW = Math.Max(1, _monitorBounds.Right - _monitorBounds.Left);
        int monH = Math.Max(1, _monitorBounds.Bottom - _monitorBounds.Top);

        int coreL = Math.Clamp(coreScreen.Left - _monitorBounds.Left, 0, Math.Max(0, monW - 4));
        int coreT = Math.Clamp(coreScreen.Top - _monitorBounds.Top, 0, Math.Max(0, monH - 4));
        int coreR = Math.Clamp(coreScreen.Right - _monitorBounds.Left, coreL + 4, monW);
        int coreB = Math.Clamp(coreScreen.Bottom - _monitorBounds.Top, coreT + 4, monH);

        int infL = Math.Max(0, coreL - margin);
        int infT = Math.Max(0, coreT - margin);
        int infR = Math.Min(monW, coreR + margin);
        int infB = Math.Min(monH, coreB + margin);

        int padL = coreL - infL;
        int padT = coreT - infT;
        int padR = infR - coreR;
        int padB = infB - coreB;

        // If the island moved/resized since last frame, use short timeout (8ms) to grab fresh frame or fall back to GDI immediately
        bool forced = _regionDirty || !_hasCapturedInitialFrame;
        uint timeoutMs = forced ? 16u : 120u;

        DXGI_OUTDUPL_FRAME_INFO frameInfo;
        IntPtr desktopResource = IntPtr.Zero;

        int hr = AcquireNextFrame(_duplication, timeoutMs, &frameInfo, &desktopResource);

        if (hr == DXGI_ERROR_WAIT_TIMEOUT)
        {
            TotalStaticTimeouts++;
            if (forced)
            {
                // Desktop was completely static while the island itself moved/resized: grab current screen cleanly once!
                _regionDirty = false;
                _hasCapturedInitialFrame = true;
                CaptureViaGdiFallback(coreScreen, margin, forcePublish: true);
            }
            return;
        }

        if (hr == DXGI_ERROR_ACCESS_LOST || hr == DXGI_ERROR_INVALID_CALL)
        {
            ReleaseDxgiResources();
            Thread.Sleep(220);
            return;
        }

        if (hr != S_OK || desktopResource == IntPtr.Zero)
        {
            if (desktopResource != IntPtr.Zero) Marshal.Release(desktopResource);
            ReleaseDxgiResources();
            _dxgiAvailable = false;
            return;
        }

        long captureStartTicks = Stopwatch.GetTimestamp();
        IntPtr srcTex = IntPtr.Zero;
        try
        {
            bool shouldCopy = forced;
            if (!shouldCopy && frameInfo.LastPresentTime != 0)
            {
                shouldCopy = IntersectsDirtyOrMoveRects(infL, infT, infR, infB, frameInfo.TotalMetadataBufferSize);
            }
            // Note: Do NOT trigger copies on LastMouseUpdateTime alone — hardware cursor is not composited
            // into DXGI desktopResource, and triggering on cursor polls causes 125-1000Hz redundant captures
            // right when the user tries to hover or click the island!

            // Cap non-forced backdrop publishes to ~60Hz so fast desktop animations never flood WPF UI thread
            if (shouldCopy && !forced && _lastPublishTicks != 0)
            {
                double sinceLastMs = (captureStartTicks - _lastPublishTicks) * 1000.0 / Stopwatch.Frequency;
                if (sinceLastMs < 16.0)
                    shouldCopy = false;
            }

            if (shouldCopy)
            {
                int qiHr = Marshal.QueryInterface(desktopResource, in IID_ID3D11Texture2D, out srcTex);
                if (qiHr == S_OK && srcTex != IntPtr.Zero)
                {
                    int capW = infR - infL;
                    int capH = infB - infT;
                    if (EnsureStagingTexture(capW, capH))
                    {
                        var box = new D3D11_BOX
                        {
                            Left = (uint)infL,
                            Top = (uint)infT,
                            Front = 0,
                            Right = (uint)infR,
                            Bottom = (uint)infB,
                            Back = 1
                        };
                        CopySubresourceRegion(_d3dContext, _stagingTex, 0, 0, 0, 0, srcTex, 0, &box);

                        D3D11_MAPPED_SUBRESOURCE mapped;
                        if (Map(_d3dContext, _stagingTex, 0, D3D11_MAP_READ, 0, &mapped) == S_OK && mapped.pData != IntPtr.Zero)
                        {
                            try
                            {
                                int rowBytes = capW * 4;
                                var pixels = new byte[rowBytes * capH];
                                fixed (byte* dstBase = pixels)
                                {
                                    byte* srcBase = (byte*)mapped.pData;
                                    int srcPitch = (int)mapped.RowPitch;
                                    for (int y = 0; y < capH; y++)
                                    {
                                        Buffer.MemoryCopy(srcBase + y * srcPitch, dstBase + y * rowBytes, rowBytes, rowBytes);
                                    }
                                }

                                double copyMs = (Stopwatch.GetTimestamp() - captureStartTicks) * 1000.0 / Stopwatch.Frequency;
                                LastCaptureCopyMs = copyMs;
                                _regionDirty = false;
                                _hasCapturedInitialFrame = true;

                                // Break self-repaint feedback loop: if DWM only repainted our own WDA_EXCLUDEFROMCAPTURE
                                // island window, the underlying desktop pixels are byte-identical -> do NOT publish or repaint!
                                if (!forced && IsIdenticalToLastPublished(pixels, capW, capH, padL, padT))
                                {
                                    TotalStaticTimeouts++;
                                }
                                else
                                {
                                    TotalFramesCaptured++;
                                    RememberPublished(pixels, capW, capH, padL, padT, captureStartTicks);
                                    PublishPatch(new CapturedBackdropPatch
                                    {
                                        BgraPixels = pixels,
                                        Width = capW,
                                        Height = capH,
                                        PadLeft = padL,
                                        PadTop = padT,
                                        PadRight = padR,
                                        PadBottom = padB,
                                        CaptureTimestampTicks = captureStartTicks,
                                        CaptureCopyMs = copyMs,
                                        FromDxgi = true
                                    });
                                }
                            }
                            finally
                            {
                                Unmap(_d3dContext, _stagingTex, 0);
                            }
                        }
                    }
                }
            }
        }
        finally
        {
            if (srcTex != IntPtr.Zero) Marshal.Release(srcTex);
            Marshal.Release(desktopResource);
            ReleaseFrame(_duplication);
        }
    }

    private bool IntersectsDirtyOrMoveRects(int infL, int infT, int infR, int infB, uint metadataBytes)
    {
        if (metadataBytes == 0)
            return true; // Present happened with no metadata -> conservatively assume dirty

        // Check Move rects first
        uint moveBufBytes = (uint)(_moveRectBuf.Length * sizeof(DXGI_OUTDUPL_MOVE_RECT));
        uint moveReq = 0;
        fixed (DXGI_OUTDUPL_MOVE_RECT* pMove = _moveRectBuf)
        {
            int hrMove = GetFrameMoveRects(_duplication, moveBufBytes, pMove, &moveReq);
            if (hrMove == S_OK && moveReq > 0)
            {
                int count = (int)(moveReq / (uint)sizeof(DXGI_OUTDUPL_MOVE_RECT));
                for (int i = 0; i < count; i++)
                {
                    var d = pMove[i].DestinationRect;
                    if (RectsOverlap(infL, infT, infR, infB, d.Left, d.Top, d.Right, d.Bottom))
                        return true;
                }
            }
            else if (hrMove != S_OK && moveReq > moveBufBytes)
            {
                _moveRectBuf = new DXGI_OUTDUPL_MOVE_RECT[Math.Max(32, (int)(moveReq / (uint)sizeof(DXGI_OUTDUPL_MOVE_RECT)) + 8)];
                return true;
            }
        }

        // Check Dirty rects
        uint dirtyBufBytes = (uint)(_dirtyRectBuf.Length * sizeof(NativeMethods.RECT));
        uint dirtyReq = 0;
        fixed (NativeMethods.RECT* pDirty = _dirtyRectBuf)
        {
            int hrDirty = GetFrameDirtyRects(_duplication, dirtyBufBytes, pDirty, &dirtyReq);
            if (hrDirty == S_OK && dirtyReq > 0)
            {
                int count = (int)(dirtyReq / (uint)sizeof(NativeMethods.RECT));
                for (int i = 0; i < count; i++)
                {
                    var d = pDirty[i];
                    if (RectsOverlap(infL, infT, infR, infB, d.Left, d.Top, d.Right, d.Bottom))
                        return true;
                }
                return false;
            }
            if (hrDirty != S_OK && dirtyReq > dirtyBufBytes)
            {
                _dirtyRectBuf = new NativeMethods.RECT[Math.Max(64, (int)(dirtyReq / (uint)sizeof(NativeMethods.RECT)) + 16)];
                return true;
            }
        }

        // Metadata existed but zero rects intersected our inflated island rect -> skip completely!
        return false;
    }

    private static bool RectsOverlap(int l1, int t1, int r1, int b1, int l2, int t2, int r2, int b2) =>
        l1 < r2 && r1 > l2 && t1 < b2 && b1 > t2;

    private void CaptureViaGdiFallback(NativeMethods.RECT coreScreen, int margin, bool forcePublish)
    {
        try
        {
            long startTicks = Stopwatch.GetTimestamp();
            var vs = System.Windows.Forms.SystemInformation.VirtualScreen;

            int coreL = Math.Clamp(coreScreen.Left, vs.Left, vs.Right - 4);
            int coreT = Math.Clamp(coreScreen.Top, vs.Top, vs.Bottom - 4);
            int coreR = Math.Clamp(coreScreen.Right, coreL + 4, vs.Right);
            int coreB = Math.Clamp(coreScreen.Bottom, coreT + 4, vs.Bottom);

            int infL = Math.Max(vs.Left, coreL - margin);
            int infT = Math.Max(vs.Top, coreT - margin);
            int infR = Math.Min(vs.Right, coreR + margin);
            int infB = Math.Min(vs.Bottom, coreB + margin);

            int capW = infR - infL;
            int capH = infB - infT;
            if (capW < 4 || capH < 4) return;

            using var gdiBmp = new Bitmap(capW, capH, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(gdiBmp))
            {
                g.CopyFromScreen(infL, infT, 0, 0, new Size(capW, capH), CopyPixelOperation.SourceCopy);
            }

            var bmpData = gdiBmp.LockBits(new Rectangle(0, 0, capW, capH), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try
            {
                int rowBytes = capW * 4;
                var pixels = new byte[rowBytes * capH];
                fixed (byte* dstBase = pixels)
                {
                    byte* srcBase = (byte*)bmpData.Scan0;
                    for (int y = 0; y < capH; y++)
                        Buffer.MemoryCopy(srcBase + y * bmpData.Stride, dstBase + y * rowBytes, rowBytes, rowBytes);
                }

                int padL = coreL - infL;
                int padT = coreT - infT;
                if (!forcePublish && IsIdenticalToLastPublished(pixels, capW, capH, padL, padT))
                {
                    TotalStaticTimeouts++;
                    return;
                }

                double copyMs = (Stopwatch.GetTimestamp() - startTicks) * 1000.0 / Stopwatch.Frequency;
                LastCaptureCopyMs = copyMs;
                TotalFramesCaptured++;
                RememberPublished(pixels, capW, capH, padL, padT, startTicks);

                PublishPatch(new CapturedBackdropPatch
                {
                    BgraPixels = pixels,
                    Width = capW,
                    Height = capH,
                    PadLeft = padL,
                    PadTop = padT,
                    PadRight = infR - coreR,
                    PadBottom = infB - coreB,
                    CaptureTimestampTicks = startTicks,
                    CaptureCopyMs = copyMs,
                    FromDxgi = false
                });
            }
            finally
            {
                gdiBmp.UnlockBits(bmpData);
            }
        }
        catch
        {
            // Ignore transient desktop lock/UAC failures
        }
    }

    public static bool AreFramesIdentical(
        ReadOnlySpan<byte> previous,
        ReadOnlySpan<byte> current,
        int prevW, int prevH, int prevPadL, int prevPadT,
        int curW, int curH, int curPadL, int curPadT)
    {
        if (prevW != curW || prevH != curH || prevPadL != curPadL || prevPadT != curPadT)
            return false;
        if (previous.Length != current.Length || previous.Length == 0)
            return false;
        return previous.SequenceEqual(current);
    }

    private bool IsIdenticalToLastPublished(byte[] pixels, int w, int h, int padL, int padT) =>
        _lastPublishedPixels is not null &&
        AreFramesIdentical(_lastPublishedPixels, pixels, _lastPublishedW, _lastPublishedH, _lastPublishedPadL, _lastPublishedPadT, w, h, padL, padT);

    private void RememberPublished(byte[] pixels, int w, int h, int padL, int padT, long ticks)
    {
        _lastPublishedPixels = pixels;
        _lastPublishedW = w;
        _lastPublishedH = h;
        _lastPublishedPadL = padL;
        _lastPublishedPadT = padT;
        _lastPublishTicks = ticks;
    }

    private void PublishPatch(CapturedBackdropPatch patch)
    {
        Interlocked.Exchange(ref _latestPatch, patch);
        FrameReady?.Invoke();
    }

    private bool InitializeDxgiForMonitor(IntPtr desiredMonitor)
    {
        IntPtr dxgiDevice = IntPtr.Zero;
        IntPtr dxgiAdapter = IntPtr.Zero;
        IntPtr chosenOutput = IntPtr.Zero;
        IntPtr chosenOutput1 = IntPtr.Zero;
        try
        {
            uint* levels = stackalloc uint[2];
            levels[0] = 0xb100; // D3D_FEATURE_LEVEL_11_1
            levels[1] = 0xb000; // D3D_FEATURE_LEVEL_11_0

            int hr = D3D11CreateDevice(
                IntPtr.Zero,
                D3D_DRIVER_TYPE_HARDWARE,
                IntPtr.Zero,
                D3D11_CREATE_DEVICE_BGRA_SUPPORT,
                levels,
                2,
                D3D11_SDK_VERSION,
                out _d3dDevice,
                out _,
                out _d3dContext);
            if (hr != S_OK || _d3dDevice == IntPtr.Zero || _d3dContext == IntPtr.Zero)
                return false;

            hr = Marshal.QueryInterface(_d3dDevice, in IID_IDXGIDevice, out dxgiDevice);
            if (hr != S_OK || dxgiDevice == IntPtr.Zero) return false;

            hr = GetAdapter(dxgiDevice, &dxgiAdapter);
            if (hr != S_OK || dxgiAdapter == IntPtr.Zero) return false;

            IntPtr firstOutput = IntPtr.Zero;
            DXGI_OUTPUT_DESC firstDesc = default;
            DXGI_OUTPUT_DESC matchedDesc = default;

            for (uint i = 0; ; i++)
            {
                IntPtr output = IntPtr.Zero;
                int ehr = EnumOutputs(dxgiAdapter, i, &output);
                if (ehr == DXGI_ERROR_NOT_FOUND || output == IntPtr.Zero) break;
                if (ehr != S_OK) { Marshal.Release(output); break; }

                DXGI_OUTPUT_DESC desc;
                if (GetOutputDesc(output, &desc) == S_OK && desc.AttachedToDesktop != 0)
                {
                    if (firstOutput == IntPtr.Zero)
                    {
                        firstOutput = output;
                        firstDesc = desc;
                    }
                    if (desiredMonitor != IntPtr.Zero && desc.Monitor == desiredMonitor)
                    {
                        chosenOutput = output;
                        matchedDesc = desc;
                        if (firstOutput != output) Marshal.Release(firstOutput);
                        firstOutput = IntPtr.Zero;
                        break;
                    }
                    if (output != firstOutput) Marshal.Release(output);
                }
                else
                {
                    Marshal.Release(output);
                }
            }

            if (chosenOutput == IntPtr.Zero && firstOutput != IntPtr.Zero)
            {
                chosenOutput = firstOutput;
                matchedDesc = firstDesc;
                firstOutput = IntPtr.Zero;
            }
            if (firstOutput != IntPtr.Zero) Marshal.Release(firstOutput);
            if (chosenOutput == IntPtr.Zero) return false;

            hr = Marshal.QueryInterface(chosenOutput, in IID_IDXGIOutput1, out chosenOutput1);
            if (hr != S_OK || chosenOutput1 == IntPtr.Zero) return false;

            hr = DuplicateOutput(chosenOutput1, _d3dDevice, out _duplication);
            if (hr != S_OK || _duplication == IntPtr.Zero) return false;

            _boundMonitor = matchedDesc.Monitor;
            _monitorBounds = matchedDesc.DesktopCoordinates;
            _hasCapturedInitialFrame = false;
            return true;
        }
        catch
        {
            ReleaseDxgiResources();
            return false;
        }
        finally
        {
            if (chosenOutput1 != IntPtr.Zero) Marshal.Release(chosenOutput1);
            if (chosenOutput != IntPtr.Zero) Marshal.Release(chosenOutput);
            if (dxgiAdapter != IntPtr.Zero) Marshal.Release(dxgiAdapter);
            if (dxgiDevice != IntPtr.Zero) Marshal.Release(dxgiDevice);
        }
    }

    private bool EnsureStagingTexture(int w, int h)
    {
        if (_stagingTex != IntPtr.Zero && _stagingW == w && _stagingH == h)
            return true;

        if (_stagingTex != IntPtr.Zero)
        {
            Marshal.Release(_stagingTex);
            _stagingTex = IntPtr.Zero;
        }

        var desc = new D3D11_TEXTURE2D_DESC
        {
            Width = (uint)w,
            Height = (uint)h,
            MipLevels = 1,
            ArraySize = 1,
            Format = DXGI_FORMAT_B8G8R8A8_UNORM,
            SampleCount = 1,
            SampleQuality = 0,
            Usage = D3D11_USAGE_STAGING,
            BindFlags = 0,
            CPUAccessFlags = D3D11_CPU_ACCESS_READ,
            MiscFlags = 0
        };

        int hr = CreateTexture2D(_d3dDevice, &desc, IntPtr.Zero, out _stagingTex);
        if (hr != S_OK || _stagingTex == IntPtr.Zero) return false;

        _stagingW = w;
        _stagingH = h;
        return true;
    }

    private void ReleaseDxgiResources()
    {
        if (_stagingTex != IntPtr.Zero) { Marshal.Release(_stagingTex); _stagingTex = IntPtr.Zero; }
        if (_duplication != IntPtr.Zero) { Marshal.Release(_duplication); _duplication = IntPtr.Zero; }
        if (_d3dContext != IntPtr.Zero) { Marshal.Release(_d3dContext); _d3dContext = IntPtr.Zero; }
        if (_d3dDevice != IntPtr.Zero) { Marshal.Release(_d3dDevice); _d3dDevice = IntPtr.Zero; }
        _stagingW = 0;
        _stagingH = 0;
        _boundMonitor = IntPtr.Zero;
    }

    // ---- Native COM VTable Invokers (ABI-frozen Direct3D 11 / DXGI 1.2 slots) ----

    private static int CreateTexture2D(IntPtr device, D3D11_TEXTURE2D_DESC* desc, IntPtr initialData, out IntPtr tex)
    {
        IntPtr fn = (*(IntPtr**)device)[5];
        IntPtr local = IntPtr.Zero;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, D3D11_TEXTURE2D_DESC*, IntPtr, IntPtr*, int>)fn)(device, desc, initialData, &local);
        tex = local;
        return hr;
    }

    private static int Map(IntPtr ctx, IntPtr resource, uint subresource, uint mapType, uint mapFlags, D3D11_MAPPED_SUBRESOURCE* mapped)
    {
        IntPtr fn = (*(IntPtr**)ctx)[14];
        return ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, uint, D3D11_MAPPED_SUBRESOURCE*, int>)fn)(ctx, resource, subresource, mapType, mapFlags, mapped);
    }

    private static void Unmap(IntPtr ctx, IntPtr resource, uint subresource)
    {
        IntPtr fn = (*(IntPtr**)ctx)[15];
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, void>)fn)(ctx, resource, subresource);
    }

    private static void CopySubresourceRegion(IntPtr ctx, IntPtr dst, uint dstSub, uint dstX, uint dstY, uint dstZ, IntPtr src, uint srcSub, D3D11_BOX* srcBox)
    {
        IntPtr fn = (*(IntPtr**)ctx)[46];
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, uint, uint, IntPtr, uint, D3D11_BOX*, void>)fn)(ctx, dst, dstSub, dstX, dstY, dstZ, src, srcSub, srcBox);
    }

    private static int GetAdapter(IntPtr dxgiDevice, IntPtr* adapter)
    {
        IntPtr fn = (*(IntPtr**)dxgiDevice)[7];
        return ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)fn)(dxgiDevice, adapter);
    }

    private static int EnumOutputs(IntPtr adapter, uint index, IntPtr* output)
    {
        IntPtr fn = (*(IntPtr**)adapter)[7];
        return ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)fn)(adapter, index, output);
    }

    private static int GetOutputDesc(IntPtr output, DXGI_OUTPUT_DESC* desc)
    {
        IntPtr fn = (*(IntPtr**)output)[7];
        return ((delegate* unmanaged[Stdcall]<IntPtr, DXGI_OUTPUT_DESC*, int>)fn)(output, desc);
    }

    private static int DuplicateOutput(IntPtr output1, IntPtr device, out IntPtr dupl)
    {
        IntPtr fn = (*(IntPtr**)output1)[22];
        IntPtr local = IntPtr.Zero;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)fn)(output1, device, &local);
        dupl = local;
        return hr;
    }

    private static int AcquireNextFrame(IntPtr dupl, uint timeoutMs, DXGI_OUTDUPL_FRAME_INFO* info, IntPtr* resource)
    {
        IntPtr fn = (*(IntPtr**)dupl)[8];
        return ((delegate* unmanaged[Stdcall]<IntPtr, uint, DXGI_OUTDUPL_FRAME_INFO*, IntPtr*, int>)fn)(dupl, timeoutMs, info, resource);
    }

    private static int GetFrameDirtyRects(IntPtr dupl, uint bufSize, NativeMethods.RECT* rects, uint* reqSize)
    {
        IntPtr fn = (*(IntPtr**)dupl)[9];
        return ((delegate* unmanaged[Stdcall]<IntPtr, uint, NativeMethods.RECT*, uint*, int>)fn)(dupl, bufSize, rects, reqSize);
    }

    private static int GetFrameMoveRects(IntPtr dupl, uint bufSize, DXGI_OUTDUPL_MOVE_RECT* rects, uint* reqSize)
    {
        IntPtr fn = (*(IntPtr**)dupl)[10];
        return ((delegate* unmanaged[Stdcall]<IntPtr, uint, DXGI_OUTDUPL_MOVE_RECT*, uint*, int>)fn)(dupl, bufSize, rects, reqSize);
    }

    private static int ReleaseFrame(IntPtr dupl)
    {
        IntPtr fn = (*(IntPtr**)dupl)[14];
        return ((delegate* unmanaged[Stdcall]<IntPtr, int>)fn)(dupl);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _active = false;
        _wakeSignal.Set();
        try { _workerThread?.Join(500); } catch { }
        _wakeSignal.Dispose();
    }
}
