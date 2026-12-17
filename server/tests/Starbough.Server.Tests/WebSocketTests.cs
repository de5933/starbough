using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Starbough.Server.Tests;

public class WebSocketTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task Client_receives_hello_then_snapshots()
    {
        using var cts = new CancellationTokenSource(Timeout);
        using var socket = await ConnectAsync(cts.Token);

        var hello = await ReceiveJsonAsync(socket, cts.Token);
        Assert.Equal("hello", hello.GetProperty("type").GetString());
        Assert.Equal(60, hello.GetProperty("tickRate").GetInt32());
        Assert.False(string.IsNullOrEmpty(hello.GetProperty("clientId").GetString()));

        var snapshot = await ReceiveUntilAsync(socket, "snapshot", cts.Token);
        Assert.True(snapshot.GetProperty("tick").GetInt64() > 0);
    }

    [Fact]
    public async Task Ping_is_answered_with_pong_echoing_client_time()
    {
        using var cts = new CancellationTokenSource(Timeout);
        using var socket = await ConnectAsync(cts.Token);
        await ReceiveJsonAsync(socket, cts.Token); // hello

        var ping = Encoding.UTF8.GetBytes("""{"type":"ping","clientTime":1234.5}""");
        await socket.SendAsync(ping, WebSocketMessageType.Text, true, cts.Token);

        var pong = await ReceiveUntilAsync(socket, "pong", cts.Token);
        Assert.Equal(1234.5, pong.GetProperty("clientTime").GetDouble());
    }

    [Fact]
    public async Task Health_endpoint_reports_ok()
    {
        var response = await factory.CreateClient().GetStringAsync("/health");
        Assert.Equal("ok", JsonDocument.Parse(response).RootElement.GetProperty("status").GetString());
    }

    private async Task<WebSocket> ConnectAsync(CancellationToken ct)
    {
        var client = factory.Server.CreateWebSocketClient();
        return await client.ConnectAsync(new Uri(factory.Server.BaseAddress, "ws"), ct);
    }

    private static async Task<JsonElement> ReceiveUntilAsync(WebSocket socket, string type, CancellationToken ct)
    {
        while (true)
        {
            var message = await ReceiveJsonAsync(socket, ct);
            if (message.GetProperty("type").GetString() == type)
            {
                return message;
            }
        }
    }

    private static async Task<JsonElement> ReceiveJsonAsync(WebSocket socket, CancellationToken ct)
    {
        var buffer = new byte[16 * 1024];
        using var stream = new MemoryStream();
        WebSocketReceiveResult result;
        do
        {
            result = await socket.ReceiveAsync(buffer, ct);
            stream.Write(buffer, 0, result.Count);
        } while (!result.EndOfMessage);

        return JsonDocument.Parse(stream.ToArray()).RootElement.Clone();
    }
}
