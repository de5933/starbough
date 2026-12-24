using Starbough.Simulation;
using Starbough.Simulation.Content;
using Starbough.Simulation.World;

namespace Starbough.Hosting;

/// <summary>
/// One world a host runs: a star system with its own clock (<see cref="GameWorld.Time"/>) and time warp. The world
/// itself is built, its models loaded, when <see cref="World"/> is first read; until then only its clock runs.
/// </summary>
public sealed class HostedWorld(string id, SystemDefinition system, Func<string, ModelLayout> loadModel) : IDisposable
{
    private GameWorld? _world;
    private double _time;

    /// <summary>The system file's name stem, e.g. <c>nova-reach</c>.</summary>
    public string Id { get; } = id;

    public SystemDefinition System { get; } = system;

    public string Name => System.Name;

    /// <summary>The world, built on first use, at the time its clock has reached.</summary>
    public GameWorld World => _world ??= new GameWorld(System, loadModel, startTime: _time);

    /// <summary>This world's time warp. Its budget is set by the host each tick.</summary>
    public TimeWarp Warp { get; } = new(1);

    /// <summary>Whether anyone is in the world, so that its physics has to run.</summary>
    public bool Active => _world is { PlayerCount: > 0 };

    /// <summary>Lets <paramref name="dt"/> seconds of world time pass with nobody there.</summary>
    public void Idle(double dt)
    {
        if (_world is null)
        {
            _time += dt;
        }
        else
        {
            _world.Idle(dt);
        }
    }

    public void Dispose() => _world?.Dispose();
}

/// <summary>
/// Every world, whoever hosts them (the WebSocket server, or the browser itself): ticks them and makes their snapshots.
/// Worlds with players step physics (as many steps as their warp affords, sharing the tick's warp budget); a world
/// nobody is in only advances its clock, at its requested warp, so it costs nothing. Single-threaded.
/// </summary>
public sealed class WorldHost : IDisposable
{
    private readonly int _ticksPerSnapshot;
    private readonly double _warpBudget;

    /// <param name="defaultWorld">The world new players join. If there is no such world, the first in menu order.</param>
    /// <param name="warpBudget">Share of each tick's wall-clock time that time-warped steps may use, shared by the worlds with players; past it the warp is capped.</param>
    public WorldHost(IEnumerable<HostedWorld> worlds, string? defaultWorld, int tickRate = 60, int snapshotRate = 30, double warpBudget = 0.5)
    {
        Clock = new SimulationClock(tickRate);
        _warpBudget = Clock.TickDuration * Math.Clamp(warpBudget, 0.05, 0.9);
        _ticksPerSnapshot = Math.Max(1, tickRate / Math.Max(1, snapshotRate));
        Worlds = worlds.OrderBy(w => w.System.Order ?? int.MaxValue).ThenBy(w => w.Id, StringComparer.Ordinal).ToList();
        if (Worlds.Count == 0)
        {
            throw new ArgumentException("No worlds", nameof(worlds));
        }

        DefaultWorld = FindWorld(defaultWorld) ?? Worlds[0];
    }

    /// <summary>Real (wall-clock) ticks. World time is each <see cref="GameWorld.Time"/>, which runs faster under warp.</summary>
    public SimulationClock Clock { get; }

    /// <summary>Every world, in menu order: by the system's <c>order</c> (unordered last), then id.</summary>
    public IReadOnlyList<HostedWorld> Worlds { get; }

    /// <summary>Where new players start.</summary>
    public HostedWorld DefaultWorld { get; }

    /// <summary>Whether snapshots are to be sent after the latest tick.</summary>
    public bool SnapshotDue => Clock.Tick % _ticksPerSnapshot == 0;

    public HostedWorld? FindWorld(string? id) => Worlds.FirstOrDefault(w => w.Id == id);

    /// <summary>One tick of every world. Warp runs more fixed-size steps per tick; it never lengthens the step.</summary>
    public void Tick()
    {
        var active = Worlds.Count(w => w.Active);
        foreach (var w in Worlds)
        {
            if (w.Active)
            {
                w.Warp.BudgetSeconds = _warpBudget / active;
                w.Warp.Tick(Clock.TickDuration, w.World.Step);
            }
            else
            {
                w.Idle(Clock.TickDuration * w.Warp.Requested);
            }
        }

        Clock.Advance();
    }

    public SnapshotMessage Snapshot(HostedWorld w) => new(
        Clock.Tick,
        w.World.Time,
        w.Warp.Effective,
        w.Warp.Requested,
        w.World.FramePoses().Select(MessageMapping.ToMessage).ToList(),
        w.World.Snapshot().Select(MessageMapping.ToMessage).ToList(),
        w.World.DoorStates().Select(d => new DoorMessage(d.Id, d.Frame, d.Open)).ToList(),
        w.World.Autopilots().Select(MessageMapping.ToMessage).ToList());

    public void Dispose()
    {
        foreach (var w in Worlds)
        {
            w.Dispose();
        }
    }
}
