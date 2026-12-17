using Starbough.Simulation.Characters;
using Starbough.Simulation.Gravity;
using Starbough.Simulation.Mathematics;
using Starbough.Simulation.World;

namespace Starbough.Server.Networking;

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
        Plumb: e.Crate?.Plumb is { } plumb ? Wire(plumb) : null);

    public static GravityMessage ToMessage(ApparentGravity g) =>
        new(Wire(g.Total), Wire(g.Centrifugal), Wire(g.Coriolis), Wire(g.Gravitational));

    /// <summary>Clamps and sanitises untrusted input.</summary>
    public static CharacterInput ToInput(InputMessage m)
    {
        static double Axis(double v) => double.IsFinite(v) ? Math.Clamp(v, -1, 1) : 0;
        static Vector3d Direction(double[]? v) =>
            v is { Length: 3 } && v.All(double.IsFinite) ? new Vector3d(v[0], v[1], v[2]).Normalized() : Vector3d.Zero;
        var thrust = double.IsFinite(m.Thrust) ? Math.Max(0, m.Thrust) : 0;
        return new CharacterInput(Axis(m.Forward), Axis(m.Right), Axis(m.Up), m.Jump, m.Interact, m.Drop, Direction(m.View), Direction(m.ViewUp), thrust, m.Crouch);
    }
}
