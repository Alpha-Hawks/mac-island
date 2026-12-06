using NotchIsland.Core.Models;
using NotchIsland.Rendering.Geometry;
using SkiaSharp;

namespace NotchIsland.Rendering.Renderers;

/// <summary>
/// Inflated backdrop snapshot captured around the island (including margin pixels outside the island edge)
/// so curved rim Snell refraction bends real desktop pixels BEFORE they cross under the island border.
/// </summary>
public sealed class InflatedBackdropFrame
{
    public required SKBitmap Bitmap { get; init; }
    public int PadLeft { get; init; }
    public int PadTop { get; init; }
    public int PadRight { get; init; }
    public int PadBottom { get; init; }
    public long CaptureTimestampTicks { get; init; }
    public bool FromDxgi { get; init; }
}

/// <summary>
/// Baked Signature Liquid Glass optical renderer for Mac Island.
/// Source-of-truth constants (tuned on 428x420 glass-slab, scaled proportionally to island short side):
/// - thickness: 24.0mm (optical bend depth ONLY — zero extruded side wall, zero dark outline)
/// - reflection: 0.65, specular: 0.40, light-angle: -60deg (fixed internal), spread: 59%
/// - edge-highlight: 0.00 (no colored rim), refraction: 80 (IOR 1.80), dispersion: 0.0px (no RGB fringe)
/// - bezel: ~17% of min(w, h) guarded by minHalf * 0.88, blur: 9px (scaled cleanly on compact pills), saturate: 100%
/// - C1-smooth bezel-to-center transition with zero visible step and cached SDF displacement field
/// </summary>
public static class LiquidGlassRenderer
{
    // Fixed baked Signature Liquid Glass constants
    public const float SignatureThicknessMm = 24.0f;
    public const float SignatureReflection = 0.65f;
    public const float SignatureSpecular = 0.40f;
    public const float SignatureLightAngleDeg = -60.0f;
    public const float SignatureSpread = 0.59f;
    public const float SignatureEdgeHighlight = 0.00f;
    public const float SignatureRefraction = 80.0f; // IOR 1.80
    public const float SignatureDispersionPx = 0.0f;
    public const float SignatureBezelShortSideRatio = 0.17f; // 72 / 420 ~= 17.1%
    public const float SignatureBlurPx = 9.0f;
    public const float SignatureSaturation = 1.00f; // 100%

    private readonly record struct BezelFieldKey(int Width, int Height, int RadiusTenths, int BezelTenths);
    private sealed class BezelFieldEntry(float[] dx, float[] dy)
    {
        public float[] Dx { get; } = dx;
        public float[] Dy { get; } = dy;
    }

    private const int MaxCachedFields = 48;
    private static readonly object FieldCacheLock = new();
    private static readonly Dictionary<BezelFieldKey, LinkedListNode<(BezelFieldKey Key, BezelFieldEntry Entry)>> FieldCache = new();
    private static readonly LinkedList<(BezelFieldKey Key, BezelFieldEntry Entry)> FieldLru = new();

    /// <summary>
    /// Computes the scaled bezel width (~17% of short side, guarded by minHalf * 0.88)
    /// so both a 34px resting pill and a 400x172 expanded card feel like the exact same thick liquid lens.
    /// </summary>
    public static float ComputeScaledBezelPx(float width, float height)
    {
        float shortSide = MathF.Min(width, height);
        float minHalf = shortSide * 0.5f;
        return Math.Clamp(shortSide * SignatureBezelShortSideRatio, 2.0f, minHalf * 0.88f);
    }

    /// <summary>
    /// Computes the maximum pixel refraction reach plus blur margin needed for inflated desktop capture.
    /// </summary>
    public static int ComputeRequiredCaptureMarginPx(float widthPx, float heightPx, float dpiScale = 1.0f)
    {
        float bezel = ComputeScaledBezelPx(widthPx, heightPx);
        float maxRefract = Math.Clamp(bezel * 0.72f, 6f, 34f);
        float blur = ComputeScaledBlurPx(widthPx / Math.Max(1f, dpiScale), heightPx / Math.Max(1f, dpiScale)) * dpiScale;
        return Math.Clamp((int)MathF.Ceiling(maxRefract + blur + 4f), 14, 56);
    }

    public static float ComputeScaledBlurPx(float dipWidth, float dipHeight)
    {
        float shortSide = MathF.Min(dipWidth, dipHeight);
        // Smoothly keeps ~9px blur on expanded islands and crisp ~5px on tiny 34px collapsed pills
        return Math.Clamp(shortSide * 0.055f + 3.2f, 4.5f, SignatureBlurPx);
    }

    /// <summary>
    /// Renders an ultra-soft ambient shadow for Glass (opacity <= 0.16, never scaled with thickness,
    /// zero extruded glass wall, zero dark outline band).
    /// </summary>
    public static void RenderGlassAmbientShadow(
        SKCanvas canvas,
        IslandGeometry.ContourPaths contour,
        IslandShape shape,
        float canvasWidth,
        float canvasHeight)
    {
        using var shadowPaint = new SKPaint
        {
            Color = new SKColor(0, 0, 0, 38), // <= 0.15 opacity — never reads as a dark rim!
            IsAntialias = true,
            MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 14f)
        };
        canvas.Save();
        if (shape == IslandShape.Notch)
            canvas.ClipRect(new SKRect(0, 0, canvasWidth, canvasHeight));
        canvas.Translate(0, 1.5f);
        canvas.DrawPath(contour.FillPath, shadowPaint);
        canvas.Restore();
    }

    /// <summary>
    /// Renders the Signature Liquid Glass surface inside the already-clipped G2 contour:
    /// 1) Inflated Snell-refracted & softly blurred backdrop (zero RGB fringing, C1-smooth bezel-to-center transition)
    /// 2) Soft directional reflection sheen + subtle convex specular at fixed internal -60deg angle
    /// 3) Optional Candy Glass soft pink/violet tint ONLY when theme is CandyGlass (never teal/colored rim on Glass!)
    /// 4) Ultra-subtle <=0.5 DIP hairline at <=10% white so the island feels cut cleanly out of the backdrop
    /// </summary>
    public static void RenderSignatureGlass(
        SKCanvas canvas,
        IslandGeometry.ContourPaths contour,
        SKBitmap? backdropPixels,
        int padLeft,
        int padTop,
        int padRight,
        int padBottom,
        float canvasWidth,
        float canvasHeight,
        bool isCandyGlass = false,
        bool staticFrostedFallback = false)
    {
        var bounds = contour.ContentBounds;
        var visualBounds = contour.FillPath.Bounds;
        if (visualBounds.Width < 4 || visualBounds.Height < 4) visualBounds = bounds;
        if (bounds.Width < 4 || bounds.Height < 4) return;

        // 1. Live Refracted Backdrop (thick liquid lens gather + Gaussian blur, 100% saturation, 0px RGB dispersion)
        if (!staticFrostedFallback && backdropPixels is not null && backdropPixels.Width > 4 && backdropPixels.Height > 4)
        {
            DrawRefractedBackdrop(
                canvas,
                visualBounds,
                backdropPixels,
                padLeft, padTop, padRight, padBottom,
                contour.EffectiveCornerRadiusX,
                bounds.Width,
                bounds.Height);
        }
        else
        {
            // Clean capture-visible static frosted glass fallback (e.g. while OBS records or when capture unavailable)
            using var frostedBg = new SKPaint
            {
                Color = isCandyGlass ? new SKColor(32, 22, 42, 212) : new SKColor(22, 24, 30, 206),
                IsAntialias = true
            };
            canvas.DrawRect(0, 0, canvasWidth, canvasHeight, frostedBg);
        }

        // Gentle dark clarity scrim only enough so white playback text/icons remain readable on bright white wallpapers
        // (kept ultra-light on Glass so the refracted desktop shines right through as a liquid lens!)
        using (var legibility = new SKPaint
        {
            Color = isCandyGlass ? new SKColor(28, 16, 38, 72) : new SKColor(8, 10, 16, 56),
            IsAntialias = true
        })
        {
            canvas.DrawRect(0, 0, canvasWidth, canvasHeight, legibility);
        }

        if (isCandyGlass)
        {
            using var candyGrad = SKShader.CreateLinearGradient(
                new SKPoint(bounds.Left, bounds.Top),
                new SKPoint(bounds.Right, bounds.Bottom),
                [new SKColor(244, 114, 182, 52), new SKColor(168, 85, 247, 46)],
                SKShaderTileMode.Clamp);
            using var candyPaint = new SKPaint { Shader = candyGrad, IsAntialias = true };
            canvas.DrawRect(0, 0, canvasWidth, canvasHeight, candyPaint);
        }

        // 2. Fixed internal -60deg soft directional reflection & specular sheen
        float angleRad = (SignatureLightAngleDeg - 90f) * MathF.PI / 180f;
        float cosA = MathF.Cos(angleRad);
        float sinA = MathF.Sin(angleRad);
        float halfDiag = MathF.Sqrt(bounds.Width * bounds.Width + bounds.Height * bounds.Height) * 0.5f;
        var gradStart = new SKPoint(bounds.MidX - cosA * halfDiag, bounds.MidY - sinA * halfDiag);
        var gradEnd = new SKPoint(bounds.MidX + cosA * halfDiag, bounds.MidY + sinA * halfDiag);

        // Broad subtle Fresnel directional reflection (reflection: 0.65, spread: 59%)
        using (var fresnelShader = SKShader.CreateLinearGradient(
            gradStart,
            gradEnd,
            [
                new SKColor(255, 255, 255, 42),
                new SKColor(255, 255, 255, 14),
                SKColors.Transparent,
                new SKColor(255, 255, 255, 12)
            ],
            [0f, SignatureSpread * 0.62f, SignatureSpread, 1f],
            SKShaderTileMode.Clamp))
        using (var fresnelPaint = new SKPaint { Shader = fresnelShader, IsAntialias = true })
        {
            canvas.DrawRect(0, 0, canvasWidth, canvasHeight, fresnelPaint);
        }

        // Soft studio diagonal sheen band (subtle, wide — never creates a hard bar or blotch)
        canvas.Save();
        canvas.Translate(bounds.MidX, bounds.MidY);
        canvas.RotateDegrees(SignatureLightAngleDeg - 90f);
        float bandSpan = halfDiag * 2.2f;
        using (var bandShader = SKShader.CreateLinearGradient(
            new SKPoint(-bandSpan * 0.5f, 0),
            new SKPoint(bandSpan * 0.5f, 0),
            [
                SKColors.Transparent,
                new SKColor(255, 255, 255, 28),
                new SKColor(255, 255, 255, 8),
                SKColors.Transparent,
                new SKColor(255, 255, 255, 14),
                SKColors.Transparent
            ],
            [0.14f, 0.28f, 0.44f, 0.54f, 0.66f, 0.82f],
            SKShaderTileMode.Clamp))
        using (var bandPaint = new SKPaint { Shader = bandShader, IsAntialias = true })
        {
            canvas.DrawRect(-bandSpan * 0.5f, -bandSpan * 0.5f, bandSpan, bandSpan, bandPaint);
        }
        canvas.Restore();

        // Subtle convex specular sheen anchored strictly to -60deg (specular: 0.40)
        float domeX = bounds.Left + bounds.Width * (0.5f + cosA * 0.34f);
        float domeY = bounds.Top + bounds.Height * (0.5f + sinA * 0.34f);
        float domeR = Math.Max(bounds.Width * 0.62f, bounds.Height * 0.75f);
        using (var domeShader = SKShader.CreateRadialGradient(
            new SKPoint(domeX, domeY),
            domeR,
            [
                new SKColor(255, 255, 255, 34),
                new SKColor(255, 255, 255, 10),
                SKColors.Transparent
            ],
            [0f, 0.44f, 0.80f],
            SKShaderTileMode.Clamp))
        using (var domePaint = new SKPaint { Shader = domeShader, IsAntialias = true })
        {
            canvas.DrawRect(0, 0, canvasWidth, canvasHeight, domePaint);
        }
    }

    /// <summary>
    /// Renders ONLY an ultra-subtle <= 0.5 DIP constant hairline at <= 10% white (no colored rim,
    /// no light-angle gradient, no inner rim path, no thickness-scaled stroke).
    /// </summary>
    public static void RenderGlassSubtleHairline(SKCanvas canvas, IslandGeometry.ContourPaths contour, bool isCandyGlass = false)
    {
        using var hairline = new SKPaint
        {
            Color = isCandyGlass ? new SKColor(244, 168, 255, 42) : new SKColor(255, 255, 255, 24), // <= 9.5% white
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.0f, // 1.0f clipped strictly inside FillPath == exact 0.5 DIP visible hairline!
            StrokeJoin = SKStrokeJoin.Round,
            StrokeCap = SKStrokeCap.Round,
            IsAntialias = true
        };
        canvas.DrawPath(contour.BorderPath, hairline);
    }

    private static void DrawRefractedBackdrop(
        SKCanvas canvas,
        SKRect destRect,
        SKBitmap sourceBackdrop,
        int padLeft,
        int padTop,
        int padRight,
        int padBottom,
        float cornerRadiusDip,
        float dipWidth,
        float dipHeight)
    {
        using var warped = BuildSnellRefractedBitmap(
            sourceBackdrop,
            cornerRadiusDip,
            dipWidth,
            dipHeight,
            padLeft, padTop, padRight, padBottom);

        float blurSigma = ComputeScaledBlurPx(dipWidth, dipHeight);
        using var paint = new SKPaint
        {
            IsAntialias = true,
            ImageFilter = SKImageFilter.CreateBlur(blurSigma, blurSigma, SKShaderTileMode.Clamp)
        };

        using var img = SKImage.FromBitmap(warped);
        canvas.DrawImage(img, destRect, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None), paint);
    }

    /// <summary>
    /// Fast cached-field thick-liquid-lens Snell gather over an inflated backdrop bitmap.
    /// - Zero RGB dispersion (pure crystal refraction without color fringing!)
    /// - C1-smooth bezel-to-center transition (no hard step where bezel meets flat interior!)
    /// - Samples real pixels outside the island border when padLeft/padTop/padRight/padBottom > 0!
    /// - Cached displacement LUT keyed by (w, h, r, bezel) so per-frame work is pure gather only!
    /// </summary>
    public static SKBitmap BuildSnellRefractedBitmap(
        SKBitmap src,
        float cornerRadiusDip,
        float dipWidth = 0f,
        float dipHeight = 0f,
        int padLeft = 0,
        int padTop = 0,
        int padRight = 0,
        int padBottom = 0)
    {
        int coreW = Math.Max(4, src.Width - padLeft - padRight);
        int coreH = Math.Max(4, src.Height - padTop - padBottom);
        if (dipWidth <= 1f) dipWidth = coreW;
        if (dipHeight <= 1f) dipHeight = coreH;

        // Keep internal solve <= 260px on long side so per-frame gather stays < 0.4ms (well under 8.3ms @ 120Hz!)
        float scale = Math.Min(1f, 260f / Math.Max(coreW, coreH));
        int outW = Math.Max(4, (int)MathF.Round(coreW * scale));
        int outH = Math.Max(4, (int)MathF.Round(coreH * scale));

        int sPadL = (int)MathF.Round(padLeft * scale);
        int sPadT = (int)MathF.Round(padTop * scale);
        int sPadR = (int)MathF.Round(padRight * scale);
        int sPadB = (int)MathF.Round(padBottom * scale);
        int bufW = Math.Max(outW, outW + sPadL + sPadR);
        int bufH = Math.Max(outH, outH + sPadT + sPadB);

        using var smallSrc = new SKBitmap(bufW, bufH, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var sc = new SKCanvas(smallSrc))
        using (var img = SKImage.FromBitmap(src))
        {
            sc.DrawImage(img, new SKRect(0, 0, bufW, bufH), new SKSamplingOptions(SKFilterMode.Linear));
        }

        // Scale corner radius & signature 17%-of-short-side bezel into optical solve coordinates
        float pxPerDip = outW / Math.Max(1f, dipWidth);
        float r = Math.Min(cornerRadiusDip * pxPerDip, Math.Min(outW, outH) * 0.5f);
        float bezel = ComputeScaledBezelPx(outW, outH);

        var field = GetOrCreateDisplacementField(outW, outH, r, bezel);
        var dxArr = field.Dx;
        var dyArr = field.Dy;

        var dst = new SKBitmap(outW, outH, SKColorType.Bgra8888, SKAlphaType.Premul);
        var srcPixels = smallSrc.GetPixelSpan();
        var dstPixels = dst.GetPixelSpan();

        int maxSrcX = bufW - 1;
        int maxSrcY = bufH - 1;

        for (int y = 0; y < outH; y++)
        {
            int dstRow = y * outW;
            float baseSy = y + sPadT;
            for (int x = 0; x < outW; x++)
            {
                int pIdx = dstRow + x;
                int dstOff = pIdx * 4;

                float dX = dxArr[pIdx];
                float dY = dyArr[pIdx];

                if (dX != 0f || dY != 0f)
                {
                    // Bilinear gather for silky-smooth liquid refraction with zero stair-stepping or RGB fringing!
                    float fx = Math.Clamp(x + sPadL + dX, 0f, maxSrcX);
                    float fy = Math.Clamp(baseSy + dY, 0f, maxSrcY);

                    int x0 = (int)fx;
                    int y0 = (int)fy;
                    int x1 = Math.Min(x0 + 1, maxSrcX);
                    int y1 = Math.Min(y0 + 1, maxSrcY);
                    float tx = fx - x0;
                    float ty = fy - y0;

                    int i00 = (y0 * bufW + x0) * 4;
                    int i10 = (y0 * bufW + x1) * 4;
                    int i01 = (y1 * bufW + x0) * 4;
                    int i11 = (y1 * bufW + x1) * 4;

                    float w00 = (1f - tx) * (1f - ty);
                    float w10 = tx * (1f - ty);
                    float w01 = (1f - tx) * ty;
                    float w11 = tx * ty;

                    dstPixels[dstOff + 0] = (byte)(srcPixels[i00 + 0] * w00 + srcPixels[i10 + 0] * w10 + srcPixels[i01 + 0] * w01 + srcPixels[i11 + 0] * w11);
                    dstPixels[dstOff + 1] = (byte)(srcPixels[i00 + 1] * w00 + srcPixels[i10 + 1] * w10 + srcPixels[i01 + 1] * w01 + srcPixels[i11 + 1] * w11);
                    dstPixels[dstOff + 2] = (byte)(srcPixels[i00 + 2] * w00 + srcPixels[i10 + 2] * w10 + srcPixels[i01 + 2] * w01 + srcPixels[i11 + 2] * w11);
                    dstPixels[dstOff + 3] = 255;
                }
                else
                {
                    int srcOff = ((y + sPadT) * bufW + (x + sPadL)) * 4;
                    dstPixels[dstOff + 0] = srcPixels[srcOff + 0];
                    dstPixels[dstOff + 1] = srcPixels[srcOff + 1];
                    dstPixels[dstOff + 2] = srcPixels[srcOff + 2];
                    dstPixels[dstOff + 3] = 255;
                }
            }
        }

        return dst;
    }

    private static BezelFieldEntry GetOrCreateDisplacementField(int w, int h, float r, float bezel)
    {
        var key = new BezelFieldKey(w, h, (int)MathF.Round(r * 10f), (int)MathF.Round(bezel * 10f));
        lock (FieldCacheLock)
        {
            if (FieldCache.TryGetValue(key, out var existing))
            {
                FieldLru.Remove(existing);
                FieldLru.AddLast(existing);
                return existing.Value.Entry;
            }
        }

        int count = w * h;
        var dxArr = new float[count];
        var dyArr = new float[count];

        float halfW = w * 0.5f;
        float halfH = h * 0.5f;

        // Baked Lumen Signature optical magnitude (IOR 1.80, thickness 24mm), scaled proportionally to bezel!
        // Notice: at 24mm / refraction 80, thick convex lens pulls & magnifies backdrop smoothly toward the rim.
        float dispAmplitude = bezel * 0.62f;

        for (int y = 0; y < h; y++)
        {
            float cy = y + 0.5f - halfH;
            int rowOff = y * w;
            for (int x = 0; x < w; x++)
            {
                float cx = x + 0.5f - halfW;
                EvaluateSdf(cx, cy, halfW, halfH, r, out float dist, out float nx, out float ny);

                if (dist >= 0f && dist < bezel)
                {
                    // u = 0 at inner edge of bezel, u = 1 at outer island boundary.
                    // Smooth quintic ease + C1-continuous convex Snell lens curve:
                    // slope(0) == 0, slope'(0) == 0 => ZERO visible seam where bezel meets the flat center!
                    float u = Math.Clamp(1f - dist / bezel, 0f, 1f);
                    float u2 = u * u;
                    float u3 = u2 * u;
                    float u4 = u2 * u2;
                    float denom = MathF.Pow(Math.Max(0.06f, 1f - 0.94f * u4), 0.65f);
                    float rawSlope = u3 / denom;
                    // Smooth tanh saturation instead of hard clamp -> C-infinity continuous all the way to the rim!
                    float smoothSlope = MathF.Tanh(rawSlope * 0.58f) * 1.45f;

                    int pIdx = rowOff + x;
                    // Pulls & magnifies content cleanly across the rim (negative normal pulls exterior content inward)
                    dxArr[pIdx] = -nx * smoothSlope * dispAmplitude;
                    dyArr[pIdx] = -ny * smoothSlope * dispAmplitude;
                }
            }
        }

        var entry = new BezelFieldEntry(dxArr, dyArr);
        lock (FieldCacheLock)
        {
            if (!FieldCache.ContainsKey(key))
            {
                var node = FieldLru.AddLast((key, entry));
                FieldCache[key] = node;
                while (FieldCache.Count > MaxCachedFields && FieldLru.First is not null)
                {
                    var oldest = FieldLru.First;
                    FieldLru.RemoveFirst();
                    FieldCache.Remove(oldest.Value.Key);
                }
            }
        }

        return entry;
    }

    private static void EvaluateSdf(float x, float y, float halfW, float halfH, float r, out float dist, out float nx, out float ny)
    {
        float ax = MathF.Abs(x);
        float ay = MathF.Abs(y);
        float qx = ax - (halfW - r);
        float qy = ay - (halfH - r);

        if (r > 0 && qx > 0 && qy > 0)
        {
            float d = MathF.Sqrt(qx * qx + qy * qy);
            if (d < 0.0001f) d = 0.0001f;
            dist = r - d;
            nx = -(qx / d) * MathF.Sign(x);
            ny = -(qy / d) * MathF.Sign(y);
            return;
        }
        if (qx > qy)
        {
            dist = halfW - ax;
            nx = -MathF.Sign(x);
            ny = 0f;
            return;
        }
        dist = halfH - ay;
        nx = 0f;
        ny = -MathF.Sign(y);
    }
}
