using System.Diagnostics;

namespace Starbough.Simulation;

/// <summary>
/// A world's time warp. Warp never lengthens the physics step: a tick at warp N runs N fixed-size
/// steps, so the simulation stays exactly as stable as at 1×. If the steps would not fit the tick's
/// work budget, the warp actually run (<see cref="Effective"/>) drops down the ladder below the one
/// asked for (<see cref="Requested"/>) instead of letting the server fall behind real time.
/// </summary>
public sealed class TimeWarp
{
    /// <summary>The warp factors players can pick, slowest first.</summary>
    public static readonly IReadOnlyList<int> Ladder = [1, 2, 5, 10, 20, 50, 100];

    private const double CostSmoothing = 0.1;
    private double _secondsPerStep;

    /// <param name="budgetSeconds">Wall-clock time per tick the warped steps may take.</param>
    public TimeWarp(double budgetSeconds)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(budgetSeconds, 0);
        BudgetSeconds = budgetSeconds;
    }

    /// <summary>Wall-clock time per tick the warped steps may take. A host running several worlds shares its budget out.</summary>
    public double BudgetSeconds
    {
        get;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, 0);
            field = value;
        }
    }

    /// <summary>Position of <see cref="Requested"/> on the <see cref="Ladder"/>.</summary>
    public int Index { get; private set; }

    /// <summary>The warp players asked for.</summary>
    public int Requested => Ladder[Index];

    /// <summary>The warp the last tick ran at (at most <see cref="Requested"/>).</summary>
    public int Effective { get; private set; } = 1;

    /// <summary>Moves the requested warp <paramref name="direction"/>'s sign rungs along the ladder (clamped). Returns the new request.</summary>
    public int Change(int direction)
    {
        Index = StepIndex(Index, direction);
        return Requested;
    }

    /// <summary>The ladder index one rung from <paramref name="index"/> in the direction of <paramref name="direction"/>'s sign, clamped to the ladder.</summary>
    public static int StepIndex(int index, int direction) => Math.Clamp(index + Math.Sign(direction), 0, Ladder.Count - 1);

    /// <summary>
    /// The highest warp on the ladder, at most <paramref name="requested"/>, whose steps fit
    /// <paramref name="budgetSeconds"/> at <paramref name="secondsPerStep"/> each. Never below 1×.
    /// An unknown cost (zero or less) affords anything.
    /// </summary>
    public static int Affordable(int requested, double secondsPerStep, double budgetSeconds)
    {
        var best = Ladder[0];
        foreach (var warp in Ladder)
        {
            if (warp > requested)
            {
                break;
            }

            if (secondsPerStep <= 0 || warp * secondsPerStep <= budgetSeconds)
            {
                best = warp;
            }
        }

        return best;
    }

    /// <summary>
    /// Runs one tick: <see cref="Effective"/> calls of <paramref name="step"/>, each of <paramref name="dt"/>.
    /// The world advances <see cref="Effective"/> × <paramref name="dt"/>. Times the steps to judge what the next tick can afford.
    /// </summary>
    public int Tick(double dt, Action<double> step)
    {
        Effective = Affordable(Requested, _secondsPerStep, BudgetSeconds);
        var start = Stopwatch.GetTimestamp();
        for (var i = 0; i < Effective; i++)
        {
            step(dt);
        }

        var cost = Stopwatch.GetElapsedTime(start).TotalSeconds / Effective;
        _secondsPerStep = _secondsPerStep <= 0 ? cost : _secondsPerStep + (cost - _secondsPerStep) * CostSmoothing;
        return Effective;
    }
}
