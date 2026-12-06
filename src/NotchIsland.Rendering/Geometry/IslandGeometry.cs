using NotchIsland.Core.Models;
using SkiaSharp;

namespace NotchIsland.Rendering.Geometry;

/// <summary>
/// Mathematically continuous (G2-smooth) cubic Bézier silhouette generator for:
/// 1) MacBook-style Notch (seamless G2 concave upper shoulders + G2 continuous squircle lower corners)
/// 2) Floating Dynamic Island Pill/Card (Apple-style 3-cubic G2 continuous squircle corners)
///
/// Supports independent horizontal/vertical curvature scaling, continuous morphProgress interpolation
/// (zero corner-radius jumps during open/close animations), and exact symmetry around canvas centerX.
/// </summary>
public static class IslandGeometry
{
    public readonly record struct ContourPaths(
        SKPath FillPath,
        SKPath BorderPath,
        SKRect ContentBounds,
        float EffectiveCornerRadiusX,
        float EffectiveCornerRadiusY,
        float EarWidthX,
        float EarHeightY) : IDisposable
    {
        public void Dispose()
        {
            FillPath.Dispose();
            BorderPath.Dispose();
        }
    }

    /// <summary>
    /// Computes the horizontal & vertical concave shoulder flare for MacBook-style Notch mode.
    /// Continuously interpolates with morphProgress (0 = resting, 1 = expanded) and curvature multipliers.
    /// </summary>
    public static (float EarX, float EarY) ComputeNotchEarSize(
        float bodyHeight,
        float cornersPercent,
        float morphProgress,
        float curvatureX = 1.0f,
        float curvatureY = 1.0f)
    {
        float cornerFactor = Math.Clamp(cornersPercent, 0f, 100f) / 100f;
        float m = Math.Clamp(morphProgress, 0f, 1f);
        float cx = Math.Clamp(curvatureX, 0.5f, 1.5f);
        float cy = Math.Clamp(curvatureY, 0.5f, 1.5f);

        // Smooth continuous base flare scaling cleanly from resting pill (~11–14px) to expanded card (~16–22px)
        float baseRest = Math.Clamp(bodyHeight * 0.30f, 9f, 16f);
        float baseOpen = Math.Clamp(bodyHeight * 0.085f, 14f, 22f);
        float baseEar = Lerp(baseRest, baseOpen, m);

        float smoothScale = 0.32f + 0.68f * cornerFactor;
        float earX = Math.Clamp(baseEar * smoothScale * cx, 0f, 34f);
        float earY = Math.Clamp(baseEar * smoothScale * cy, 0f, 34f);
        return (earX, earY);
    }

    public static ContourPaths BuildContour(
        float canvasWidth,
        float bodyWidth,
        float bodyHeight,
        float topOffset,
        IslandShape shape,
        int cornersPercent,
        bool isExpanded) =>
        BuildContour(
            canvasWidth,
            bodyWidth,
            bodyHeight,
            topOffset,
            shape,
            cornersPercent,
            isExpanded ? 1f : 0f,
            1f,
            1f);

    public static ContourPaths BuildContour(
        float canvasWidth,
        float bodyWidth,
        float bodyHeight,
        float topOffset,
        IslandShape shape,
        float cornersPercent,
        float morphProgress,
        float horizontalCurvature = 1.0f,
        float verticalCurvature = 1.0f,
        float? explicitCornerRadiusPx = null,
        float edgeCurvature = 1.0f)
    {
        bodyWidth = Math.Max(20f, bodyWidth);
        bodyHeight = Math.Max(6f, bodyHeight);
        float m = Math.Clamp(morphProgress, 0f, 1f);
        float cornerFactor = Math.Clamp(cornersPercent, 0f, 100f) / 100f;
        float cx = Math.Clamp(horizontalCurvature, 0.5f, 1.5f);
        float cy = Math.Clamp(verticalCurvature, 0.5f, 1.5f);
        float edgeCurve = Math.Clamp(edgeCurvature, 0.5f, 1.5f);

        float centerX = canvasWidth * 0.5f;
        float left = centerX - bodyWidth * 0.5f;
        float right = centerX + bodyWidth * 0.5f;

        if (shape == IslandShape.Island)
        {
            return BuildFloatingIslandSquircle(canvasWidth, centerX, left, right, bodyWidth, bodyHeight, topOffset, cornerFactor, m, cx, cy, explicitCornerRadiusPx, edgeCurve);
        }
        else
        {
            return BuildMacBookNotch(canvasWidth, centerX, left, right, bodyWidth, bodyHeight, cornerFactor, m, cx, cy, explicitCornerRadiusPx, edgeCurve);
        }
    }

    /// <summary>
    /// Builds a floating Dynamic Island with Apple-style G2-continuous 3-cubic squircle corners.
    /// CornerRadiusPx controls the geometric corner radius INDEPENDENTLY from edgeCurvature, which
    /// controls the cubic Bézier transition sweep/smoothness (1.0 circular -> 1.36 Apple squircle -> 1.54 fluid).
    /// </summary>
    private static ContourPaths BuildFloatingIslandSquircle(
        float canvasWidth,
        float centerX,
        float left,
        float right,
        float bodyWidth,
        float bodyHeight,
        float topOffset,
        float cornerFactor,
        float morphProgress,
        float cx,
        float cy,
        float? explicitCornerRadiusPx,
        float edgeCurve)
    {
        float top = Math.Max(1f, topOffset);
        float bottom = top + bodyHeight;
        var rect = new SKRect(left, top, right, bottom);

        float baseR;
        if (explicitCornerRadiusPx.HasValue)
        {
            float targetR = Math.Clamp(explicitCornerRadiusPx.Value, 0f, 48f);
            float restCap = Math.Min(bodyHeight * 0.48f, targetR);
            baseR = Lerp(restCap, targetR, morphProgress);
        }
        else
        {
            float restingBaseR = Math.Min(bodyHeight * 0.48f, 24f);
            float expandedBaseR = Math.Min(Math.Min(bodyHeight * 0.24f, bodyWidth * 0.14f), 28f);
            baseR = Lerp(restingBaseR, expandedBaseR, morphProgress) * cornerFactor;
        }

        // Apply independent horizontal & vertical curvature with strict non-overlap safety clamping.
        // Changing edgeCurve NEVER changes EffectiveCornerRadiusX / Y (independent settings!).
        float desiredRx = baseR * cx;
        float desiredRy = baseR * cy;

        float maxHalfW = bodyWidth * 0.495f;
        float maxHalfH = bodyHeight * 0.495f;

        float rx = Math.Clamp(desiredRx, 0f, maxHalfW);
        float ry = Math.Clamp(desiredRy, 0f, maxHalfH);

        // Edge Curvature independently controls the G2 cubic Bézier shoulder sweep factor (1.00 .. 1.54)
        float desiredMaxExt = ComputeTargetEdgeExtension(edgeCurve);
        float extX = ComputeAdaptiveExtension(rx, maxHalfW, desiredMaxExt);
        float extY = ComputeAdaptiveExtension(ry, maxHalfH, desiredMaxExt);
        float spanX = rx * extX;
        float spanY = ry * extY;

        var fill = new SKPath();
        if (rx < 0.5f || ry < 0.5f)
        {
            fill.AddRect(rect);
        }
        else
        {
            // Trace clockwise symmetrically around centerX:
            // Top edge -> Top-Right -> Right edge -> Bottom-Right -> Bottom edge -> Bottom-Left -> Left edge -> Top-Left
            fill.MoveTo(left + spanX, top);
            fill.LineTo(right - spanX, top);

            // Top-Right G2 corner: vertex (right, top), incoming (-1,0), outgoing (0,+1)
            AppendG2Corner(fill, right, top, -1f, 0f, 0f, 1f, rx, ry, extX, extY);

            fill.LineTo(right, bottom - spanY);

            // Bottom-Right G2 corner: vertex (right, bottom), incoming (0,-1), outgoing (-1,0)
            AppendG2Corner(fill, right, bottom, 0f, -1f, -1f, 0f, ry, rx, extY, extX);

            fill.LineTo(left + spanX, bottom);

            // Bottom-Left G2 corner: vertex (left, bottom), incoming (+1,0), outgoing (0,-1)
            AppendG2Corner(fill, left, bottom, 1f, 0f, 0f, -1f, rx, ry, extX, extY);

            fill.LineTo(left, top + spanY);

            // Top-Left G2 corner: vertex (left, top), incoming (0,+1), outgoing (+1,0)
            AppendG2Corner(fill, left, top, 0f, 1f, 1f, 0f, ry, rx, extY, extX);

            fill.Close();
        }

        var border = new SKPath(fill);
        return new ContourPaths(fill, border, rect, rx, ry, 0f, 0f);
    }

    /// <summary>
    /// Builds a MacBook Pro–inspired Notch anchored flush to y = 0 with:
    /// - Symmetric 2-segment G2-continuous concave top-left & top-right shoulders
    /// - Symmetric 3-segment G2-continuous squircle bottom-left & bottom-right corners
    /// - Exact mirror symmetry around canvas centerX
    /// </summary>
    private static ContourPaths BuildMacBookNotch(
        float canvasWidth,
        float centerX,
        float left,
        float right,
        float bodyWidth,
        float bodyHeight,
        float cornerFactor,
        float morphProgress,
        float cx,
        float cy,
        float? explicitCornerRadiusPx,
        float edgeCurve)
    {
        float top = 0f;
        float bottom = bodyHeight;

        var (desiredEarX, desiredEarY) = ComputeNotchEarSize(bodyHeight, cornerFactor * 100f, morphProgress, cx * edgeCurve, cy * edgeCurve);

        // Clamp horizontal ear flare identically on BOTH sides to guarantee exact mirror symmetry
        float availEarSpace = Math.Max(0f, Math.Min(left - 1f, (canvasWidth - 1f) - right));
        float earX = Math.Min(desiredEarX, availEarSpace);

        // Compute lower squircle corner radii cleanly & independently from edgeCurve
        float baseR;
        if (explicitCornerRadiusPx.HasValue)
        {
            float targetR = Math.Clamp(explicitCornerRadiusPx.Value, 0f, 48f);
            float restCap = Math.Min(bodyHeight * 0.42f, targetR);
            baseR = Lerp(restCap, targetR, morphProgress);
        }
        else
        {
            float restingBaseR = Math.Min(bodyHeight * 0.36f, 18f);
            float expandedBaseR = Math.Min(Math.Min(bodyHeight * 0.22f, bodyWidth * 0.14f), 26f);
            baseR = Lerp(restingBaseR, expandedBaseR, morphProgress) * cornerFactor;
        }

        float desiredMaxExt = ComputeTargetEdgeExtension(edgeCurve);

        float maxHalfW = bodyWidth * 0.48f;
        float rx = Math.Clamp(baseR * cx, 0f, maxHalfW);
        float extX = ComputeAdaptiveExtension(rx, maxHalfW, desiredMaxExt);
        float spanX = rx * extX;

        // Allocate vertical wall space cleanly between top concave ear drop and bottom convex corner span
        float desiredRy = baseR * cy;
        float maxRyBudget = Math.Max(0f, bodyHeight * 0.62f);
        float ry = Math.Clamp(desiredRy, 0f, maxRyBudget);
        float extY = ComputeAdaptiveExtension(ry, maxRyBudget, desiredMaxExt);
        float spanY = Math.Min(ry * extY, Math.Max(0f, bodyHeight - 4f));

        float earY = Math.Min(desiredEarY, Math.Max(0f, bodyHeight - spanY - 1.5f));
        if (earY < 1.5f) earX = 0f;

        float outerLeft = left - earX;
        float outerRight = right + earX;

        // Border path traces ONLY the visible contour (omitting top bezel edge y=0)
        var border = new SKPath();
        border.MoveTo(outerLeft, top);

        // 1. Top-Left G2-Continuous Concave Shoulder: (outerLeft, 0) -> (left, earY)
        // Exact kappa=0 entry on y=0, exact C1+G2 continuous midpoint, exact kappa=0 exit on vertical wall
        if (earX > 0.5f && earY > 0.5f)
        {
            float midX = left - 0.14f * earX;
            float midY = 0.14f * earY;

            // Segment 1: Horizontal bezel -> diagonal shoulder midpoint
            border.CubicTo(
                left - 0.62f * earX, top,
                left - 0.28f * earX, top,
                midX, midY);

            // Segment 2: Diagonal shoulder midpoint -> vertical left wall
            border.CubicTo(
                left, 0.28f * earY,
                left, 0.62f * earY,
                left, earY);
        }
        else
        {
            border.LineTo(left, top);
        }

        // 2. Vertical left wall down to bottom-left G2 squircle corner
        border.LineTo(left, bottom - spanY);

        // 3. Bottom-Left G2 Squircle Corner: vertex (left, bottom), incoming (0,-1), outgoing (+1,0)
        if (rx > 0.5f && ry > 0.5f)
        {
            AppendG2Corner(border, left, bottom, 0f, -1f, 1f, 0f, ry, rx, extY, extX);
        }
        else
        {
            border.LineTo(left, bottom);
        }

        // 4. Bottom horizontal edge
        border.LineTo(right - spanX, bottom);

        // 5. Bottom-Right G2 Squircle Corner: vertex (right, bottom), incoming (-1,0), outgoing (0,-1)
        if (rx > 0.5f && ry > 0.5f)
        {
            AppendG2Corner(border, right, bottom, -1f, 0f, 0f, -1f, rx, ry, extX, extY);
        }
        else
        {
            border.LineTo(right, bottom);
        }

        // 6. Vertical right wall up to top-right concave shoulder
        border.LineTo(right, earY);

        // 7. Top-Right G2-Continuous Concave Shoulder: exact mirror of Top-Left around centerX!
        if (earX > 0.5f && earY > 0.5f)
        {
            float midX = right + 0.14f * earX;
            float midY = 0.14f * earY;

            // Segment 1: Vertical right wall -> diagonal shoulder midpoint
            border.CubicTo(
                right, 0.62f * earY,
                right, 0.28f * earY,
                midX, midY);

            // Segment 2: Diagonal shoulder midpoint -> horizontal top bezel
            border.CubicTo(
                right + 0.28f * earX, top,
                right + 0.62f * earX, top,
                outerRight, top);
        }
        else
        {
            border.LineTo(outerRight, top);
        }

        var fill = new SKPath(border);
        fill.Close();

        return new ContourPaths(fill, border, new SKRect(left, top, right, bottom), rx, ry, earX, earY);
    }

    /// <summary>
    /// Appends a mathematically symmetric 3-cubic G2-continuous squircle corner around vertex (vx, vy),
    /// transitioning smoothly from incoming axis (ux, uy) (radius ru, extension extU) to outgoing axis (wx, wy)
    /// (radius rw, extension extW).
    ///
    /// At both endpoints, control points lie strictly collinear on the straight edges => exact zero
    /// entry/exit curvature (G2 continuous!). Internal knots satisfy exact tangent collinearity.
    /// </summary>
    public static void AppendG2Corner(
        SKPath path,
        float vx, float vy,
        float ux, float uy,
        float wx, float wy,
        float ru, float rw,
        float extU, float extW)
    {
        // Interpolate cleanly between circular cap (ext == 1.0) and smooth G2 squircle (ext == 1.36..1.54)
        float sU = Math.Clamp((extU - 1.0f) / 0.36f, 0f, 1.35f);
        float sW = Math.Clamp((extW - 1.0f) / 0.36f, 0f, 1.35f);
        float s = Math.Min(sU, sW);

        if (s < 0.08f)
        {
            // Pure smooth single-cubic quarter ellipse (ideal for full semicircle stadium pill ends!)
            // Uses exact span lengths (ru * extU, rw * extW) so start & end points match adjacent LineTo endpoints identically.
            const float k = 0.44771525f; // 1 - 0.55228475
            float su = ru * extU;
            float sw = rw * extW;
            path.CubicTo(
                vx + ux * (su * k), vy + uy * (su * k),
                vx + wx * (sw * k), vy + wy * (sw * k),
                vx + wx * sw, vy + wy * sw);
            return;
        }

        // Exact G2 3-cubic superellipse / Apple squircle control coordinates in normalized corner space (a along u, b along w):
        // P0 = (extU, 0) [already current point on path]
        // C1 = (c1, 0), C2 = (c2, 0) -> strictly on edge u => kappa(0) == 0!
        // P1 = (0.28, 0.10), C3 = (0.17, 0.15) -> exact tangent collinearity: (C3 - P1) == 0.5 * (P1 - C2)!
        // C4 = (0.15, 0.17), P2 = (0.10, 0.28) -> exact mirror symmetry!
        // C5 = (0, c2), C6 = (0, c1), P3 = (0, extW) -> strictly on edge w => kappa(1) == 0!
        float c1U = Lerp(0.55f, 0.92f, Math.Min(sU, 1f)) + Math.Max(0f, sU - 1f) * 0.22f;
        float c2U = Lerp(0.45f, 0.50f, Math.Min(sU, 1f)) + Math.Max(0f, sU - 1f) * 0.06f;
        float c1W = Lerp(0.55f, 0.92f, Math.Min(sW, 1f)) + Math.Max(0f, sW - 1f) * 0.22f;
        float c2W = Lerp(0.45f, 0.50f, Math.Min(sW, 1f)) + Math.Max(0f, sW - 1f) * 0.06f;

        SKPoint Pt(float a, float b) => new(vx + ux * (a * ru) + wx * (b * rw), vy + uy * (a * ru) + wy * (b * rw));

        var c1 = Pt(c1U, 0f);
        var c2 = Pt(c2U, 0f);
        var p1 = Pt(0.28f, 0.10f);

        // Enforce exact collinearity at P1 & P2 even when sU/sW are interpolated
        var c3 = new SKPoint(p1.X + (p1.X - c2.X) * 0.50f, p1.Y + (p1.Y - c2.Y) * 0.50f);

        var p2 = Pt(0.10f, 0.28f);
        var c5 = Pt(0f, c2W);
        var c4 = new SKPoint(p2.X - (c5.X - p2.X) * 0.50f, p2.Y - (c5.Y - p2.Y) * 0.50f);

        var c6 = Pt(0f, c1W);
        var p3 = Pt(0f, extW);

        path.CubicTo(c1, c2, p1);
        path.CubicTo(c3, c4, p2);
        path.CubicTo(c5, c6, p3);
    }

    private static float ComputeTargetEdgeExtension(float edgeCurve)
    {
        float ec = Math.Clamp(edgeCurve, 0.5f, 1.5f);
        return ec <= 1.0f
            ? Lerp(1.00f, 1.36f, (ec - 0.5f) * 2.0f)
            : Lerp(1.36f, 1.54f, (ec - 1.0f) * 2.0f);
    }

    private static float ComputeAdaptiveExtension(float radius, float maxHalfSpan, float targetMaxExt = 1.36f)
    {
        if (radius <= 0.5f || maxHalfSpan <= 0.5f) return 1.0f;
        float maxPossibleExt = maxHalfSpan / radius;
        return Math.Clamp(maxPossibleExt, 1.0f, Math.Max(1.0f, targetMaxExt));
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;
}
