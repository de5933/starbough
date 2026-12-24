using System.Text.Json;
using System.Text.Json.Serialization;

namespace Starbough.Hosting;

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

/// <summary>
/// Sent when a client connects and again each time it joins a world (a full reset): who you are, the frame tree,
/// your player's body, the world you are in (<see cref="World"/>), every world you can join in menu order
/// (<see cref="Worlds"/>), and this world's fast travel points (<see cref="TravelPoints"/>).
/// </summary>
public sealed record HelloMessage(
    string ClientId,
    int TickRate,
    int ProtocolVersion,
    string PlayerId,
    SystemInfo System,
    PlayerInfo Player,
    string World,
    IReadOnlyList<WorldInfo> Worlds,
    IReadOnlyList<TravelPointInfo> TravelPoints) : ServerMessage;

/// <summary>A world (star system) the client can join.</summary>
public sealed record WorldInfo(string Id, string Name);

/// <summary>A fast travel point in the current world, and the frame it is in.</summary>
public sealed record TravelPointInfo(string Id, string Name, string Frame);

/// <summary>
/// Frames of the loaded system. <see cref="FrameInfo.AngularVelocity"/> is relative to the parent, in its axes.
/// <see cref="Sky"/>: its background sky; null for a plain field of stars.
/// </summary>
public sealed record SystemInfo(string Name, IReadOnlyList<FrameInfo> Frames, SkyInfo? Sky = null);

/// <summary>A system's background sky (see <c>SkyEntry</c>): resolved stars and the galaxy's glow.</summary>
public sealed record SkyInfo(int Stars, double[] StarTemperature, double Clustered, double Saturation, IReadOnlyList<GalaxyComponentInfo> Galaxy);

/// <summary>A component of a galaxy (see <c>GalaxyEntry</c>): type "spheroid" (with an axis ratio) or "disc" (with everything after the temperature).</summary>
public sealed record GalaxyComponentInfo(string Type, double[] Centre, double[] Pole, double? AxisRatio, double Brightness, double Temperature,
    double[]? Axis = null, double? ScaleLength = null, int? Arms = null, double? Pitch = null, double? ArmTemperature = null, double? Bar = null, double? Dust = null, int? Knots = null, double? Hii = null);

/// <summary>
/// <see cref="Body"/>, when present, is a sphere on the frame's origin: it occludes light, and shines if it has a luminosity.
/// <see cref="Autopilot"/>, when present, makes the frame a ship that flies itself between those stations, ordered from its pilot's seat.
/// </summary>
public sealed record FrameInfo(string Id, string? Parent, double[] AngularVelocity, string? Model, BodyInfo? Body = null, IReadOnlyList<StationInfo>? Autopilot = null);

/// <summary>A station a self-flying ship serves: its frame and the name the pilot sees.</summary>
public sealed record StationInfo(string Frame, string Name);

/// <summary>
/// A spherical body: radius (m), its display name, for a light source luminosity (W) and effective temperature (K, its
/// colour), and its surface's base colour (linear RGB, 0–1) if given.
/// </summary>
public sealed record BodyInfo(double Radius, double? Luminosity, double? Temperature, string? Name, double[]? Colour = null, SurfaceInfo? Surface = null, RingInfo? Ring = null);

/// <summary>What a body looks like from space (see <c>SurfaceEntry</c>).</summary>
public sealed record SurfaceInfo(string Type, double[][] Colours, int Seed, double Detail, double Craters, double Caps, double Scar, double Lights, double? Day, bool Locked, double Tilt, AtmosphereInfo? Atmosphere);

public sealed record AtmosphereInfo(double[] Colour, double Density);

public sealed record RingInfo(double Inner, double Outer, double[] Colour, double Opacity);

/// <summary>Your character: its frame, size, eye offset above the body centre (along up), and initial facing.</summary>
public sealed record PlayerInfo(string Frame, double Height, double Radius, double EyeOffset, double[] Facing);

/// <summary>
/// Periodic world state: every frame's pose relative to its parent (so the client can place one frame's
/// contents in another's), every entity, relative to its frame, and how far open every door is. <see cref="Tick"/> counts real server ticks
/// (at the hello's tick rate); <see cref="Time"/> is world time, which runs <see cref="Warp"/> times faster.
/// <see cref="Warp"/> is the time warp in effect; <see cref="WarpRequested"/> the one players asked for (higher when the server caps it to keep up).
/// </summary>
public sealed record SnapshotMessage(
    long Tick,
    double Time,
    int Warp,
    int WarpRequested,
    IReadOnlyList<FramePoseMessage> Frames,
    IReadOnlyList<EntityMessage> Entities,
    IReadOnlyList<DoorMessage> Doors,
    IReadOnlyList<AutopilotMessage> Autopilots) : ServerMessage;

/// <summary>
/// A self-flying ship's autopilot: its <see cref="Phase"/> (docked, undocking, waiting, turning, burning, coasting,
/// approaching, docking), the <see cref="Station"/> it is docked at or bound for, and in flight when the phase ends and
/// when it will dock (world time, s).
/// </summary>
public sealed record AutopilotMessage(string Frame, string Phase, string Station, double? PhaseEnds = null, double? Arrival = null);

/// <summary>A sliding door (a <c>-door</c> node, named without the suffix, in its frame's model): 0 shut to 1 open.</summary>
public sealed record DoorMessage(string Id, string Frame, double Open);

/// <summary>A frame's position and orientation relative to its parent, in the parent's axes.</summary>
public sealed record FramePoseMessage(string Id, double[] Position, double[] Orientation);

/// <summary>
/// One entity. Players carry <see cref="Up"/>, <see cref="Mode"/> (walking, climbing, floating, seated),
/// <see cref="Grounded"/>, <see cref="Crouching"/> with the current <see cref="Height"/> and <see cref="EyeOffset"/>, <see cref="Interaction"/> (what the interact key would do now, e.g. "Climb ladder") and <see cref="Gravity"/>; crates carry <see cref="Size"/>, and <see cref="Plumb"/>
/// with <see cref="PlumbNormal"/> (where they would have landed without Coriolis, and the surface's normal there).
/// Players also carry <see cref="Facing"/>, the body's heading (unit, perpendicular to up; seated, the seat's way), and
/// <see cref="Look"/>, where they look (unit), both in the frame's axes: other clients turn the avatar and its head by them.
/// A player whose view the server has set (fast travel, sitting down) carries <see cref="Teleport"/> from then on: how many times, and the facing it set last.
/// A player in a self-flying ship's pilot's seat carries <see cref="Piloting"/>, the ship's frame.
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
    double[]? Plumb = null,
    double[]? PlumbNormal = null,
    TeleportMessage? Teleport = null,
    double[]? Facing = null,
    double[]? Look = null,
    string? Piloting = null);

/// <summary>
/// A player's latest fast travel: the <see cref="Seq"/>th (1, 2, …) teleport since it joined the world, which left it
/// looking along <see cref="Facing"/> (unit, the entity's frame's axes, perpendicular to its up). When <see cref="Seq"/>
/// changes, the client snaps its view to <see cref="Facing"/> instead of carrying it across the frame change.
/// </summary>
public sealed record TeleportMessage(int Seq, double[] Facing);

/// <summary>
/// Apparent gravity felt by a player, split into terms (m/s², frame axes): <see cref="Translational"/> is
/// the frame's thrust (−a), <see cref="Euler"/> the push from its spin changing (−ω̇ × r).
/// </summary>
public sealed record GravityMessage(double[] Total, double[] Centrifugal, double[] Coriolis, double[] Gravitational, double[] Translational, double[] Euler);

/// <summary>Reply to a ping, echoing the client's timestamp.</summary>
public sealed record PongMessage(double ClientTime, double ServerTime) : ServerMessage;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(PingMessage), "ping")]
[JsonDerivedType(typeof(InputMessage), "input")]
[JsonDerivedType(typeof(TimeWarpMessage), "timeWarp")]
[JsonDerivedType(typeof(JoinWorldMessage), "joinWorld")]
[JsonDerivedType(typeof(TravelMessage), "travel")]
[JsonDerivedType(typeof(SetCourseMessage), "setCourse")]
[JsonDerivedType(typeof(ResumeMessage), "resume")]
public abstract record ClientMessage;

public sealed record PingMessage(double ClientTime) : ClientMessage;

/// <summary>
/// Player intent. Axes in [-1, 1]; <c>up</c> fires the RCS thrusters along up (or climbs on a ladder).
/// Actions (jump, interact, drop) are one-shot: send true once per press. <c>view</c> is the look
/// direction and <c>viewUp</c> the camera's up, in the axes of <c>frame</c> (the player's frame as the
/// client last saw it; it can lag a reparent, so the server turns them). <c>thrust</c> is the RCS
/// strength in m/s² (the server clamps it). <c>crouch</c> is held state (the client toggles it).
/// <c>brake</c> is held: the RCS works against the player's motion instead of along the axes.
/// <c>throw</c> is one-shot: throw what the player is holding. <c>teleport</c> is the last teleport
/// <see cref="TeleportMessage.Seq"/> the client has applied: while it is behind, the server ignores the view.
/// <c>sprint</c> is held: walk faster (protocol v13).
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
    bool Crouch = false,
    string? Frame = null,
    bool Brake = false,
    bool Throw = false,
    int? Teleport = null,
    bool Sprint = false) : ClientMessage;

/// <summary>
/// Asks for the sender's world's time warp to move one rung along the server's ladder: <c>step</c> &gt; 0 faster,
/// &lt; 0 slower (only its sign counts). Any player can change it.
/// </summary>
public sealed record TimeWarpMessage(int Step) : ClientMessage;

/// <summary>Leave the current world and join <c>world</c> at its spawn (the current one too: respawn). The server answers with a fresh hello. Unknown ids are ignored.</summary>
public sealed record JoinWorldMessage(string World) : ClientMessage;

/// <summary>Fast travel to the travel point <c>point</c> in the player's current world. Unknown ids are ignored.</summary>
public sealed record TravelMessage(string Point) : ClientMessage;

/// <summary>From the pilot's seat of a self-flying ship: fly to <c>station</c> (a frame id among the ship's stations). Ignored otherwise.</summary>
public sealed record SetCourseMessage(string Station) : ClientMessage;

/// <summary>
/// Puts the player back where the client last saved it (a browser cookie): body centre <c>position</c> in
/// <c>frame</c> (the current world's), body <c>orientation</c> and <c>facing</c> in its axes. The server refuses a spot
/// that is not walkable, far out, outside the frame's bounds or inside something solid, and the player stays put.
/// </summary>
public sealed record ResumeMessage(string Frame, double[] Position, double[] Orientation, double[] Facing) : ClientMessage;

/// <summary>Source-generated serialisation: the browser build is trimmed, where reflection over the messages would fail.</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ServerMessage))]
[JsonSerializable(typeof(ClientMessage))]
internal sealed partial class ProtocolJson : JsonSerializerContext;

public static class Protocol
{
    public const int Version = 20;

    public static byte[] Serialize(ServerMessage message) =>
        JsonSerializer.SerializeToUtf8Bytes(message, ProtocolJson.Default.ServerMessage);

    public static ClientMessage? Deserialize(ReadOnlySpan<byte> utf8Json)
    {
        try
        {
            return JsonSerializer.Deserialize(utf8Json, ProtocolJson.Default.ClientMessage);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
