using System.Buffers;
using System.Net.WebSockets;
using Starbough.Server.Hosting;

namespace Starbough.Server.Networking;

public static class WebSocketEndpoint
{
    private const int MaxMessageBytes = 64 * 1024;

    public static async Task HandleAsync(
        HttpContext context,
        ConnectionRegistry registry,
        SimulationHost simulation,
        ILogger<ClientConnection> logger)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        var connection = new ClientConnection(Guid.NewGuid().ToString("N"), socket);
        var ct = context.RequestAborted;

        registry.Add(connection);
        logger.LogInformation("Client {ClientId} connected", connection.Id);
        try
        {
            await connection.SendAsync(new HelloMessage(connection.Id, simulation.Clock.TicksPerSecond, Protocol.Version), ct);
            await ReceiveLoopAsync(connection, simulation, ct);
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException)
        {
            // Client went away; nothing to do.
        }
        finally
        {
            registry.Remove(connection);
            logger.LogInformation("Client {ClientId} disconnected", connection.Id);
        }
    }

    private static async Task ReceiveLoopAsync(ClientConnection connection, SimulationHost simulation, CancellationToken ct)
    {
        var buffer = new ArrayBufferWriter<byte>();
        var chunk = new byte[4096];

        while (connection.Socket.State == WebSocketState.Open)
        {
            var result = await connection.Socket.ReceiveAsync(chunk, ct);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                await connection.Socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, ct);
                return;
            }

            buffer.Write(chunk.AsSpan(0, result.Count));
            if (buffer.WrittenCount > MaxMessageBytes)
            {
                await connection.Socket.CloseAsync(WebSocketCloseStatus.MessageTooBig, null, ct);
                return;
            }

            if (!result.EndOfMessage)
            {
                continue;
            }

            var message = Protocol.Deserialize(buffer.WrittenSpan);
            buffer.ResetWrittenCount();

            switch (message)
            {
                case PingMessage ping:
                    await connection.SendAsync(new PongMessage(ping.ClientTime, simulation.Clock.Time), ct);
                    break;
            }
        }
    }
}
