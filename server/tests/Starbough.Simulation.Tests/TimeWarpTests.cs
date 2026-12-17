using Starbough.Simulation.Characters;
using Starbough.Simulation.Content;
using Starbough.Simulation.World;

namespace Starbough.Simulation.Tests;

public class TimeWarpTests
{
    private const double Dt = 1.0 / 60;

    [Fact]
    public void Starts_at_one_and_steps_along_the_ladder_clamped_at_both_ends()
    {
        var warp = new TimeWarp(1);
        Assert.Equal(1, warp.Requested);
        Assert.Equal(1, warp.Change(-1));

        var seen = new List<int>();
        for (var i = 0; i < TimeWarp.Ladder.Count + 3; i++)
        {
            seen.Add(warp.Change(+1));
        }

        Assert.Equal([2, 5, 10, 20, 50, 100, 100, 100, 100, 100], seen);
        Assert.Equal(50, warp.Change(-1));
    }

    [Theory]
    [InlineData(0, 1000, 1)]
    [InlineData(3, 1000, 4)]
    [InlineData(3, -7, 2)]
    [InlineData(6, 1, 6)]
    [InlineData(0, 0, 0)]
    public void Only_the_sign_of_an_untrusted_step_counts(int index, int direction, int expected)
    {
        Assert.Equal(expected, TimeWarp.StepIndex(index, direction));
    }

    [Theory]
    [InlineData(100, 0.0, 1.0, 100)]       // cost unknown yet: run what was asked
    [InlineData(100, 0.001, 0.008, 5)]     // 8 steps fit; the highest rung ≤ 8 is 5
    [InlineData(10, 0.0001, 0.008, 10)]    // cheap: the request fits
    [InlineData(20, 0.0004, 0.008, 20)]    // exactly at the budget
    [InlineData(100, 1.0, 0.008, 1)]       // hopeless: never below 1×
    public void Affordable_warp_is_the_highest_rung_within_request_and_budget(int requested, double cost, double budget, int expected)
    {
        Assert.Equal(expected, TimeWarp.Affordable(requested, cost, budget));
    }

    [Fact]
    public void A_tick_runs_warp_fixed_size_steps()
    {
        var warp = new TimeWarp(1);
        warp.Change(+1);
        warp.Change(+1); // 5×
        var steps = new List<double>();

        Assert.Equal(5, warp.Tick(Dt, steps.Add));
        Assert.Equal(Enumerable.Repeat(Dt, 5), steps);
        Assert.Equal(5, warp.Effective);
    }

    [Fact]
    public void Warp_is_capped_when_steps_overrun_the_budget()
    {
        var warp = new TimeWarp(0.004);
        warp.Tick(Dt, _ => Thread.Sleep(2)); // learns the cost at 1×: at least 2 ms a step, so at most 2 fit in 4 ms
        for (var i = 0; i < 6; i++)
        {
            warp.Change(+1); // 100×
        }

        var steps = warp.Tick(Dt, _ => Thread.Sleep(2));

        Assert.InRange(steps, 1, 2);
        Assert.Equal(steps, warp.Effective);
        Assert.Equal(100, warp.Requested);
    }

    [Fact]
    public void Warped_world_advances_warp_times_dt_per_tick_and_matches_the_unwarped_run()
    {
        using var warped = CreateWorld();
        using var plain = CreateWorld();
        var warp = new TimeWarp(1000); // budget never binds
        warp.Change(+1);
        warp.Change(+1);
        warp.Change(+1); // 10×

        // A player lifting off the deck on RCS thrust drifts across the rotating ring.
        var input = CharacterInput.None with { Up = 1, Right = 0.5, Thrust = 15, View = warped.SpawnPoint.Forward };
        foreach (var world in new[] { warped, plain })
        {
            world.AddPlayer("p");
            world.SetInput("p", input);
        }

        const int Ticks = 18; // 3 s of world time at 10×
        for (var i = 0; i < Ticks; i++)
        {
            var before = warped.Time;
            warp.Tick(Dt, warped.Step);
            Assert.Equal(before + 10 * Dt, warped.Time, 9);
        }

        for (var i = 0; i < Ticks * 10; i++)
        {
            plain.Step(Dt);
        }

        Assert.Equal(plain.Time, warped.Time, 9);
        var a = warped.Snapshot().Single(e => e.Id == "p");
        var b = plain.Snapshot().Single(e => e.Id == "p");
        Assert.True((a.Position - b.Position).Length < 1e-6, $"warped {a.Position} vs plain {b.Position}");
        Assert.True((a.Velocity - b.Velocity).Length < 1e-6);
        Assert.True((a.Position - plain.SpawnPoint.Position).Length > 1, "the player should have drifted");
    }

    private static GameWorld CreateWorld()
    {
        var root = ContentPaths.Root();
        var system = SystemDefinition.Load(Path.Combine(root, "systems", "sample.system.json"));
        return new GameWorld(system, model => ModelLayout.Load(Path.Combine(root, model)), seed: 1);
    }
}
