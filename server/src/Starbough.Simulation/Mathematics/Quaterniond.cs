namespace Starbough.Simulation.Mathematics;

/// <summary>
/// Double-precision unit quaternion for orientations. <c>q.Rotate(v)</c> maps a vector
/// from the rotated (child) axes into the reference (parent) axes.
/// </summary>
public readonly record struct Quaterniond(double X, double Y, double Z, double W)
{
    public static readonly Quaterniond Identity = new(0, 0, 0, 1);

    public double LengthSquared => X * X + Y * Y + Z * Z + W * W;

    public static Quaterniond FromAxisAngle(Vector3d axis, double angle)
    {
        var n = axis.Normalized();
        if (n == Vector3d.Zero)
        {
            return Identity;
        }

        var half = angle * 0.5;
        var s = Math.Sin(half);
        return new Quaterniond(n.X * s, n.Y * s, n.Z * s, Math.Cos(half));
    }

    /// <summary>Rotation by |v| radians about v (a rotation vector). Zero gives identity.</summary>
    public static Quaterniond FromRotationVector(Vector3d v)
    {
        var angle = v.Length;
        return angle == 0 ? Identity : FromAxisAngle(v / angle, angle);
    }

    /// <summary>Shortest rotation taking unit vector <paramref name="from"/> onto unit vector <paramref name="to"/>.</summary>
    public static Quaterniond FromTo(Vector3d from, Vector3d to)
    {
        var a = from.Normalized();
        var b = to.Normalized();
        var dot = Vector3d.Dot(a, b);
        if (dot < -0.999999)
        {
            // Opposite: rotate half a turn about any axis perpendicular to a.
            var axis = Vector3d.Cross(Math.Abs(a.X) < 0.9 ? Vector3d.UnitX : Vector3d.UnitY, a);
            return FromAxisAngle(axis, Math.PI);
        }

        var c = Vector3d.Cross(a, b);
        return new Quaterniond(c.X, c.Y, c.Z, 1 + dot).Normalized();
    }

    /// <summary>Spherical interpolation from <paramref name="a"/> (t = 0) to <paramref name="b"/> (t = 1).</summary>
    public static Quaterniond Slerp(Quaterniond a, Quaterniond b, double t)
    {
        var dot = a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W;
        if (dot < 0)
        {
            b = new Quaterniond(-b.X, -b.Y, -b.Z, -b.W);
            dot = -dot;
        }

        if (dot > 0.9995)
        {
            return new Quaterniond(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t, a.W + (b.W - a.W) * t).Normalized();
        }

        var theta = Math.Acos(dot);
        var sa = Math.Sin((1 - t) * theta) / Math.Sin(theta);
        var sb = Math.Sin(t * theta) / Math.Sin(theta);
        return new Quaterniond(a.X * sa + b.X * sb, a.Y * sa + b.Y * sb, a.Z * sa + b.Z * sb, a.W * sa + b.W * sb);
    }

    public Quaterniond Normalized()
    {
        var l = Math.Sqrt(LengthSquared);
        return l == 0 ? Identity : new Quaterniond(X / l, Y / l, Z / l, W / l);
    }

    public Quaterniond Conjugate() => new(-X, -Y, -Z, W);

    /// <summary>Hamilton product: applying <c>a * b</c> to v rotates by b first, then a.</summary>
    public static Quaterniond operator *(Quaterniond a, Quaterniond b) => new(
        a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y,
        a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X,
        a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W,
        a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z);

    public Vector3d Rotate(Vector3d v)
    {
        // v' = v + 2w(u × v) + 2u × (u × v), u = (X, Y, Z)
        var u = new Vector3d(X, Y, Z);
        var t = 2 * Vector3d.Cross(u, v);
        return v + W * t + Vector3d.Cross(u, t);
    }

    public Vector3d InverseRotate(Vector3d v) => Conjugate().Rotate(v);

    public override string ToString() => $"({X:G6}, {Y:G6}, {Z:G6}, {W:G6})";
}
