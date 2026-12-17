using System.Text.Json;
using System.Text.Json.Serialization;

namespace Starbough.Server.Networking;

/// <summary>
/// Wire protocol. Every message is a JSON object with a "type" discriminator.
/// Keep this in sync with client/src/net/protocol.ts.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(HelloMessage), "hello")]
[JsonDerivedType(typeof(SnapshotMessage), "snapshot")]
[JsonDerivedType(typeof(PongMessage), "pong")]
public abstract record ServerMessage;

/// <summary>Sent once when a client connects.</summary>
public sealed record HelloMessage(string ClientId, int TickRate, int ProtocolVersion) : ServerMessage;

/// <summary>Periodic world state. Will carry entity states relative to their frames from M1.</summary>
public sealed record SnapshotMessage(long Tick, double Time) : ServerMessage;

/// <summary>Reply to a ping, echoing the client's timestamp.</summary>
public sealed record PongMessage(double ClientTime, double ServerTime) : ServerMessage;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(PingMessage), "ping")]
public abstract record ClientMessage;

public sealed record PingMessage(double ClientTime) : ClientMessage;

public static class Protocol
{
    public const int Version = 1;

    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static byte[] Serialize(ServerMessage message) =>
        JsonSerializer.SerializeToUtf8Bytes(message, JsonOptions);

    public static ClientMessage? Deserialize(ReadOnlySpan<byte> utf8Json)
    {
        try
        {
            return JsonSerializer.Deserialize<ClientMessage>(utf8Json, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
