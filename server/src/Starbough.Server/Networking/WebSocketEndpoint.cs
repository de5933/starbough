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

        var session = new Session($"player-{connection.Id[..8]}");
        logger.LogInformation("Client {ClientId} connected as {PlayerId}", connection.Id, session.PlayerId);
        try
        {
            // Registered with no world, so no snapshots until its hello has gone out.
            registry.Add(connection);
            await JoinAsync(connection, session, simulation.DefaultWorld, simulation, ct);
            await ReceiveLoopAsync(connection, session, simulation, logger, ct);
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException)
        {
            // Client went away; nothing to do.
        }
        finally
        {
            simulation.Enqueue(() => session.World?.World.Remove(session.PlayerId));
            registry.Remove(connection);
            connection.Abort(); // ends its send loop and fails any send still queued
            logger.LogInformation("Client {ClientId} disconnected", connection.Id);
        }
    }

    /// <summary>
    /// Moves the client's player into <paramref name="target"/> at its spawn (out of the world it was in, if any), then
    /// sends the hello for that world and only then lets that world's snapshots through, so hello always comes first.
    /// </summary>
    private static async Task JoinAsync(ClientConnection connection, Session session, HostedWorld target, SimulationHost simulation, CancellationToken ct)
    {
        var hello = new TaskCompletionSource<HelloMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        simulation.Enqueue(() =>
        {
            try
            {
                connection.World = null;
                session.World?.World.Remove(session.PlayerId);
                session.World = null;
                target.World.AddPlayer(session.PlayerId);
                session.World = target;
                hello.SetResult(Hello(connection.Id, session.PlayerId, target, simulation));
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

    private static async Task ReceiveLoopAsync(ClientConnection connection, Session session, SimulationHost simulation, ILogger logger, CancellationToken ct)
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
                    var teleports = input.Teleport;
                    simulation.Enqueue(() => session.World?.World.SetInput(session.PlayerId, command, viewFrame, teleports));
                    break;
                case TimeWarpMessage warp:
                    // Untrusted: only the sign counts, one rung per message, clamped to the ladder. Warp is per world.
                    var step = Math.Sign(warp.Step);
                    simulation.Enqueue(() => session.World?.Warp.Change(step));
                    break;
                case JoinWorldMessage join when simulation.FindWorld(MessageMapping.Id(join.World)) is { } target:
                    logger.LogInformation("Client {ClientId} joins world {World}", connection.Id, target.Id);
                    await JoinAsync(connection, session, target, simulation, ct);
                    break;
                case TravelMessage travel when MessageMapping.Id(travel.Point) is { } point:
                    simulation.Enqueue(() => session.World?.World.Teleport(session.PlayerId, point));
                    break;
                case SetCourseMessage course when MessageMapping.Id(course.Station) is { } station:
                    simulation.Enqueue(() => session.World?.World.SetCourse(session.PlayerId, station));
                    break;
                case ResumeMessage resume when MessageMapping.ToResume(resume) is { } spot:
                    simulation.Enqueue(() => session.World?.World.Resume(session.PlayerId, spot.Frame, spot.Position, spot.Orientation, spot.Facing));
                    break;
            }
        }
    }

    /// <summary>Built on the tick thread.</summary>
    private static HelloMessage Hello(string clientId, string playerId, HostedWorld hosted, SimulationHost simulation)
    {
        var world = hosted.World;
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
                    entry?.Body is { } body ? MessageMapping.ToMessage(body) : null,
                    entry?.Autopilot?.Stations.Select(d => new StationInfo(d.Frame, d.Name)).ToList());
            })
            .ToList();
        var s = world.Settings;
        return new HelloMessage(
            clientId,
            simulation.Clock.TicksPerSecond,
            Protocol.Version,
            playerId,
            new SystemInfo(world.System.Name, frames),
            new PlayerInfo(world.SpawnFrame.Id, s.Height, s.Radius, s.EyeOffset, MessageMapping.Wire(world.SpawnPoint.Forward)),
            hosted.Id,
            simulation.Worlds.Select(w => new WorldInfo(w.Id, w.Name)).ToList(),
            world.TravelPoints.Select(MessageMapping.ToMessage).ToList());
    }

    /// <summary>A client's player and the world it is in. <see cref="World"/> is read and written on the tick thread only.</summary>
    private sealed class Session(string playerId)
    {
        public string PlayerId { get; } = playerId;
        public HostedWorld? World { get; set; }
    }
}
