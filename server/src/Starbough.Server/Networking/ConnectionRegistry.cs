using System.Collections.Concurrent;

using Starbough.Hosting;
namespace Starbough.Server.Networking;

public sealed class ConnectionRegistry(ILogger<ConnectionRegistry> logger)
{
    private readonly ConcurrentDictionary<string, ClientConnection> _connections = new();

    public int Count => _connections.Count;

    public void Add(ClientConnection connection) => _connections[connection.Id] = connection;

    public void Remove(ClientConnection connection) => _connections.TryRemove(connection.Id, out _);

    /// <summary>The ids of the worlds that have clients receiving snapshots.</summary>
    public IReadOnlySet<string> Worlds() => _connections.Values.Select(c => c.World).OfType<string>().ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// Queues <paramref name="message"/> for every client in <paramref name="world"/> (null: every client), serialised
    /// once, without waiting on any socket. A client too far behind (see <see cref="ClientConnection.MaxBacklog"/>) is
    /// dropped: its socket is aborted, which ends its session.
    /// </summary>
    public void Broadcast(ServerMessage message, string? world = null)
    {
        byte[]? payload = null;
        foreach (var connection in _connections.Values)
        {
            if (world is not null && connection.World != world)
            {
                continue;
            }

            payload ??= Protocol.Serialize(message);
            if (!connection.Post(payload))
            {
                logger.LogWarning("Dropping client {ClientId}: {Backlog} messages behind", connection.Id, connection.Backlog);
                Remove(connection);
                connection.Abort();
            }
        }
    }
}
