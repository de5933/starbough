using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Starbough.Server.Tests;

/// <summary>The server with new players joining the sample world (the test bed), whatever other worlds there are.</summary>
public sealed class SampleWorldFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.UseSetting("Simulation:DefaultWorld", "sample");
}

public class WebSocketTests(SampleWorldFactory factory) : IClassFixture<SampleWorldFactory>
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task Client_receives_hello_then_snapshots_with_its_player()
    {
        using var cts = new CancellationTokenSource(Timeout);
        using var socket = await ConnectAsync(cts.Token);

        var hello = await ReceiveJsonAsync(socket, cts.Token);
        Assert.Equal("hello", hello.GetProperty("type").GetString());
        Assert.Equal(60, hello.GetProperty("tickRate").GetInt32());
        Assert.Equal(16, hello.GetProperty("protocolVersion").GetInt32());
        Assert.False(string.IsNullOrEmpty(hello.GetProperty("clientId").GetString()));
        Assert.Equal("ring", hello.GetProperty("player").GetProperty("frame").GetString());
        var playerId = hello.GetProperty("playerId").GetString()!;

        var player = await ReceivePlayerAsync(socket, playerId, cts.Token);
        Assert.Equal("ring", player.GetProperty("frame").GetString());
        Assert.Equal(3, player.GetProperty("up").GetArrayLength());
        Assert.Equal(3, player.GetProperty("gravity").GetProperty("coriolis").GetArrayLength());
        Assert.Equal(3, player.GetProperty("gravity").GetProperty("translational").GetArrayLength());
    }

    [Fact]
    public async Task Snapshots_carry_every_frames_pose_relative_to_its_parent()
    {
        using var cts = new CancellationTokenSource(Timeout);
        using var socket = await ConnectAsync(cts.Token);
        var hello = await ReceiveJsonAsync(socket, cts.Token);
        var frameIds = hello.GetProperty("system").GetProperty("frames").EnumerateArray().Select(f => f.GetProperty("id").GetString()).ToList();
        Assert.Contains("ship", frameIds);

        // Bodies ride along with their frames: the sun shines; frames without one send none.
        var helloFrames = hello.GetProperty("system").GetProperty("frames").EnumerateArray().ToDictionary(f => f.GetProperty("id").GetString()!);
        var sun = helloFrames["sun"].GetProperty("body");
        Assert.Equal(6.957e8, sun.GetProperty("radius").GetDouble());
        Assert.Equal(3.828e26, sun.GetProperty("luminosity").GetDouble());
        Assert.Equal(5772, sun.GetProperty("temperature").GetDouble());
        Assert.Equal("Sun", sun.GetProperty("name").GetString());
        Assert.False(helloFrames["ring"].TryGetProperty("body", out _));

        var snapshot = await ReceiveSnapshotAsync(socket, cts.Token);
        var frames = snapshot.GetProperty("frames").EnumerateArray().ToDictionary(f => f.GetProperty("id").GetString()!);
        Assert.Equal(frameIds.Order(), frames.Keys.Order());
        var ship = frames["ship"];
        Assert.Equal(12.6, ship.GetProperty("position")[2].GetDouble(), 6); // docked at the hub
        Assert.Equal(4, ship.GetProperty("orientation").GetArrayLength());
        Assert.Contains(snapshot.GetProperty("entities").EnumerateArray(), e => e.GetProperty("frame").GetString() == "ship");
        Assert.Contains(snapshot.GetProperty("doors").EnumerateArray(), d =>
            d.GetProperty("id").GetString() == "Airlock.Ship.Outer" && d.GetProperty("frame").GetString() == "ship" && d.GetProperty("open").GetDouble() == 0);
    }

    [Fact]
    public async Task Input_moves_the_player()
    {
        using var cts = new CancellationTokenSource(Timeout);
        using var socket = await ConnectAsync(cts.Token);
        var hello = await ReceiveJsonAsync(socket, cts.Token);
        var playerId = hello.GetProperty("playerId").GetString()!;
        var facing = hello.GetProperty("player").GetProperty("facing").GetRawText();

        var first = await ReceiveSnapshotAsync(socket, cts.Token);
        var before = Position(PlayerIn(first, playerId));
        var input = Encoding.UTF8.GetBytes(
            "{\"type\":\"input\",\"forward\":1,\"right\":0,\"up\":0,\"jump\":false,\"interact\":false,\"drop\":false,\"frame\":\"ring\",\"view\":" + facing + "}");
        for (var i = 0; i < 10; i++)
        {
            await socket.SendAsync(input, WebSocketMessageType.Text, true, cts.Token);
            await Task.Delay(50, cts.Token);
        }

        // Snapshots queue up on the socket; read until one from after the inputs.
        var startTime = first.GetProperty("time").GetDouble();
        JsonElement latest;
        do
        {
            latest = await ReceiveSnapshotAsync(socket, cts.Token);
        } while (latest.GetProperty("time").GetDouble() < startTime + 0.6);

        var after = Position(PlayerIn(latest, playerId));
        var moved = Math.Sqrt(Enumerable.Range(0, 3).Sum(i => (after[i] - before[i]) * (after[i] - before[i])));
        Assert.True(moved > 0.5, $"player should have walked, moved {moved:F2} m");
    }

    [Fact]
    public async Task Time_warp_messages_step_the_world_wide_warp_and_snapshots_report_it()
    {
        using var cts = new CancellationTokenSource(Timeout);
        using var socket = await ConnectAsync(cts.Token);
        await ReceiveJsonAsync(socket, cts.Token); // hello

        var initial = await ReceiveSnapshotAsync(socket, cts.Token);
        Assert.Equal(1, initial.GetProperty("warp").GetInt32());
        Assert.Equal(1, initial.GetProperty("warpRequested").GetInt32());

        // Untrusted magnitude: a huge step still moves one rung (1× → 2×).
        await SendAsync(socket, """{"type":"timeWarp","step":1000}""", cts.Token);
        var faster = await ReceiveSnapshotUntilAsync(socket, s => s.GetProperty("warpRequested").GetInt32() != 1, cts.Token);
        Assert.Equal(2, faster.GetProperty("warpRequested").GetInt32());

        // Slowing past 1× clamps there.
        await SendAsync(socket, """{"type":"timeWarp","step":-1}""", cts.Token);
        await SendAsync(socket, """{"type":"timeWarp","step":-1}""", cts.Token);
        var back = await ReceiveSnapshotUntilAsync(socket, s => s.GetProperty("warpRequested").GetInt32() == 1, cts.Token);
        Assert.Equal(1, back.GetProperty("warp").GetInt32());
    }

    [Fact]
    public async Task Hello_names_the_world_every_world_in_menu_order_and_the_travel_points()
    {
        using var cts = new CancellationTokenSource(Timeout);
        using var socket = await ConnectAsync(cts.Token);
        var hello = await ReceiveJsonAsync(socket, cts.Token);

        Assert.Equal("sample", hello.GetProperty("world").GetString());
        var worlds = hello.GetProperty("worlds").EnumerateArray().ToList();
        Assert.Equal("sample", worlds[^1].GetProperty("id").GetString()); // no order: last
        Assert.Equal("Sample System", worlds[^1].GetProperty("name").GetString());
        Assert.Equal(worlds.Count, worlds.Select(w => w.GetProperty("id").GetString()).Distinct().Count());

        var points = hello.GetProperty("travelPoints").EnumerateArray().ToList();
        Assert.Equal(["ring-deck", "station-view"], points.Select(p => p.GetProperty("id").GetString()));
        Assert.Equal("station", points[1].GetProperty("frame").GetString());
        Assert.False(string.IsNullOrEmpty(points[1].GetProperty("name").GetString()));
    }

    [Fact]
    public async Task Travel_teleports_the_player_and_snapshots_say_so()
    {
        using var cts = new CancellationTokenSource(Timeout);
        using var socket = await ConnectAsync(cts.Token);
        var hello = await ReceiveJsonAsync(socket, cts.Token);
        var playerId = hello.GetProperty("playerId").GetString()!;
        var before = await ReceivePlayerAsync(socket, playerId, cts.Token);
        Assert.False(before.TryGetProperty("teleport", out _));

        await SendAsync(socket, """{"type":"travel","point":"nowhere"}""", cts.Token); // ignored
        await SendAsync(socket, """{"type":"travel","point":"station-view"}""", cts.Token);
        JsonElement player;
        do
        {
            player = await ReceivePlayerAsync(socket, playerId, cts.Token);
        } while (player.GetProperty("frame").GetString() != "station");

        var teleport = player.GetProperty("teleport");
        Assert.Equal(1, teleport.GetProperty("seq").GetInt32());
        Assert.Equal(3, teleport.GetProperty("facing").GetArrayLength());
        Assert.Equal(200, player.GetProperty("position")[0].GetDouble(), 2);

        // It stays on every snapshot from then on.
        Assert.Equal(1, (await ReceivePlayerAsync(socket, playerId, cts.Token)).GetProperty("teleport").GetProperty("seq").GetInt32());
    }

    [Fact]
    public async Task Joining_a_world_sends_a_fresh_hello_and_takes_the_player_out_of_the_old_one()
    {
        using var cts = new CancellationTokenSource(Timeout);
        using var watcher = await ConnectAsync(cts.Token);
        await ReceiveJsonAsync(watcher, cts.Token);
        using var socket = await ConnectAsync(cts.Token);
        var hello = await ReceiveJsonAsync(socket, cts.Token);
        var playerId = hello.GetProperty("playerId").GetString()!;
        await ReceivePlayerAsync(watcher, playerId, cts.Token); // the watcher sees it in the sample world

        // Unknown worlds are ignored: the next message is the pong, not a hello.
        await SendAsync(socket, """{"type":"joinWorld","world":"nowhere"}""", cts.Token);
        await SendAsync(socket, """{"type":"ping","clientTime":1}""", cts.Token);
        JsonElement message;
        do
        {
            message = await ReceiveJsonAsync(socket, cts.Token);
        } while (message.GetProperty("type").GetString() == "snapshot");
        Assert.Equal("pong", message.GetProperty("type").GetString());

        // Another world if there is one, else the same (a respawn).
        var target = hello.GetProperty("worlds").EnumerateArray().Select(w => w.GetProperty("id").GetString()!).FirstOrDefault(id => id != "sample") ?? "sample";
        await SendAsync(socket, $$"""{"type":"joinWorld","world":"{{target}}"}""", cts.Token);
        var fresh = await ReceiveUntilAsync(socket, "hello", cts.Token);
        Assert.Equal(target, fresh.GetProperty("world").GetString());
        Assert.Equal(16, fresh.GetProperty("protocolVersion").GetInt32());
        var freshId = fresh.GetProperty("playerId").GetString()!;
        var spawnFrame = fresh.GetProperty("player").GetProperty("frame").GetString();
        var frameIds = fresh.GetProperty("system").GetProperty("frames").EnumerateArray().Select(f => f.GetProperty("id").GetString()).ToHashSet();

        // Every snapshot after the hello is the new world's, with the player at its spawn.
        var snapshot = await ReceiveSnapshotAsync(socket, cts.Token);
        Assert.True(snapshot.GetProperty("frames").EnumerateArray().All(f => frameIds.Contains(f.GetProperty("id").GetString())));
        Assert.Equal(spawnFrame, PlayerIn(snapshot, freshId).GetProperty("frame").GetString());

        if (target != "sample")
        {
            // The sample world's snapshots no longer have it (once the watcher has read past the queued ones).
            var later = await ReceiveSnapshotAsync(watcher, cts.Token);
            while (later.GetProperty("entities").EnumerateArray().Any(e => e.GetProperty("id").GetString() == playerId))
            {
                later = await ReceiveSnapshotAsync(watcher, cts.Token);
            }

            var next = await ReceiveSnapshotAsync(watcher, cts.Token);
            Assert.DoesNotContain(next.GetProperty("entities").EnumerateArray(), e => e.GetProperty("id").GetString() == playerId);
        }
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

    private static double[] Position(JsonElement entity) =>
        entity.GetProperty("position").EnumerateArray().Select(e => e.GetDouble()).ToArray();

    private static Task<JsonElement> ReceiveSnapshotAsync(WebSocket socket, CancellationToken ct) =>
        ReceiveUntilAsync(socket, "snapshot", ct);

    private static Task SendAsync(WebSocket socket, string json, CancellationToken ct) =>
        socket.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, ct);

    private static async Task<JsonElement> ReceiveSnapshotUntilAsync(WebSocket socket, Func<JsonElement, bool> done, CancellationToken ct)
    {
        while (true)
        {
            var snapshot = await ReceiveSnapshotAsync(socket, ct);
            if (done(snapshot))
            {
                return snapshot;
            }
        }
    }

    private static JsonElement PlayerIn(JsonElement snapshot, string playerId) =>
        snapshot.GetProperty("entities").EnumerateArray().Single(e => e.GetProperty("id").GetString() == playerId);

    private static async Task<JsonElement> ReceivePlayerAsync(WebSocket socket, string playerId, CancellationToken ct)
    {
        while (true)
        {
            var snapshot = await ReceiveSnapshotAsync(socket, ct);
            foreach (var entity in snapshot.GetProperty("entities").EnumerateArray())
            {
                if (entity.GetProperty("id").GetString() == playerId)
                {
                    return entity;
                }
            }
        }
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
