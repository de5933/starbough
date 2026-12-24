using System.Buffers;
using System.Net.WebSockets;
using Starbough.Hosting;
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

        var session = new PlayerSession(simulation.Host, connection.Id);
        logger.LogInformation("Client {ClientId} connected as {PlayerId}", connection.Id, session.PlayerId);
        try
        {
            // Registered with no world, so no snapshots until its hello has gone out.
            registry.Add(connection);
            await JoinAsync(connection, session, simulation.Host.DefaultWorld, simulation, ct);
            await ReceiveLoopAsync(connection, session, simulation, logger, ct);
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException)
        {
            // Client went away; nothing to do.
        }
        finally
        {
            simulation.Enqueue(session.Leave);
            registry.Remove(connection);
            connection.Abort(); // ends its send loop and fails any send still queued
            logger.LogInformation("Client {ClientId} disconnected", connection.Id);
        }
    }

    /// <summary>
    /// Moves the client's player into <paramref name="target"/> at its spawn (out of the world it was in, if any), then
    /// sends the hello for that world and only then lets that world's snapshots through, so hello always comes first.
    /// </summary>
    private static async Task JoinAsync(ClientConnection connection, PlayerSession session, HostedWorld target, SimulationHost simulation, CancellationToken ct)
    {
        var hello = new TaskCompletionSource<HelloMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        simulation.Enqueue(() =>
        {
            try
            {
                connection.World = null;
                hello.SetResult(session.Join(target));
            }
            catch (Exception ex)
            {
                hello.TrySetException(ex);
                throw;
            }
        });

        await connection.SendAsync(await hello.Task.WaitAsync(ct), ct);
        connection.World = target.Id;
    }

    private static async Task ReceiveLoopAsync(ClientConnection connection, PlayerSession session, SimulationHost simulation, ILogger logger, CancellationToken ct)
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
                    await connection.SendAsync(new PongMessage(ping.ClientTime, simulation.Host.Clock.Time), ct);
                    break;
                case JoinWorldMessage join:
                    if (simulation.Host.FindWorld(MessageMapping.Id(join.World)) is { } target)
                    {
                        logger.LogInformation("Client {ClientId} joins world {World}", connection.Id, target.Id);
                        await JoinAsync(connection, session, target, simulation, ct);
                    }

                    break;
                case not null:
                    simulation.Enqueue(() => session.Handle(message));
                    break;
            }
        }
    }
}
