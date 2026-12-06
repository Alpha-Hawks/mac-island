namespace NotchIsland.Core.Models;

/// <summary>
/// Optical parameters for Mac Island's native Liquid Glass material inspired by the
/// Glass Slab reference engine (cached SDF Snell refraction, chromatic dispersion,
/// Beer-Lambert edge depth, extruded rim wall, directional Fresnel & studio softbox reflections,
/// independent edge curves, and dynamic album-art glass illumination — with zero pointer blur).
/// </summary>
public sealed class LiquidGlassSettings
{
    public bool Enabled { get; set; } = true;
    public string PresetName { get; set; } = "Dynamic Glass";
    public bool LiveDesktopRefraction { get; set; } = true;

    // 1. Core Glass Optics (Settings -> Appearance -> Liquid Glass)
    public double LensBlurPx { get; set; } = 5.0;          // Blur Intensity: 0.0..24.0 px
    public int RefractionPower { get; set; } = 42;         // Edge Refraction: 0..80 (IOR 1.00..1.80)
    public int TransparencyPercent { get; set; } = 72;     // Transparency: 15..95 %
    public double ChromaticDispersionPx { get; set; } = 3.5; // 0.0..12.0 px
    public int BackdropSaturation { get; set; } = 160;     // 100..240 %

    // 2. Dedicated Independent Edge Curve Settings (Settings -> Appearance -> Liquid Glass -> Edge Curves)
    // EdgeCurvaturePercent controls cubic Bézier smoothness/sweep INDEPENDENTLY from CornerRadiusPx!
    public int EdgeCurvaturePercent { get; set; } = 100;   // Edge Curvature: 50..150 %
    public int CornerRadiusPx { get; set; } = 22;          // Corner Radius: 0..48 px
    public double ThicknessMm { get; set; } = 7.0;         // Edge Thickness: 1.0..24.0 mm
    public int EdgeRimHighlight { get; set; } = 78;        // Edge Highlight: 0..100 %
    public int BezelWidthPx { get; set; } = 28;            // 8..72 px
    public int EdgeAbsorption { get; set; } = 42;          // 0..100 %

    // 3. Studio Reflection & Lighting (pointer-based white blur permanently removed!)
    public int ReflectionStrength { get; set; } = 50;      // 0..100 %
    public int SpecularSheen { get; set; } = 52;           // 0..100 %
    public int LightAngleDeg { get; set; } = 135;          // -180..180 deg
    public int ReflectionSpread { get; set; } = 50;        // 12..90 %

    // 4. Tint & Dynamic Illumination
    public string TintHex { get; set; } = "#FFFFFF";
    public int TintOpacity { get; set; } = 6;              // 0..45 %
    public bool UseDynamicAlbumIllumination { get; set; } = true;

    public double EffectiveIor => 1.0 + RefractionPower / 100.0;

    public static readonly string[] PresetNames =
    [
        "Crystal Glass",
        "Soft Glass",
        "Dynamic Glass"
    ];

    public void Normalize()
    {
        LensBlurPx = Math.Clamp(LensBlurPx, 0.0, 24.0);
        RefractionPower = Math.Clamp(RefractionPower, 0, 80);
        TransparencyPercent = Math.Clamp(TransparencyPercent, 15, 95);
        ChromaticDispersionPx = Math.Clamp(ChromaticDispersionPx, 0.0, 12.0);
        BackdropSaturation = Math.Clamp(BackdropSaturation, 100, 240);

        EdgeCurvaturePercent = Math.Clamp(EdgeCurvaturePercent, 50, 150);
        CornerRadiusPx = Math.Clamp(CornerRadiusPx, 0, 48);
        ThicknessMm = Math.Clamp(ThicknessMm, 1.0, 24.0);
        EdgeRimHighlight = Math.Clamp(EdgeRimHighlight, 0, 100);
        BezelWidthPx = Math.Clamp(BezelWidthPx, 8, 72);
        EdgeAbsorption = Math.Clamp(EdgeAbsorption, 0, 100);

        ReflectionStrength = Math.Clamp(ReflectionStrength, 0, 100);
        SpecularSheen = Math.Clamp(SpecularSheen, 0, 100);
        LightAngleDeg = Math.Clamp(LightAngleDeg, -180, 180);
        ReflectionSpread = Math.Clamp(ReflectionSpread, 12, 90);

        TintOpacity = Math.Clamp(TintOpacity, 0, 45);
        if (string.IsNullOrWhiteSpace(TintHex)) TintHex = "#FFFFFF";

        if (string.IsNullOrWhiteSpace(PresetName) ||
            PresetName.Equals("Apple Liquid Glass", StringComparison.OrdinalIgnoreCase))
        {
            PresetName = "Dynamic Glass";
        }
    }

    public void ResetEdgeCurves()
    {
        EdgeCurvaturePercent = 100;
        CornerRadiusPx = 22;
        RefractionPower = 42;
        ThicknessMm = 7.0;
        EdgeRimHighlight = 78;
        BezelWidthPx = 28;
        Normalize();
    }

    public void ApplyPreset(string presetName)
    {
        PresetName = presetName;
        Enabled = true;

        switch (presetName)
        {
            case "Crystal Glass":
                LensBlurPx = 1.5;
                RefractionPower = 58;
                TransparencyPercent = 78;
                ChromaticDispersionPx = 5.5;
                BackdropSaturation = 180;
                ThicknessMm = 10.5;
                BezelWidthPx = 34;
                EdgeAbsorption = 56;
                EdgeRimHighlight = 90;
                ReflectionStrength = 70;
                SpecularSheen = 74;
                LightAngleDeg = 135;
                ReflectionSpread = 40;
                TintHex = "#FFFFFF";
                TintOpacity = 4;
                UseDynamicAlbumIllumination = false;
                break;

            case "Soft Glass":
                LensBlurPx = 10.5;
                RefractionPower = 20;
                TransparencyPercent = 66;
                ChromaticDispersionPx = 1.5;
                BackdropSaturation = 145;
                ThicknessMm = 4.5;
                BezelWidthPx = 22;
                EdgeAbsorption = 28;
                EdgeRimHighlight = 46;
                ReflectionStrength = 26;
                SpecularSheen = 28;
                LightAngleDeg = 142;
                ReflectionSpread = 72;
                TintHex = "#FFFFFF";
                TintOpacity = 10;
                UseDynamicAlbumIllumination = false;
                break;

            case "Dynamic Glass":
            default:
                PresetName = "Dynamic Glass";
                LensBlurPx = 5.0;
                RefractionPower = 42;
                TransparencyPercent = 72;
                ChromaticDispersionPx = 3.5;
                BackdropSaturation = 165;
                ThicknessMm = 7.0;
                BezelWidthPx = 28;
                EdgeAbsorption = 42;
                EdgeRimHighlight = 78;
                ReflectionStrength = 50;
                SpecularSheen = 52;
                LightAngleDeg = 135;
                ReflectionSpread = 50;
                TintHex = "#FFFFFF";
                TintOpacity = 6;
                UseDynamicAlbumIllumination = true;
                break;
        }
        Normalize();
    }
}
