namespace Starbough.Simulation;

/// <summary>
/// Fixed-tick simulation clock. Simulation time is derived from the tick count,
/// so it never accumulates floating-point drift.
/// </summary>
public sealed class SimulationClock
{
    public SimulationClock(int ticksPerSecond)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(ticksPerSecond, 0);
        TicksPerSecond = ticksPerSecond;
    }

    public int TicksPerSecond { get; }
    public double TickDuration => 1.0 / TicksPerSecond;
    public long Tick { get; private set; }
    public double Time => Tick * TickDuration;

    public void Advance() => Tick++;
}
