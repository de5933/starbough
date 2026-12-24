using System.Net.WebSockets;
using Microsoft.Extensions.Logging.Abstractions;
using Starbough.Hosting;
using Starbough.Server.Networking;

namespace Starbough.Server.Tests;

/// <summary>
/// A client that stops reading (a frozen tab) must not stall the world: sends are queued per client, and one that
/// falls too far behind is dropped.
/// </summary>
public class ClientConnectionTests
{
    /// <summary>An open socket whose sends never finish until it is aborted, as when the far end stops reading.</summary>
    private sealed class StuckSocket : WebSocket
    {
        private readonly TaskCompletionSource _aborted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private WebSocketState _state = WebSocketState.Open;
        public int Sends;

        public override WebSocketCloseStatus? CloseStatus => null;
        public override string? CloseStatusDescription => null;
        public override WebSocketState State => _state;
        public override string? SubProtocol => null;

        public override void Abort()
        {
            _state = WebSocketState.Aborted;
            _aborted.TrySetException(new WebSocketException("aborted"));
        }

        public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Sends);
            return _aborted.Task;
        }

        public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) => Task.CompletedTask;
        public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) => Task.CompletedTask;
        public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken) => new TaskCompletionSource<WebSocketReceiveResult>().Task;
        public override void Dispose() { }
    }

    private static readonly ServerMessage Pong = new PongMessage(1, 2);

    [Fact]
    public void Posting_never_waits_on_the_socket_and_refuses_past_the_backlog()
    {
        var socket = new StuckSocket();
        var connection = new ClientConnection("c", socket);
        var payload = Protocol.Serialize(Pong);
        for (var i = 0; i < ClientConnection.MaxBacklog; i++)
        {
            Assert.True(connection.Post(payload));
        }

        Assert.False(connection.Post(payload));
    }

    [Fact]
    public async Task Broadcast_drops_a_client_that_falls_behind_and_aborts_it_without_stalling()
    {
        var registry = new ConnectionRegistry(NullLogger<ConnectionRegistry>.Instance);
        var stuck = new StuckSocket();
        var connection = new ClientConnection("c", stuck) { World = "w" };
        registry.Add(connection);

        var queued = connection.SendAsync(Pong, CancellationToken.None); // like a hello, waiting behind the stuck send
        for (var i = 0; i <= ClientConnection.MaxBacklog; i++)
        {
            registry.Broadcast(Pong, "w"); // returns at once each time
        }

        Assert.Equal(0, registry.Count);
        Assert.Equal(WebSocketState.Aborted, stuck.State);
        await Assert.ThrowsAnyAsync<Exception>(() => queued.WaitAsync(TimeSpan.FromSeconds(5)));
    }
}
