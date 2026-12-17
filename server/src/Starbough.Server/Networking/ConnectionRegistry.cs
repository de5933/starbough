using System.Collections.Concurrent;

namespace Starbough.Server.Networking;

public sealed class ConnectionRegistry(ILogger<ConnectionRegistry> logger)
{
    private readonly ConcurrentDictionary<string, ClientConnection> _connections = new();

    public int Count => _connections.Count;

    public void Add(ClientConnection connection) => _connections[connection.Id] = connection;

    public void Remove(ClientConnection connection) => _connections.TryRemove(connection.Id, out _);

    public async Task BroadcastAsync(ServerMessage message, CancellationToken cancellationToken)
    {
        foreach (var connection in _connections.Values)
        {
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
