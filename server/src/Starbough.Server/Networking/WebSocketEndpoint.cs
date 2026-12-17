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

        var playerId = $"player-{connection.Id[..8]}";
        simulation.Enqueue(world => world.AddPlayer(playerId));
        logger.LogInformation("Client {ClientId} connected as {PlayerId}", connection.Id, playerId);
        try
        {
            // Hello first, then join the snapshot broadcast, so hello is always the first message.
            await connection.SendAsync(Hello(connection.Id, playerId, simulation), ct);
            registry.Add(connection);
            await ReceiveLoopAsync(connection, playerId, simulation, ct);
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException)
        {
            // Client went away; nothing to do.
        }
        finally
        {
            simulation.Enqueue(world => world.Remove(playerId));
            registry.Remove(connection);
            logger.LogInformation("Client {ClientId} disconnected", connection.Id);
        }
    }

    private static async Task ReceiveLoopAsync(ClientConnection connection, string playerId, SimulationHost simulation, CancellationToken ct)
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
                case InputMessage input:
                    var command = MessageMapping.ToInput(input);
                    var viewFrame = MessageMapping.ViewFrame(input);
                    simulation.Enqueue(world => world.SetInput(playerId, command, viewFrame));
                    break;
                case TimeWarpMessage warp:
                    // Untrusted: only the sign counts, one rung per message, clamped to the ladder.
                    var step = Math.Sign(warp.Step);
                    simulation.Enqueue(_ => simulation.Warp.Change(step));
                    break;
            }
        }
    }

    private static HelloMessage Hello(string clientId, string playerId, SimulationHost simulation)
    {
        var world = simulation.World;
        var frames = world.System.Frames.Frames
            .OrderBy(f => f.Depth)
            .Select(f =>
            {
                var entry = world.System.Entries.GetValueOrDefault(f.Id);
                return new FrameInfo(
                    f.Id,
                    f.Parent?.Id,
                    MessageMapping.Wire(f.SampleMotion(0).AngularVelocity),
                    entry?.Model,
                    entry?.Body is { } body ? MessageMapping.ToMessage(body) : null);
            })
            .ToList();
        var s = world.Settings;
        return new HelloMessage(
            clientId,
            simulation.Clock.TicksPerSecond,
            Protocol.Version,
            playerId,
            new SystemInfo(world.System.Name, frames),
            new PlayerInfo(world.SpawnFrame.Id, s.Height, s.Radius, s.EyeOffset, MessageMapping.Wire(world.SpawnPoint.Forward)));
    }
}
