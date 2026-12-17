using System.Text.Json;
using System.Text.Json.Serialization;

namespace Starbough.Server.Networking;

/// <summary>
/// Wire protocol. Every message is a JSON object with a "type" discriminator.
/// Keep this in sync with client/src/net/protocol.ts.
/// Vectors are [x, y, z] and quaternions [x, y, z, w], relative to the entity's frame. Units: m, s, kg.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(HelloMessage), "hello")]
[JsonDerivedType(typeof(SnapshotMessage), "snapshot")]
[JsonDerivedType(typeof(PongMessage), "pong")]
public abstract record ServerMessage;

/// <summary>Sent once when a client connects: who you are, the frame tree, and your player's body.</summary>
public sealed record HelloMessage(
    string ClientId,
    int TickRate,
    int ProtocolVersion,
    string PlayerId,
    SystemInfo System,
    PlayerInfo Player) : ServerMessage;

/// <summary>Frames of the loaded system. <see cref="FrameInfo.AngularVelocity"/> is relative to the parent, in its axes.</summary>
public sealed record SystemInfo(string Name, IReadOnlyList<FrameInfo> Frames);

public sealed record FrameInfo(string Id, string? Parent, double[] AngularVelocity, string? Model);

/// <summary>Your character: its frame, size, eye offset above the body centre (along up), and initial facing.</summary>
public sealed record PlayerInfo(string Frame, double Height, double Radius, double EyeOffset, double[] Facing);

/// <summary>Periodic world state: every entity, relative to its frame.</summary>
public sealed record SnapshotMessage(long Tick, double Time, IReadOnlyList<EntityMessage> Entities) : ServerMessage;

/// <summary>
/// One entity. Players carry <see cref="Up"/>, <see cref="Mode"/> (walking, climbing, floating),
/// <see cref="Grounded"/>, <see cref="Crouching"/> with the current <see cref="Height"/> and <see cref="EyeOffset"/>, <see cref="Interaction"/> (what the interact key would do now, e.g. "Climb ladder") and <see cref="Gravity"/>; crates carry <see cref="Size"/> and <see cref="Plumb"/>
/// (where they would have landed without Coriolis).
/// </summary>
public sealed record EntityMessage(
    string Id,
    string Kind,
    string Frame,
    double[] Position,
    double[] Velocity,
    double[] Orientation,
    double[]? Up = null,
    string? Mode = null,
    bool? Grounded = null,
    string? Interaction = null,
    bool? Crouching = null,
    double? Height = null,
    double? EyeOffset = null,
    GravityMessage? Gravity = null,
    double[]? Size = null,
    double[]? Plumb = null);

/// <summary>Apparent gravity felt by a player, split into terms (m/s², frame axes).</summary>
public sealed record GravityMessage(double[] Total, double[] Centrifugal, double[] Coriolis, double[] Gravitational);

/// <summary>Reply to a ping, echoing the client's timestamp.</summary>
public sealed record PongMessage(double ClientTime, double ServerTime) : ServerMessage;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(PingMessage), "ping")]
[JsonDerivedType(typeof(InputMessage), "input")]
public abstract record ClientMessage;

public sealed record PingMessage(double ClientTime) : ClientMessage;

/// <summary>
/// Player intent. Axes in [-1, 1]; <c>up</c> fires the RCS thrusters along up (or climbs on a ladder).
/// Actions (jump, interact, drop) are one-shot: send true once per press. <c>view</c> is the look
/// direction and <c>viewUp</c> the camera's up, in the player's frame. <c>thrust</c> is the RCS
/// strength in m/s² (the server clamps it). <c>crouch</c> is held state (the client toggles it).
/// </summary>
public sealed record InputMessage(
    double Forward,
    double Right,
    double Up,
    bool Jump,
    bool Interact,
    bool Drop,
    double[] View,
    double[]? ViewUp = null,
    double Thrust = 0,
    bool Crouch = false) : ClientMessage;

public static class Protocol
{
    public const int Version = 2;

    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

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
