using System.Net.WebSockets;

namespace Starbough.Server.Networking;

/// <summary>One connected client. Serialises sends, since WebSocket allows one send at a time.</summary>
public sealed class ClientConnection(string id, WebSocket socket)
{
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    public string Id { get; } = id;
    public WebSocket Socket { get; } = socket;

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
