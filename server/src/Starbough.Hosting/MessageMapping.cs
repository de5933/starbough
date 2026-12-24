using Starbough.Simulation.Characters;
using Starbough.Simulation.Content;
using Starbough.Simulation.Gravity;
using Starbough.Simulation.Mathematics;
using Starbough.Simulation.World;

namespace Starbough.Hosting;

/// <summary>Converts between simulation types and wire messages.</summary>
public static class MessageMapping
{
    public static double[] Wire(Vector3d v) => [v.X, v.Y, v.Z];

    public static double[] Wire(Quaterniond q) => [q.X, q.Y, q.Z, q.W];

    public static EntityMessage ToMessage(EntityState e) => new(
        e.Id,
        e.Kind == EntityKind.Player ? "player" : "crate",
        e.Frame,
        Wire(e.Position),
        Wire(e.Velocity),
        Wire(e.Orientation),
        Up: e.Player is { } p ? Wire(p.Up) : null,
        Mode: e.Player?.Mode.ToString().ToLowerInvariant(),
        Grounded: e.Player?.Grounded,
        Interaction: e.Player?.Interaction,
        Crouching: e.Player?.Crouching,
        Height: e.Player?.Height,
        EyeOffset: e.Player?.EyeOffset,
        Gravity: e.Player is { } pl ? ToMessage(pl.Gravity) : null,
        Size: e.Crate is { } c ? Wire(c.Size) : null,
        Plumb: e.Crate?.Plumb is { } plumb ? Wire(plumb.Point) : null,
        PlumbNormal: e.Crate?.Plumb is { } surface ? Wire(surface.Normal) : null,
        Teleport: e.Player?.Teleport is { } t ? new TeleportMessage(t.Seq, Wire(t.Facing)) : null,
        Facing: e.Player is { } heading ? Wire(heading.Facing) : null,
        Look: e.Player is { } looking ? Wire(looking.Look) : null,
        Piloting: e.Player?.Piloting);

    public static AutopilotMessage ToMessage(AutopilotState a) => new(
        a.Frame,
        a.Status.Phase.ToString().ToLowerInvariant(),
        a.Status.Station,
        double.IsFinite(a.Status.PhaseEnds) ? a.Status.PhaseEnds : null,
        double.IsFinite(a.Status.Arrival) ? a.Status.Arrival : null);

    public static GravityMessage ToMessage(ApparentGravity g) =>
        new(Wire(g.Total), Wire(g.Centrifugal), Wire(g.Coriolis), Wire(g.Gravitational), Wire(g.Translational), Wire(g.Euler));

    public static BodyInfo ToMessage(BodyEntry b) => new(b.Radius, b.Luminosity, b.Temperature, b.Name, b.Colour,
        b.Surface is { } s ? new SurfaceInfo(s.Type, s.Colours!, s.Seed, s.Detail, s.Craters, s.Caps, s.Scar, s.Lights, s.Day, s.Locked, s.Tilt, s.Atmosphere is { } a ? new AtmosphereInfo(a.Colour!, a.Density) : null) : null,
        b.Ring is { } r ? new RingInfo(r.Inner, r.Outer, r.Colour!, r.Opacity) : null);

    /// <summary>A validated sky (every default filled in by <c>SystemDefinition</c>).</summary>
    public static SkyInfo ToMessage(SkyEntry s) => new(
        s.Stars!.Value,
        s.StarTemperature!,
        s.Clustered!.Value,
        s.Saturation!.Value,
        (s.Galaxy ?? []).Select(g => new GalaxyComponentInfo(g.Type, g.Centre!, g.Pole!, g.AxisRatio, g.Brightness!.Value, g.Temperature!.Value,
            g.Axis, g.ScaleLength, g.Arms, g.Pitch, g.ArmTemperature, g.Bar, g.Dust, g.Knots, g.Hii)).ToList());

    public static FramePoseMessage ToMessage(FramePose f) => new(f.Id, Wire(f.Position), Wire(f.Orientation));

    /// <summary>The frame named by an input message, if it is a sensible id (untrusted: length-limited).</summary>
    public static string? ViewFrame(InputMessage m) => m.Frame is { Length: > 0 and <= 64 } frame ? frame : null;

    /// <summary>An untrusted world or travel point id from a client, if it could be one (length-limited).</summary>
    public static string? Id(string? id) => id is { Length: > 0 and <= 64 } ? id : null;

    public static TravelPointInfo ToMessage(TravelPoint t) => new(t.Id, t.Name, t.Frame.Id);

    /// <summary>An untrusted resume request as simulation values, or null if malformed (the world checks the spot itself).</summary>
    public static (string Frame, Vector3d Position, Quaterniond Orientation, Vector3d Facing)? ToResume(ResumeMessage m) =>
        Id(m.Frame) is { } frame && m.Position is { Length: 3 } p && m.Orientation is { Length: 4 } q && m.Facing is { Length: 3 } f
            && p.Concat(q).Concat(f).All(double.IsFinite)
            ? (frame, new Vector3d(p[0], p[1], p[2]), new Quaterniond(q[0], q[1], q[2], q[3]), new Vector3d(f[0], f[1], f[2]))
            : null;

    /// <summary>Clamps and sanitises untrusted input.</summary>
    public static CharacterInput ToInput(InputMessage m)
    {
        static double Axis(double v) => double.IsFinite(v) ? Math.Clamp(v, -1, 1) : 0;
        static Vector3d Direction(double[]? v) =>
            v is { Length: 3 } && v.All(double.IsFinite) ? new Vector3d(v[0], v[1], v[2]).Normalized() : Vector3d.Zero;
        var thrust = double.IsFinite(m.Thrust) ? Math.Max(0, m.Thrust) : 0;
        return new CharacterInput(Axis(m.Forward), Axis(m.Right), Axis(m.Up), m.Jump, m.Interact, m.Drop, Direction(m.View), Direction(m.ViewUp), thrust, m.Crouch, m.Brake, m.Throw, m.Sprint);
    }
}
