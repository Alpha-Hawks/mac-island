using NotchIsland.Core.Models;

namespace NotchIsland.Core.Physics;

/// <summary>
/// Second-order spring integrator for butter-smooth, refresh-rate-independent UI morphing.
/// Reports IsSettled == true as soon as position and velocity fall within epsilon so the
/// render loop can enter 0-FPS zero-overhead idle mode.
/// </summary>
public sealed class SpringValue
{
    public double Value { get; private set; }
    public double Target { get; private set; }
    public double Velocity { get; private set; }

    public double Stiffness { get; set; }
    public double Damping { get; set; }
    public double Mass { get; set; }
    public double Epsilon { get; set; }

    public SpringValue(
        double initial = 0,
        double stiffness = 340.0,
        double damping = 28.0,
        double mass = 1.0,
        double epsilon = 0.05)
    {
        Value = initial;
        Target = initial;
        Stiffness = stiffness;
        Damping = damping;
        Mass = Math.Max(0.01, mass);
        Epsilon = epsilon;
    }

    public bool IsSettled =>
        Math.Abs(Target - Value) <= Epsilon && Math.Abs(Velocity) <= Epsilon * 2.0;

    public void SetTarget(double target, bool snapImmediately = false)
    {
        Target = target;
        if (snapImmediately)
        {
            Value = target;
            Velocity = 0;
        }
    }

    public void Snap(double value)
    {
        Value = value;
        Target = value;
        Velocity = 0;
    }

    /// <summary>
    /// Advances the spring by dtSeconds using substepped semi-implicit Euler integration
    /// so it remains rock-stable even across variable frame spikes or 240 Hz displays.
    /// </summary>
    public bool Step(double dtSeconds, bool reduceMotion = false)
    {
        if (IsSettled)
        {
            Value = Target;
            Velocity = 0;
            return false;
        }

        dtSeconds = Math.Clamp(dtSeconds, 0.0005, 0.05);

        if (reduceMotion)
        {
            // Critically smooth exponential ease without any overshoot or bounce
            double alpha = 1.0 - Math.Exp(-18.0 * dtSeconds);
            Value += (Target - Value) * alpha;
            Velocity = 0;
            if (Math.Abs(Target - Value) <= Epsilon)
            {
                Value = Target;
                return false;
            }
            return true;
        }

        const double maxSubStep = 1.0 / 240.0;
        int steps = Math.Max(1, (int)Math.Ceiling(dtSeconds / maxSubStep));
        double h = dtSeconds / steps;

        for (int i = 0; i < steps; i++)
        {
            double displacement = Value - Target;
            double force = -Stiffness * displacement - Damping * Velocity;
            double acceleration = force / Mass;
            Velocity += acceleration * h;
            Value += Velocity * h;
        }

        if (IsSettled)
        {
            Value = Target;
            Velocity = 0;
            return false;
        }

        return true;
    }
}

public sealed class IslandMorphAnimator
{
    public SpringValue Width { get; }
    public SpringValue Height { get; }
    public SpringValue TopOffset { get; }
    public SpringValue CornerRadius { get; }
    public SpringValue ContentOpacity { get; }
    public SpringValue CornersPercent { get; }
    public SpringValue CurvatureX { get; }
    public SpringValue CurvatureY { get; }
    public SpringValue EdgeCurvature { get; }

    public IslandMorphAnimator(double width = 216, double height = 36, double topOffset = 0, double cornerRadius = 18)
    {
        Width = new SpringValue(width, stiffness: 360, damping: 29, epsilon: 0.20);
        Height = new SpringValue(height, stiffness: 340, damping: 28, epsilon: 0.20);
        TopOffset = new SpringValue(topOffset, stiffness: 380, damping: 32, epsilon: 0.10);
        CornerRadius = new SpringValue(cornerRadius, stiffness: 320, damping: 28, epsilon: 0.08);
        ContentOpacity = new SpringValue(0, stiffness: 280, damping: 30, epsilon: 0.004);
        CornersPercent = new SpringValue(100, stiffness: 300, damping: 28, epsilon: 0.15);
        CurvatureX = new SpringValue(1.0, stiffness: 300, damping: 28, epsilon: 0.004);
        CurvatureY = new SpringValue(1.0, stiffness: 300, damping: 28, epsilon: 0.004);
        EdgeCurvature = new SpringValue(1.0, stiffness: 300, damping: 28, epsilon: 0.004);
    }

    public bool IsAnimating =>
        !Width.IsSettled || !Height.IsSettled || !TopOffset.IsSettled || !CornerRadius.IsSettled
        || !ContentOpacity.IsSettled || !CornersPercent.IsSettled || !CurvatureX.IsSettled
        || !CurvatureY.IsSettled || !EdgeCurvature.IsSettled;

    public void SetTargets(
        double width,
        double height,
        double topOffset,
        double cornerRadius,
        double contentOpacity,
        bool instant = false,
        double? cornersPercent = null,
        double? curvatureX = null,
        double? curvatureY = null,
        double? edgeCurvature = null)
    {
        Width.SetTarget(width, instant);
        Height.SetTarget(height, instant);
        TopOffset.SetTarget(topOffset, instant);
        CornerRadius.SetTarget(cornerRadius, instant);
        ContentOpacity.SetTarget(contentOpacity, instant);
        if (cornersPercent.HasValue) CornersPercent.SetTarget(cornersPercent.Value, instant);
        if (curvatureX.HasValue) CurvatureX.SetTarget(curvatureX.Value, instant);
        if (curvatureY.HasValue) CurvatureY.SetTarget(curvatureY.Value, instant);
        if (edgeCurvature.HasValue) EdgeCurvature.SetTarget(edgeCurvature.Value, instant);
    }

    public bool Step(double dtSeconds, bool reduceMotion)
    {
        bool active = false;
        active |= Width.Step(dtSeconds, reduceMotion);
        active |= Height.Step(dtSeconds, reduceMotion);
        active |= TopOffset.Step(dtSeconds, reduceMotion);
        active |= CornerRadius.Step(dtSeconds, reduceMotion);
        active |= ContentOpacity.Step(dtSeconds, reduceMotion);
        active |= CornersPercent.Step(dtSeconds, reduceMotion);
        active |= CurvatureX.Step(dtSeconds, reduceMotion);
        active |= CurvatureY.Step(dtSeconds, reduceMotion);
        active |= EdgeCurvature.Step(dtSeconds, reduceMotion);
        return active;
    }
}

/// <summary>
/// Smoothly crossfades album-art palettes when tracks change, stop, or transition to/from neutral obsidian.
/// Reports IsAnimating == false once converged so the zero-idle invariant is preserved.
/// </summary>
public sealed class PaletteTransitionAnimator
{
    private double _pR, _pG, _pB;
    private double _sR, _sG, _sB;
    private double _aR, _aG, _aB;
    private double _tR, _tG, _tB;

    private AlbumPalette _target;

    public AlbumPalette Current { get; private set; }
    public bool IsAnimating { get; private set; }

    public PaletteTransitionAnimator(AlbumPalette? initial = null)
    {
        var p = initial ?? AlbumPalette.NeutralObsidian;
        _target = p;
        Current = p;
        Snap(p);
    }

    public void Snap(AlbumPalette palette)
    {
        _target = palette;
        _pR = palette.PrimaryGlow.R; _pG = palette.PrimaryGlow.G; _pB = palette.PrimaryGlow.B;
        _sR = palette.SecondaryGlow.R; _sG = palette.SecondaryGlow.G; _sB = palette.SecondaryGlow.B;
        _aR = palette.AccentVisualizer.R; _aG = palette.AccentVisualizer.G; _aB = palette.AccentVisualizer.B;
        _tR = palette.ScrubberTint.R; _tG = palette.ScrubberTint.G; _tB = palette.ScrubberTint.B;
        Current = palette;
        IsAnimating = false;
    }

    public void SetTarget(AlbumPalette target, bool instant = false)
    {
        if (instant)
        {
            Snap(target);
            return;
        }
        if (target == _target && !IsAnimating) return;
        _target = target;
        IsAnimating = true;
    }

    public bool Step(double dtSeconds, int transitionDurationMs, bool reduceMotion)
    {
        if (!IsAnimating) return false;
        if (reduceMotion)
        {
            Snap(_target);
            return false;
        }

        dtSeconds = Math.Clamp(dtSeconds, 0.0005, 0.05);
        double tau = Math.Clamp(transitionDurationMs, 150, 1500) / 3000.0; // ~95% converged within durationMs
        double alpha = 1.0 - Math.Exp(-dtSeconds / Math.Max(0.03, tau));

        _pR += (_target.PrimaryGlow.R - _pR) * alpha;
        _pG += (_target.PrimaryGlow.G - _pG) * alpha;
        _pB += (_target.PrimaryGlow.B - _pB) * alpha;

        _sR += (_target.SecondaryGlow.R - _sR) * alpha;
        _sG += (_target.SecondaryGlow.G - _sG) * alpha;
        _sB += (_target.SecondaryGlow.B - _sB) * alpha;

        _aR += (_target.AccentVisualizer.R - _aR) * alpha;
        _aG += (_target.AccentVisualizer.G - _aG) * alpha;
        _aB += (_target.AccentVisualizer.B - _aB) * alpha;

        _tR += (_target.ScrubberTint.R - _tR) * alpha;
        _tG += (_target.ScrubberTint.G - _tG) * alpha;
        _tB += (_target.ScrubberTint.B - _tB) * alpha;

        double maxErr = Math.Max(
            Math.Max(Math.Abs(_target.PrimaryGlow.R - _pR), Math.Max(Math.Abs(_target.PrimaryGlow.G - _pG), Math.Abs(_target.PrimaryGlow.B - _pB))),
            Math.Max(Math.Abs(_target.SecondaryGlow.R - _sR), Math.Max(Math.Abs(_target.SecondaryGlow.G - _sG), Math.Abs(_target.SecondaryGlow.B - _sB))));

        if (maxErr < 0.65)
        {
            Snap(_target);
            return false;
        }

        Current = new AlbumPalette(
            new RgbColor((byte)Math.Clamp(Math.Round(_pR), 0, 255), (byte)Math.Clamp(Math.Round(_pG), 0, 255), (byte)Math.Clamp(Math.Round(_pB), 0, 255)),
            new RgbColor((byte)Math.Clamp(Math.Round(_sR), 0, 255), (byte)Math.Clamp(Math.Round(_sG), 0, 255), (byte)Math.Clamp(Math.Round(_sB), 0, 255)),
            new RgbColor((byte)Math.Clamp(Math.Round(_aR), 0, 255), (byte)Math.Clamp(Math.Round(_aG), 0, 255), (byte)Math.Clamp(Math.Round(_aB), 0, 255)),
            new RgbColor((byte)Math.Clamp(Math.Round(_tR), 0, 255), (byte)Math.Clamp(Math.Round(_tG), 0, 255), (byte)Math.Clamp(Math.Round(_tB), 0, 255)));
        return true;
    }
}
