using MyDyIsland.Core;
using Xunit;

public class SpringTests
{
    private static void Run(Spring s, double seconds, double dt)
    {
        for (var t = 0.0; t < seconds - 1e-9; t += dt) s.Step(dt);
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(0.75)]
    public void Same_motion_at_every_frame_rate(double damping)
    {
        var slow = new Spring(0, 0.4, damping);
        var fast = new Spring(0, 0.4, damping);
        slow.To(100);
        fast.To(100);
        Run(slow, 0.2, 0.05);
        Run(fast, 0.2, 0.005);
        Assert.Equal(slow.Value, fast.Value, 6);
        Assert.Equal(slow.Velocity, fast.Velocity, 4);
    }

    [Fact]
    public void Settles_exactly_and_overshoots_only_when_bouncy()
    {
        foreach (var (damping, bounces) in new[] { (1.0, false), (0.7, true) })
        {
            var s = new Spring(0, 0.4, damping);
            s.To(100);
            var peak = 0.0;
            for (var i = 0; i < 240; i++) { s.Step(1 / 120.0); peak = Math.Max(peak, s.Value); }
            Assert.True(s.AtRest);
            Assert.Equal(100, s.Value);
            Assert.Equal(bounces, peak > 100.5);
        }
    }

    [Fact]
    public void Changing_target_midway_keeps_velocity()
    {
        var s = new Spring(0, 0.4, 0.8);
        s.To(100);
        Run(s, 0.1, 0.01);
        var (value, velocity) = (s.Value, s.Velocity);
        s.To(0, 0.3, 1);
        Assert.Equal((value, velocity), (s.Value, s.Velocity));
        s.Step(0.001);
        Assert.True(s.Value > value); // Önce momentumla biraz daha ilerler, sonra döner.
    }

    [Fact]
    public void Push_returns_to_target()
    {
        var s = new Spring(0, 0.25, 0.4, 0.05);
        s.Push(500);
        s.Step(0.03);
        Assert.True(s.Value > 5);
        Run(s, 3, 0.016);
        Assert.True(s.AtRest);
    }
}
