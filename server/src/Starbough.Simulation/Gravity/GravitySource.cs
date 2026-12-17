using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.Gravity;

/// <summary>
/// A real (non-fictitious) gravity source, attached as data to a frame and expressed in that frame's coordinates.
/// <see cref="InfluenceRadius"/> bounds the region it acts in (null: everywhere).
/// </summary>
public abstract record GravitySource(double? InfluenceRadius)
{
    /// <summary>Point that <see cref="InfluenceRadius"/> is measured from.</summary>
    public abstract Vector3d Centre { get; }

    /// <summary>Gravitational acceleration at <paramref name="position"/>, both in the owning frame.</summary>
    public abstract Vector3d AccelerationAt(Vector3d position);

    public bool Influences(Vector3d position) =>
        InfluenceRadius is not { } radius || (position - Centre).LengthSquared <= radius * radius;

    /// <summary>GM (p - x) / |p - x|³. Zero at the singular point itself.</summary>
    public static Vector3d PointAcceleration(Vector3d massPosition, double gm, Vector3d position)
    {
        var d = massPosition - position;
        var r2 = d.LengthSquared;
        if (r2 == 0)
        {
            return Vector3d.Zero;
        }

        return d * (gm / (r2 * Math.Sqrt(r2)));
    }
}

/// <summary>A spherical body or point mass with gravitational parameter GM (m³/s²).</summary>
public sealed record PointMass(Vector3d Position, double GravitationalParameter, double? InfluenceRadius = null)
    : GravitySource(InfluenceRadius)
{
    public override Vector3d Centre => Position;

    public override Vector3d AccelerationAt(Vector3d position) =>
        PointAcceleration(Position, GravitationalParameter, position);
}

/// <summary>
/// An irregular body as a sum of point masses (mascons). Gravity need not point at the centre;
/// combined with the frame's spin, odd surface gravity falls out with no special cases.
/// </summary>
public sealed record MasconCluster(Vector3d Origin, IReadOnlyList<PointMass> Mascons, double? InfluenceRadius = null)
    : GravitySource(InfluenceRadius)
{
    public override Vector3d Centre => Origin;

    public override Vector3d AccelerationAt(Vector3d position)
    {
        var sum = Vector3d.Zero;
        foreach (var m in Mascons)
        {
            sum += PointAcceleration(m.Position, m.GravitationalParameter, position);
        }

        return sum;
    }
}
