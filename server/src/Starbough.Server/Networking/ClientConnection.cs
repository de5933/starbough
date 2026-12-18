using System.Net.WebSockets;

namespace Starbough.Server.Networking;

/// <summary>One connected client. Serialises sends, since WebSocket allows one send at a time.</summary>
public sealed class ClientConnection(string id, WebSocket socket)
{
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private string? _world;

    public string Id { get; } = id;
    public WebSocket Socket { get; } = socket;

    /// <summary>The world whose snapshots this client gets; null while (re)joining, before its hello has gone out.</summary>
    public string? World
    {
        get => Volatile.Read(ref _world);
        set => Volatile.Write(ref _world, value);
    }

    public async Task SendAsync(ServerMessage message, CancellationToken cancellationToken)
    {
        var payload = Protocol.Serialize(message);
        await _sendLock.WaitAsync(cancellationToken);
        try
        {
            if (Socket.State == WebSocketState.Open)
            {
                await Socket.SendAsync(payload, WebSocketMessageType.Text, endOfMessage: true, cancellationToken);
            }
        }
        finally
        {
            _sendLock.Release();
        }
    }
}
