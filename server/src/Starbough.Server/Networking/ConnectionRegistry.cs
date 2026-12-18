using System.Collections.Concurrent;

namespace Starbough.Server.Networking;

public sealed class ConnectionRegistry(ILogger<ConnectionRegistry> logger)
{
    private readonly ConcurrentDictionary<string, ClientConnection> _connections = new();

    public int Count => _connections.Count;

    public void Add(ClientConnection connection) => _connections[connection.Id] = connection;

    public void Remove(ClientConnection connection) => _connections.TryRemove(connection.Id, out _);

    /// <summary>The ids of the worlds that have clients receiving snapshots.</summary>
    public IReadOnlySet<string> Worlds() => _connections.Values.Select(c => c.World).OfType<string>().ToHashSet(StringComparer.Ordinal);

    public Task BroadcastAsync(ServerMessage message, CancellationToken cancellationToken) => BroadcastAsync(message, null, cancellationToken);

    /// <summary>Sends <paramref name="message"/> to every client in <paramref name="world"/> (null: every client).</summary>
    public async Task BroadcastAsync(ServerMessage message, string? world, CancellationToken cancellationToken)
    {
        foreach (var connection in _connections.Values)
        {
            if (world is not null && connection.World != world)
            {
                continue;
            }

            try
            {
                await connection.SendAsync(message, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "Dropping client {ClientId} after failed send", connection.Id);
                Remove(connection);
            }
        }
    }
}
