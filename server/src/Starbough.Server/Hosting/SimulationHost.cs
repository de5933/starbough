using Starbough.Server.Networking;
using Starbough.Simulation;

namespace Starbough.Server.Hosting;

public sealed class SimulationOptions
{
    public int TickRate { get; set; } = 60;
    public int SnapshotRate { get; set; } = 20;
}

/// <summary>
/// Runs the authoritative fixed-tick simulation and broadcasts snapshots.
/// Simulation logic itself lives in Starbough.Simulation, free of transport concerns.
/// </summary>
public sealed class SimulationHost : BackgroundService
{
    private readonly ConnectionRegistry _connections;
    private readonly int _ticksPerSnapshot;

    public SimulationHost(ConnectionRegistry connections, Microsoft.Extensions.Options.IOptions<SimulationOptions> options)
    {
        _connections = connections;
        var o = options.Value;
        Clock = new SimulationClock(o.TickRate);
        _ticksPerSnapshot = Math.Max(1, o.TickRate / Math.Max(1, o.SnapshotRate));
    }

    public SimulationClock Clock { get; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Clock.TickDuration));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                Clock.Advance();

                if (Clock.Tick % _ticksPerSnapshot == 0 && _connections.Count > 0)
                {
                    await _connections.BroadcastAsync(new SnapshotMessage(Clock.Tick, Clock.Time), stoppingToken);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
    }
}
