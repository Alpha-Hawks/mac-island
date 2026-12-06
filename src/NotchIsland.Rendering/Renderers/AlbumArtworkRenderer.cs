using System.Security.Cryptography;
using NotchIsland.Core.Models;
using SkiaSharp;

namespace NotchIsland.Rendering.Renderers;

/// <summary>
/// Full-quality, DPI-aware, aspect-ratio-preserving album artwork renderer and cache.
/// Always uses center-crop UniformToFill + Mitchell cubic resampling so 16:9 YouTube thumbnails
/// and high-res square covers never stretch, distort, or pixelate at 100%–200% Windows scaling.
/// </summary>
public static class AlbumArtworkRenderer
{
    private static readonly object CacheGate = new();
    private static readonly LinkedList<string> LruOrder = new();
    private static readonly Dictionary<string, SKImage> ImageCache = new();
    private const int MaxCachedImages = 16;

    public static SKRect ComputeAspectFillSourceRect(float srcWidth, float srcHeight, float dstWidth, float dstHeight)
    {
        if (srcWidth <= 0 || srcHeight <= 0 || dstWidth <= 0 || dstHeight <= 0)
            return new SKRect(0, 0, Math.Max(1, srcWidth), Math.Max(1, srcHeight));

        float srcAspect = srcWidth / srcHeight;
        float dstAspect = dstWidth / dstHeight;

        if (Math.Abs(srcAspect - dstAspect) < 0.001f)
            return new SKRect(0, 0, srcWidth, srcHeight);

        if (srcAspect > dstAspect)
        {
            // Wider source (e.g. 16:9 YouTube thumbnail into 1:1 square): crop horizontally centered
            float cropW = srcHeight * dstAspect;
            float left = (srcWidth - cropW) * 0.5f;
            return new SKRect(left, 0, left + cropW, srcHeight);
        }
        else
        {
            // Taller source: crop vertically centered
            float cropH = srcWidth / dstAspect;
            float top = (srcHeight - cropH) * 0.5f;
            return new SKRect(0, top, srcWidth, top + cropH);
        }
    }

    public static SKImage? GetOrDecodeCachedImage(byte[]? rawBytes)
    {
        if (rawBytes is null || rawBytes.Length < 16) return null;

        string key = Convert.ToHexString(SHA256.HashData(rawBytes))[..16];
        lock (CacheGate)
        {
            if (ImageCache.TryGetValue(key, out var existing))
            {
                LruOrder.Remove(key);
                LruOrder.AddFirst(key);
                return existing;
            }
        }

        SKImage? decoded = null;
        try
        {
            using var data = SKData.CreateCopy(rawBytes);
            decoded = SKImage.FromEncodedData(data);
        }
        catch { return null; }

        if (decoded is null) return null;

        lock (CacheGate)
        {
            if (ImageCache.TryGetValue(key, out var raceExisting))
            {
                decoded.Dispose();
                return raceExisting;
            }

            ImageCache[key] = decoded;
            LruOrder.AddFirst(key);
            while (LruOrder.Count > MaxCachedImages)
            {
                var oldest = LruOrder.Last!.Value;
                LruOrder.RemoveLast();
                if (ImageCache.Remove(oldest, out var evicted))
                    evicted.Dispose();
            }
            return decoded;
        }
    }

    public static void DrawArtwork(SKCanvas canvas, SKRect destRect, SKImage? image, AlbumPalette palette, float cornerRadius)
    {
        if (destRect.Width <= 1 || destRect.Height <= 1) return;

        canvas.Save();
        using var rrect = new SKRoundRect(destRect, cornerRadius, cornerRadius);
        canvas.ClipRoundRect(rrect, SKClipOperation.Intersect, antialias: true);

        if (image is not null)
        {
            var srcRect = ComputeAspectFillSourceRect(image.Width, image.Height, destRect.Width, destRect.Height);
            using var paint = new SKPaint { IsAntialias = true };
            // Studio-grade Mitchell cubic resampling preserves crisp edges at 100%, 125%, 150%, 200% DPI
            var sampling = new SKSamplingOptions(SKCubicResampler.Mitchell);
            canvas.DrawImage(image, srcRect, destRect, sampling, paint);
        }
        else
        {
            IslandSurfaceRenderer.DrawSynthwaveSunsetArt(canvas, destRect, palette);
        }

        // Subtle inner rim highlight so dark artwork edges stay cleanly defined
        using var rim = new SKPaint
        {
            Color = new SKColor(255, 255, 255, 28),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1f,
            IsAntialias = true
        };
        canvas.DrawRoundRect(rrect, rim);
        canvas.Restore();
    }

    public static void DrawArtworkFromBytes(SKCanvas canvas, SKRect destRect, byte[]? rawBytes, AlbumPalette palette, float cornerRadius)
    {
        var img = GetOrDecodeCachedImage(rawBytes);
        DrawArtwork(canvas, destRect, img, palette, cornerRadius);
    }
}
