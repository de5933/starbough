using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using Starbough.Server.Networking;
using Starbough.Simulation;
using Starbough.Simulation.Content;
using Starbough.Simulation.World;

namespace Starbough.Server.Hosting;

public sealed class SimulationOptions
{
    public int TickRate { get; set; } = 60;
    public int SnapshotRate { get; set; } = 30;

    /// <summary>Path to the shared content folder. Empty: search upward from the app and working directories.</summary>
    public string ContentRoot { get; set; } = "";

    /// <summary>Folder of system files, relative to the content root. Every <c>*.system.json</c> in it is a world, its id the file name stem.</summary>
    public string SystemsFolder { get; set; } = "systems";

    /// <summary>The world new connections join. If there is no such world, the first in menu order (with a warning).</summary>
    public string DefaultWorld { get; set; } = "nova-reach";

    /// <summary>Share of each tick's wall-clock time that time-warped steps may use, shared by the worlds with players; past it the warp is capped.</summary>
    public double WarpBudget { get; set; } = 0.5;
}

/// <summary>One world the server hosts: a star system with its own clock (<see cref="GameWorld.Time"/>) and time warp.</summary>
public sealed class HostedWorld(string id, GameWorld world, TimeWarp warp)
{
    /// <summary>The system file's name stem, e.g. <c>nova-reach</c>.</summary>
    public string Id { get; } = id;

    /// <summary>The world. Read only immutable parts (system, spawn, settings, travel points) off the tick thread.</summary>
    public GameWorld World { get; } = world;

    /// <summary>This world's time warp. Touch only on the tick thread.</summary>
    public TimeWarp Warp { get; } = warp;

    public string Name => World.Name;
}

/// <summary>
/// Runs the authoritative fixed-tick simulation of every world and sends each world's snapshots to the clients in it.
/// Worlds with players step physics (as many steps as their warp affords, sharing the tick's warp budget); a world
/// nobody is in only advances its clock (<see cref="GameWorld.Idle"/>), at its requested warp, so it costs nothing.
/// The worlds are only touched on the tick loop; other threads submit commands.
/// </summary>
public sealed class SimulationHost : BackgroundService
{
    private readonly ConnectionRegistry _connections;
    private readonly ILogger<SimulationHost> _logger;
    private readonly int _ticksPerSnapshot;
    private readonly double _warpBudget;
    private readonly ConcurrentQueue<Action> _commands = new();

    public SimulationHost(ConnectionRegistry connections, IOptions<SimulationOptions> options, ILogger<SimulationHost> logger)
    {
        _connections = connections;
        _logger = logger;
        var o = options.Value;
        Clock = new SimulationClock(o.TickRate);
        _warpBudget = Clock.TickDuration * Math.Clamp(o.WarpBudget, 0.05, 0.9);
        _ticksPerSnapshot = Math.Max(1, o.TickRate / Math.Max(1, o.SnapshotRate));

        var contentRoot = string.IsNullOrEmpty(o.ContentRoot) ? FindContentRoot() : o.ContentRoot;
        Worlds = LoadWorlds(contentRoot, o.SystemsFolder);
        DefaultWorld = FindWorld(o.DefaultWorld) ?? Worlds[0];
        if (DefaultWorld.Id != o.DefaultWorld)
        {
            _logger.LogWarning("No world '{World}'; new players join '{Default}'", o.DefaultWorld, DefaultWorld.Id);
        }

        _logger.LogInformation("Loaded worlds {Worlds} from {ContentRoot}; default '{Default}'", string.Join(", ", Worlds.Select(w => w.Id)), contentRoot, DefaultWorld.Id);
    }

    /// <summary>Real (wall-clock) server ticks. World time is each <see cref="GameWorld.Time"/>, which runs faster under warp.</summary>
    public SimulationClock Clock { get; }

    /// <summary>Every world, in menu order: by the system's <c>order</c> (unordered last), then id.</summary>
    public IReadOnlyList<HostedWorld> Worlds { get; }

    /// <summary>Where new connections start.</summary>
    public HostedWorld DefaultWorld { get; }

    public HostedWorld? FindWorld(string? id) => Worlds.FirstOrDefault(w => w.Id == id);

    /// <summary>Runs <paramref name="command"/> on the tick thread before the next step.</summary>
    public void Enqueue(Action command) => _commands.Enqueue(command);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Clock.TickDuration));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                while (_commands.TryDequeue(out var command))
                {
                    try
                    {
                        command();
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "World command failed");
                    }
                }

                Step();
                Clock.Advance();

                if (Clock.Tick % _ticksPerSnapshot == 0 && _connections.Count > 0)
                {
                    foreach (var id in _connections.Worlds())
                    {
                        if (FindWorld(id) is not { } w)
                        {
                            continue;
                        }

                        var frames = w.World.FramePoses().Select(MessageMapping.ToMessage).ToList();
                        var entities = w.World.Snapshot().Select(MessageMapping.ToMessage).ToList();
                        // Queued, never awaited: a client that stops reading must not stall the tick (ClientConnection).
                        var doors = w.World.DoorStates().Select(d => new DoorMessage(d.Id, d.Frame, d.Open)).ToList();
                        var autopilots = w.World.Autopilots().Select(MessageMapping.ToMessage).ToList();
                        _connections.Broadcast(new SnapshotMessage(Clock.Tick, w.World.Time, w.Warp.Effective, w.Warp.Requested, frames, entities, doors, autopilots), id);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
        finally
        {
            foreach (var w in Worlds)
            {
                w.World.Dispose();
            }
        }
    }

    /// <summary>One tick of every world. Warp runs more fixed-size steps per tick; it never lengthens the step.</summary>
    private void Step()
    {
        var active = Worlds.Where(w => w.World.PlayerCount > 0).ToList();
        foreach (var w in Worlds)
        {
            if (active.Contains(w))
            {
                w.Warp.BudgetSeconds = _warpBudget / active.Count;
                w.Warp.Tick(Clock.TickDuration, w.World.Step);
            }
            else
            {
                w.World.Idle(Clock.TickDuration * w.Warp.Requested);
            }
        }
    }

    private List<HostedWorld> LoadWorlds(string contentRoot, string folder)
    {
        const string suffix = ".system.json";
        var models = new Dictionary<string, ModelLayout>(StringComparer.OrdinalIgnoreCase);
        ModelLayout Model(string path)
        {
            var full = Path.GetFullPath(Path.Combine(contentRoot, path));
            if (!models.TryGetValue(full, out var layout))
            {
                models[full] = layout = ModelLayout.Load(full);
            }

            return layout;
        }

        var worlds = new List<(HostedWorld World, int? Order)>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(contentRoot, folder), "*" + suffix))
        {
            var name = Path.GetFileName(file);
            var id = name[..^suffix.Length];
            try
            {
                var system = SystemDefinition.Load(file);
                worlds.Add((new HostedWorld(id, new GameWorld(system, Model), new TimeWarp(_warpBudget)), system.Order));
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException)
            {
                throw new InvalidDataException($"World '{id}' ({name}) failed to load: {ex.Message}", ex);
            }
        }

        if (worlds.Count == 0)
        {
            throw new InvalidDataException($"No {suffix} files in {Path.Combine(contentRoot, folder)}");
        }

        return worlds.OrderBy(w => w.Order ?? int.MaxValue).ThenBy(w => w.World.Id, StringComparer.Ordinal).Select(w => w.World).ToList();
    }

    private static string FindContentRoot()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, "content");
                if (Directory.Exists(Path.Combine(candidate, "systems")))
                {
                    return candidate;
                }
            }
        }

        throw new DirectoryNotFoundException("Could not find the content folder; set Simulation:ContentRoot");
    }
}
