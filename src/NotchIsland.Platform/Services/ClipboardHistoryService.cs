using System.Collections.Specialized;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using NotchIsland.Core.Models;
using NotchIsland.Platform.Interop;

namespace NotchIsland.Platform.Services;

/// <summary>
/// Native Win32 AddClipboardFormatListener history service capturing Images (with dimensions),
/// File drop lists, and Text Snippets, deduplicated and capped to MaxClipboardItems.
/// </summary>
public sealed class ClipboardHistoryService : IDisposable
{
    private readonly List<ClipboardItem> _items = [];
    private readonly object _gate = new();
    private readonly string _cacheDir;
    private HwndSource? _hwndSource;
    private bool _suppressNext;
    private bool _disposed;

    public int MaxItems { get; set; } = 60;
    public event Action? HistoryChanged;

    public ClipboardHistoryService()
    {
        _cacheDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MacIsland",
            "ClipboardCache");
        Directory.CreateDirectory(_cacheDir);
    }

    public void AttachToWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        _hwndSource = HwndSource.FromHwnd(hwnd);
        _hwndSource?.AddHook(WndProc);
        NativeMethods.AddClipboardFormatListener(hwnd);
        // Capture current clipboard item immediately on startup
        CaptureCurrentClipboard();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_CLIPBOARDUPDATE)
        {
            if (_suppressNext)
            {
                _suppressNext = false;
                return IntPtr.Zero;
            }
            CaptureCurrentClipboard();
        }
        return IntPtr.Zero;
    }

    public void CaptureCurrentClipboard()
    {
        try
        {
            ClipboardItem? item = null;

            if (System.Windows.Clipboard.ContainsImage())
            {
                var img = System.Windows.Clipboard.GetImage();
                if (img is not null)
                {
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(img));
                    using var ms = new MemoryStream();
                    encoder.Save(ms);
                    var bytes = ms.ToArray();
                    string hash = Convert.ToHexString(SHA256.HashData(bytes));
                    string path = Path.Combine(_cacheDir, $"{hash[..16]}.png");
                    if (!File.Exists(path)) File.WriteAllBytes(path, bytes);

                    item = new ClipboardItem
                    {
                        Kind = ClipboardItemKind.Image,
                        ImageCachePath = path,
                        ImageWidth = img.PixelWidth,
                        ImageHeight = img.PixelHeight,
                        ContentHash = "IMG:" + hash,
                        CapturedAt = DateTimeOffset.Now
                    };
                }
            }
            else if (System.Windows.Clipboard.ContainsFileDropList())
            {
                var drop = System.Windows.Clipboard.GetFileDropList();
                var files = drop.Cast<string>().Where(File.Exists).ToList();
                if (files.Count > 0)
                {
                    string hash = "FILE:" + string.Join("|", files);
                    item = new ClipboardItem
                    {
                        Kind = ClipboardItemKind.File,
                        FilePaths = files,
                        ContentHash = hash,
                        CapturedAt = DateTimeOffset.Now
                    };
                }
            }
            else if (System.Windows.Clipboard.ContainsText())
            {
                var text = System.Windows.Clipboard.GetText();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    string hash = "TXT:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
                    item = new ClipboardItem
                    {
                        Kind = ClipboardItemKind.Snippet,
                        TextContent = text.Length > 4000 ? text[..4000] : text,
                        ContentHash = hash,
                        CapturedAt = DateTimeOffset.Now
                    };
                }
            }

            if (item is not null) AddItem(item);
        }
        catch
        {
            // Clipboard temporarily locked by another process
        }
    }

    public void AddItem(ClipboardItem item)
    {
        lock (_gate)
        {
            _items.RemoveAll(existing => existing.ContentHash == item.ContentHash && !existing.Pinned);
            _items.Insert(0, item);
            while (_items.Count > MaxItems)
            {
                int removeIdx = _items.FindLastIndex(i => !i.Pinned);
                if (removeIdx < 0) break;
                _items.RemoveAt(removeIdx);
            }
        }
        HistoryChanged?.Invoke();
    }

    public IReadOnlyList<ClipboardItem> GetItems(ClipboardItemKind? filter = null)
    {
        lock (_gate)
        {
            return FilterItems(_items, filter);
        }
    }

    public static IReadOnlyList<ClipboardItem> FilterItems(IEnumerable<ClipboardItem> items, ClipboardItemKind? filter) =>
        (filter is null ? items : items.Where(i => i.Kind == filter.Value))
            .OrderByDescending(i => i.Pinned)
            .ThenByDescending(i => i.CapturedAt)
            .ToList();

    public void RestoreToClipboard(ClipboardItem item)
    {
        try
        {
            _suppressNext = true;
            switch (item.Kind)
            {
                case ClipboardItemKind.Snippet when !string.IsNullOrEmpty(item.TextContent):
                    System.Windows.Clipboard.SetText(item.TextContent);
                    break;
                case ClipboardItemKind.Image when !string.IsNullOrEmpty(item.ImageCachePath) && File.Exists(item.ImageCachePath):
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.UriSource = new Uri(item.ImageCachePath);
                    bmp.EndInit();
                    bmp.Freeze();
                    System.Windows.Clipboard.SetImage(bmp);
                    break;
                case ClipboardItemKind.File when item.FilePaths.Count > 0:
                    var col = new StringCollection();
                    col.AddRange(item.FilePaths.ToArray());
                    System.Windows.Clipboard.SetFileDropList(col);
                    break;
            }
        }
        catch
        {
            _suppressNext = false;
        }
    }

    public void DeleteItem(string id)
    {
        lock (_gate) _items.RemoveAll(i => i.Id == id);
        HistoryChanged?.Invoke();
    }

    public void ClearAll()
    {
        lock (_gate) _items.RemoveAll(i => !i.Pinned);
        HistoryChanged?.Invoke();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_hwndSource is not null)
        {
            try
            {
                NativeMethods.RemoveClipboardFormatListener(_hwndSource.Handle);
                _hwndSource.RemoveHook(WndProc);
            }
            catch { }
        }
    }
}
