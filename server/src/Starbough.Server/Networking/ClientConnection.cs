using System.Net.WebSockets;
using System.Threading.Channels;

using Starbough.Hosting;
namespace Starbough.Server.Networking;

/// <summary>
/// One connected client. Everything sent to it goes through its own queue, which one loop drains onto the socket
/// (WebSocket allows one send at a time), in order. The simulation only queues: a client that stops reading (a
/// frozen tab, a dead link) fills its own queue, never stalls the world's tick for everyone else.
/// </summary>
public sealed class ClientConnection(string id, WebSocket socket)
{
    /// <summary>
    /// Most messages a client may have waiting before it is dropped as not keeping up: a few seconds of snapshots.
    /// </summary>
    public const int MaxBacklog = 64;

    private readonly Channel<(byte[] Payload, TaskCompletionSource? Sent)> _outbox =
        Channel.CreateUnbounded<(byte[], TaskCompletionSource?)>(new UnboundedChannelOptions { SingleReader = true });

    private int _backlog;
    private int _pumping;
    private string? _world;

    public string Id { get; } = id;
    public WebSocket Socket { get; } = socket;

    /// <summary>Messages queued and not yet on the socket.</summary>
    public int Backlog => Volatile.Read(ref _backlog);

    /// <summary>The world whose snapshots this client gets; null while (re)joining, before its hello has gone out.</summary>
    public string? World
    {
        get => Volatile.Read(ref _world);
        set => Volatile.Write(ref _world, value);
    }

    /// <summary>
    /// Queues an already serialised message without waiting. False if the client already has
    /// <see cref="MaxBacklog"/> messages waiting (nothing is queued): the caller should drop it (<see cref="Abort"/>).
    /// </summary>
    public bool Post(byte[] payload)
    {
        if (Interlocked.Increment(ref _backlog) > MaxBacklog)
        {
            Interlocked.Decrement(ref _backlog);
            return false;
        }

        if (!_outbox.Writer.TryWrite((payload, null)))
        {
            Interlocked.Decrement(ref _backlog); // closed: the connection is going
            return true;
        }

        EnsurePump();
        return true;
    }

    /// <summary>Queues <paramref name="message"/> (whatever the backlog) and completes once it is on the socket.</summary>
    public Task SendAsync(ServerMessage message, CancellationToken cancellationToken)
    {
        var sent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Interlocked.Increment(ref _backlog);
        if (!_outbox.Writer.TryWrite((Protocol.Serialize(message), sent)))
        {
            Interlocked.Decrement(ref _backlog);
            return Task.FromException(new WebSocketException("The connection is closed"));
        }

        EnsurePump();
        return sent.Task.WaitAsync(cancellationToken);
    }

    /// <summary>Closes the queue and aborts the socket, failing any send still waiting; the receive loop then ends.</summary>
    public void Abort()
    {
        _outbox.Writer.TryComplete();
        try
        {
            Socket.Abort();
        }
        catch (ObjectDisposedException)
        {
        }

        while (_outbox.Reader.TryRead(out var item))
        {
            Interlocked.Decrement(ref _backlog);
            item.Sent?.TrySetException(new WebSocketException("The connection was dropped"));
        }
    }

    private void EnsurePump()
    {
        if (Interlocked.CompareExchange(ref _pumping, 1, 0) == 0)
        {
            _ = Task.Run(PumpAsync);
        }
    }

    private async Task PumpAsync()
    {
        await foreach (var (payload, sent) in _outbox.Reader.ReadAllAsync())
        {
            Interlocked.Decrement(ref _backlog);
            try
            {
                if (Socket.State == WebSocketState.Open)
                {
                    await Socket.SendAsync(payload, WebSocketMessageType.Text, endOfMessage: true, CancellationToken.None);
                }

                sent?.TrySetResult();
            }
            catch (Exception ex) when (ex is WebSocketException or ObjectDisposedException or OperationCanceledException)
            {
                sent?.TrySetException(ex);
                Abort();
                return;
            }
        }
    }
}
