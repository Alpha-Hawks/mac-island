using NotchIsland.Core.Models;
using SkiaSharp;

namespace NotchIsland.Rendering.Renderers;

/// <summary>
/// Interactive pixel-art resting pet engine (Cat, Dog, Bunny).
/// Walks across the resting pill, pauses to sit, blinks eyes, and naps with floating Z's.
/// </summary>
public sealed class PetSpriteState
{
    public float NormalizedX { get; private set; } = 0.5f; // 0.14..0.86
    public int Direction { get; private set; } = 1;
    public PetActivity Activity { get; private set; } = PetActivity.Walk;
    public double StateTimer { get; private set; } = 4.0;
    public double AnimTime { get; private set; }
    private readonly Random _rng = new();

    public enum PetActivity
    {
        Walk,
        Sit,
        Sleep
    }

    public void Step(double dtSeconds)
    {
        dtSeconds = Math.Clamp(dtSeconds, 0.001, 0.1);
        AnimTime += dtSeconds;
        StateTimer -= dtSeconds;

        if (Activity == PetActivity.Walk)
        {
            NormalizedX += (float)(Direction * 0.085 * dtSeconds);
            if (NormalizedX >= 0.84f)
            {
                NormalizedX = 0.84f;
                Direction = -1;
            }
            else if (NormalizedX <= 0.16f)
            {
                NormalizedX = 0.16f;
                Direction = 1;
            }
        }

        if (StateTimer <= 0)
        {
            int roll = _rng.Next(100);
            if (Activity == PetActivity.Walk)
            {
                Activity = roll < 55 ? PetActivity.Sit : PetActivity.Sleep;
                StateTimer = Activity == PetActivity.Sleep ? 5.5 + _rng.NextDouble() * 4.0 : 2.5 + _rng.NextDouble() * 2.5;
            }
            else
            {
                Activity = PetActivity.Walk;
                if (_rng.Next(2) == 0) Direction = -Direction;
                StateTimer = 3.5 + _rng.NextDouble() * 4.5;
            }
        }
    }

    public void Poke()
    {
        Activity = PetActivity.Walk;
        Direction = -Direction;
        StateTimer = 4.0;
    }

    public void Render(SKCanvas canvas, SKRect pillRect, PetKind pet)
    {
        float px = Math.Clamp(pillRect.Height * 0.068f, 2f, 3.5f);
        float spriteW = 10 * px;
        float spriteH = 8 * px;
        float cx = pillRect.Left + pillRect.Width * NormalizedX;
        float baseY = pillRect.Bottom - 6f - spriteH;

        bool blink = ((int)(AnimTime * 2.2) % 9) == 0;
        int walkFrame = ((int)(AnimTime * 6.0)) % 2;

        SKColor bodyColor = pet switch
        {
            PetKind.Cat => new SKColor(236, 232, 224),
            PetKind.Dog => new SKColor(218, 172, 114),
            PetKind.Bunny => new SKColor(246, 244, 248),
            _ => SKColors.White
        };
        SKColor accentColor = pet switch
        {
            PetKind.Cat => new SKColor(244, 162, 168),
            PetKind.Dog => new SKColor(142, 92, 54),
            PetKind.Bunny => new SKColor(248, 174, 196),
            _ => SKColors.Pink
        };
        SKColor eyeColor = new(18, 18, 22);

        canvas.Save();
        canvas.Translate(cx, baseY);
        if (Direction < 0)
        {
            canvas.Scale(-1, 1);
        }
        canvas.Translate(-spriteW * 0.5f, 0);

        using var bodyPaint = new SKPaint { Color = bodyColor, IsAntialias = false };
        using var accentPaint = new SKPaint { Color = accentColor, IsAntialias = false };
        using var eyePaint = new SKPaint { Color = eyeColor, IsAntialias = false };

        void Cell(int x, int y, int w, int h, SKPaint paint) =>
            canvas.DrawRect(x * px, y * px, w * px, h * px, paint);

        if (Activity == PetActivity.Sleep)
        {
            // Curled sleeping ball
            Cell(2, 4, 6, 3, bodyPaint);
            Cell(1, 5, 8, 2, bodyPaint);
            Cell(7, 4, 2, 2, bodyPaint);
            Cell(7, 3, 1, 1, accentPaint); // ear tip
            Cell(8, 5, 1, 1, eyePaint); // closed eye

            // Floating animated 'z' dots
            float zPhase = (float)((AnimTime * 1.3) % 1.0);
            using var zTypeface = SKTypeface.FromFamilyName("Consolas", SKFontStyle.Bold);
            using var zFont = new SKFont(zTypeface, px * 3.2f);
            using var zPaint = new SKPaint
            {
                Color = new SKColor(220, 224, 235, (byte)(210 * (1f - zPhase))),
                IsAntialias = true
            };
            canvas.DrawText("z", 8.5f * px, (3.2f - zPhase * 2.5f) * px, SKTextAlign.Left, zFont, zPaint);
        }
        else
        {
            // Ears by pet kind
            if (pet == PetKind.Bunny)
            {
                Cell(6, 0, 1, 3, bodyPaint);
                Cell(8, 0, 1, 3, bodyPaint);
                Cell(6, 1, 1, 1, accentPaint);
            }
            else if (pet == PetKind.Cat)
            {
                Cell(6, 1, 1, 1, bodyPaint);
                Cell(9, 1, 1, 1, bodyPaint);
                Cell(6, 2, 1, 1, accentPaint);
            }
            else // Dog floppy ears
            {
                Cell(5, 2, 1, 2, accentPaint);
                Cell(9, 2, 1, 2, accentPaint);
            }

            // Head
            Cell(6, 2, 4, 3, bodyPaint);
            // Eye
            if (!blink) Cell(8, 3, 1, 1, eyePaint);
            // Nose
            Cell(9, 4, 1, 1, accentPaint);

            // Body
            if (Activity == PetActivity.Sit)
            {
                Cell(3, 4, 4, 3, bodyPaint);
                Cell(2, 5, 2, 2, bodyPaint);
                // Tail curl
                Cell(1, 4, 1, 2, pet == PetKind.Dog ? accentPaint : bodyPaint);
                // Front paws
                Cell(6, 6, 2, 1, bodyPaint);
            }
            else
            {
                Cell(2, 4, 5, 2, bodyPaint);
                // Animated tail
                int tailY = walkFrame == 0 ? 3 : 4;
                Cell(1, tailY, 1, 2, pet == PetKind.Dog ? accentPaint : bodyPaint);
                // Animated legs
                if (walkFrame == 0)
                {
                    Cell(2, 6, 1, 2, bodyPaint);
                    Cell(6, 6, 1, 2, bodyPaint);
                }
                else
                {
                    Cell(3, 6, 1, 2, bodyPaint);
                    Cell(5, 6, 1, 2, bodyPaint);
                }
            }
        }

        canvas.Restore();
    }
}
