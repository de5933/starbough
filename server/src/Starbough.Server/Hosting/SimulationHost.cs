using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using Starbough.Hosting;
using Starbough.Server.Networking;
using Starbough.Simulation.Content;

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

/// <summary>
/// Runs the worlds (<see cref="WorldHost"/>) at their tick rate and sends each world's snapshots to the clients in it.
/// The worlds are only touched on the tick loop; other threads submit commands.
/// </summary>
public sealed class SimulationHost : BackgroundService
{
    private readonly ConnectionRegistry _connections;
    private readonly ILogger<SimulationHost> _logger;
    private readonly ConcurrentQueue<Action> _commands = new();

    public SimulationHost(ConnectionRegistry connections, IOptions<SimulationOptions> options, ILogger<SimulationHost> logger)
    {
        _connections = connections;
        _logger = logger;
        var o = options.Value;
        var contentRoot = string.IsNullOrEmpty(o.ContentRoot) ? FindContentRoot() : o.ContentRoot;
        Host = LoadWorlds(contentRoot, o);
        if (Host.DefaultWorld.Id != o.DefaultWorld)
        {
            _logger.LogWarning("No world '{World}'; new players join '{Default}'", o.DefaultWorld, Host.DefaultWorld.Id);
        }

        _logger.LogInformation("Loaded worlds {Worlds} from {ContentRoot}; default '{Default}'", string.Join(", ", Host.Worlds.Select(w => w.Id)), contentRoot, Host.DefaultWorld.Id);
    }

    /// <summary>The worlds. Touch only on the tick thread, apart from <see cref="WorldHost.FindWorld"/> and names.</summary>
    public WorldHost Host { get; }

    /// <summary>Runs <paramref name="command"/> on the tick thread before the next step.</summary>
    public void Enqueue(Action command) => _commands.Enqueue(command);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Host.Clock.TickDuration));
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

                Host.Tick();
                if (Host.SnapshotDue && _connections.Count > 0)
                {
                    foreach (var id in _connections.Worlds())
                    {
                        if (Host.FindWorld(id) is { } world)
                        {
                            // Queued, never awaited: a client that stops reading must not stall the tick (ClientConnection).
                            _connections.Broadcast(Host.Snapshot(world), id);
                        }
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
            Host.Dispose();
        }
    }

    private static WorldHost LoadWorlds(string contentRoot, SimulationOptions o)
    {
        const string suffix = ".system.json";
        var folder = Path.Combine(contentRoot, o.SystemsFolder);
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

        // Read and build every world now, so that broken content stops the server at once rather than the first visitor.
        var worlds = new List<HostedWorld>();
        foreach (var file in Directory.EnumerateFiles(folder, "*" + suffix))
        {
            var name = Path.GetFileName(file);
            var id = name[..^suffix.Length];
            try
            {
                var world = new HostedWorld(id, SystemDefinition.Load(file), Model);
                _ = world.World;
                worlds.Add(world);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException)
            {
                throw new InvalidDataException($"World '{id}' ({name}) failed to load: {ex.Message}", ex);
            }
        }

        if (worlds.Count == 0)
        {
            throw new InvalidDataException($"No {suffix} files in {folder}");
        }

        return new WorldHost(worlds, o.DefaultWorld, o.TickRate, o.SnapshotRate, o.WarpBudget);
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
