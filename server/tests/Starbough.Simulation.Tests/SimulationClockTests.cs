namespace Starbough.Simulation.Tests;

public class SimulationClockTests
{
    [Fact]
    public void Time_is_derived_from_tick_count_without_drift()
    {
        var clock = new SimulationClock(60);
        for (var i = 0; i < 60 * 3600; i++)
        {
            clock.Advance();
        }

        Assert.Equal(3600.0, clock.Time, 9);
    }

    [Fact]
    public void Rejects_non_positive_tick_rate()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SimulationClock(0));
    }
}
