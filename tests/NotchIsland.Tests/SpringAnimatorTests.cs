using NotchIsland.Core.Physics;
using Xunit;

namespace NotchIsland.Tests;

public sealed class SpringAnimatorTests
{
    [Fact]
    public void SpringValue_ConvergesAndEntersSettledIdleState()
    {
        var spring = new SpringValue(initial: 266, stiffness: 360, damping: 29, epsilon: 0.25);
        spring.SetTarget(520);
        Assert.False(spring.IsSettled);

        int steps = 0;
        while (!spring.IsSettled && steps < 300)
        {
            spring.Step(1.0 / 120.0, reduceMotion: false);
            steps++;
        }

        Assert.True(spring.IsSettled);
        Assert.InRange(spring.Value, 519.5, 520.5);
        Assert.Equal(0, spring.Velocity);
    }

    [Fact]
    public void SpringValue_ReduceMotion_NeverOvershootsTarget()
    {
        var spring = new SpringValue(initial: 44, epsilon: 0.05);
        spring.SetTarget(220);

        for (int i = 0; i < 180; i++)
        {
            spring.Step(1.0 / 60.0, reduceMotion: true);
            Assert.True(spring.Value <= 220.0001, $"Overshot target at step {i}: {spring.Value}");
        }

        Assert.True(spring.IsSettled);
        Assert.Equal(220.0, spring.Value, precision: 2);
    }

    [Fact]
    public void IslandMorphAnimator_SettlesAllChannelsCleanly()
    {
        var morph = new IslandMorphAnimator(266, 44, 0, 14);
        morph.SetTargets(536, 246, 6, 28, 1.0);
        Assert.True(morph.IsAnimating);

        for (int i = 0; i < 400 && morph.IsAnimating; i++)
            morph.Step(1.0 / 120.0, reduceMotion: false);

        Assert.False(morph.IsAnimating);
        Assert.Equal(536, morph.Width.Value, precision: 0);
        Assert.Equal(246, morph.Height.Value, precision: 0);
        Assert.Equal(1.0, morph.ContentOpacity.Value, precision: 2);
    }
}
