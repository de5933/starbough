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

    /// <summary>System file, relative to the content root.</summary>
    public string SystemFile { get; set; } = "systems/sample.system.json";
}

/// <summary>
/// Runs the authoritative fixed-tick simulation and broadcasts snapshots.
/// The world is only touched on the tick loop; other threads submit commands.
/// </summary>
public sealed class SimulationHost : BackgroundService
{
    private readonly ConnectionRegistry _connections;
    private readonly ILogger<SimulationHost> _logger;
    private readonly int _ticksPerSnapshot;
    private readonly ConcurrentQueue<Action<GameWorld>> _commands = new();

    public SimulationHost(ConnectionRegistry connections, IOptions<SimulationOptions> options, ILogger<SimulationHost> logger)
    {
        _connections = connections;
        _logger = logger;
        var o = options.Value;
        Clock = new SimulationClock(o.TickRate);
        _ticksPerSnapshot = Math.Max(1, o.TickRate / Math.Max(1, o.SnapshotRate));

        var contentRoot = string.IsNullOrEmpty(o.ContentRoot) ? FindContentRoot() : o.ContentRoot;
        var system = SystemDefinition.Load(Path.Combine(contentRoot, o.SystemFile));
        World = new GameWorld(system, model => ModelLayout.Load(Path.Combine(contentRoot, model)));
        _logger.LogInformation("Loaded system '{System}' from {ContentRoot}", system.Name, contentRoot);
    }

    public SimulationClock Clock { get; }

    /// <summary>The world. Read only immutable parts (system, spawn, settings) off the tick thread.</summary>
    public GameWorld World { get; }

    /// <summary>Runs <paramref name="command"/> on the tick thread before the next step.</summary>
    public void Enqueue(Action<GameWorld> command) => _commands.Enqueue(command);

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
                        command(World);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "World command failed");
                    }
                }

                World.Step(Clock.TickDuration);
                Clock.Advance();

                if (Clock.Tick % _ticksPerSnapshot == 0 && _connections.Count > 0)
                {
                    var frames = World.FramePoses().Select(MessageMapping.ToMessage).ToList();
                    var entities = World.Snapshot().Select(MessageMapping.ToMessage).ToList();
                    await _connections.BroadcastAsync(new SnapshotMessage(Clock.Tick, World.Time, frames, entities), stoppingToken);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
        finally
        {
            World.Dispose();
        }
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
