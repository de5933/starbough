using Starbough.Simulation.Characters;
using Starbough.Simulation.Content;
using Starbough.Simulation.Frames;
using Starbough.Simulation.Gravity;
using Starbough.Simulation.Mathematics;
using Starbough.Simulation.Physics;

namespace Starbough.Simulation.Tests.Content;

/// <summary>
/// Safford Enlil's host (content/models/enlil-host.glb, the content tool's <c>asteroid enlil</c>): a rubble pile with
/// a triangle-mesh surface and mascon gravity, carrying the habitat anchor that the station's frame sits on.
/// </summary>
public class AsteroidModelTests
{
    private const double Density = 2000, G = 6.6743e-11, Dt = 1.0 / 60;

    /// <summary>The arc-module's reach from its hub: radially, and along its axis (its bounds, local z ±10.5).</summary>
    private const double ArcReach = 135, ArcHalfDepth = 11.75;

    private static readonly SystemDefinition Enlil = SystemDefinition.Load(Path.Combine(ContentPaths.Root(), "systems", "enlil.system.json"));
    private static readonly ModelLayout Host = ModelLayout.Load(ContentPaths.Model("enlil-host.glb"));
    private static readonly ModelLayout Arc = ModelLayout.Load(ContentPaths.Model("safford-enlil.glb"));
    private static ColliderMesh Rock => Assert.Single(Host.MeshColliders);

    private static ReferenceFrame HostFrame => Enlil.Frames["safford-host"];
    private static GravityField HostField() => GravityField.For(Enlil.Frames, HostFrame, 0);

    /// <summary>A point in the host's coordinates, in the station frame's (centred on the hub, +Z down the pier).</summary>
    private static Vector3d InStation(Vector3d host)
    {
        var station = Enlil.Entries["safford"];
        var at = new Vector3d(station.Position![0], station.Position[1], station.Position[2]);
        var o = station.Orientation!;
        return new Quaterniond(o[0], o[1], o[2], o[3]).InverseRotate(host - at);
    }

    [Fact]
    public void The_rock_is_a_closed_surface_wound_outward()
    {
        var edges = new Dictionary<(int, int), int>();
        for (var i = 0; i < Rock.TriangleCount; i++)
        {
            int[] t = [Rock.Indices[3 * i], Rock.Indices[3 * i + 1], Rock.Indices[3 * i + 2]];
            for (var k = 0; k < 3; k++)
            {
                var edge = (t[k], t[(k + 1) % 3]);
                edges[edge] = edges.GetValueOrDefault(edge) + 1;
            }
        }

        // Closed and consistently wound: every edge is used once each way.
        Assert.All(edges, e => Assert.Equal(1, e.Value));
        Assert.All(edges.Keys, e => Assert.True(edges.ContainsKey((e.Item2, e.Item1))));
        Assert.True(Volume(Rock) > 0, "counter-clockwise from outside gives a positive volume");
    }

    [Fact]
    public void The_mascons_weigh_what_the_rock_holds_at_its_density()
    {
        var cluster = Assert.IsType<MasconCluster>(Assert.Single(HostFrame.GravitySources));
        var gm = cluster.Mascons.Sum(m => m.GravitationalParameter);
        var rockGm = G * Density * Volume(Rock);
        Assert.InRange(gm / rockGm, 0.98, 1.02); // the mesh is a sampled surface, the mascons a sampled volume
        Assert.All(cluster.Mascons, m => Assert.True(m.Position.Length < 1900));
    }

    [Fact]
    public void Far_off_the_rock_pulls_like_a_point_mass()
    {
        var cluster = Assert.IsType<MasconCluster>(Assert.Single(HostFrame.GravitySources));
        var gm = cluster.Mascons.Sum(m => m.GravitationalParameter);
        // The frame's origin is the centre of mass, so 100 km off only the (R/r)² shape terms remain: ~1e-4.
        var com = cluster.Mascons.Aggregate(Vector3d.Zero, (sum, m) => sum + m.Position * m.GravitationalParameter) * (1 / gm);
        Assert.True(com.Length < 0.5, $"centre of mass {com.Length:F2} m off the origin");
        foreach (var direction in new[] { Vector3d.UnitX, Vector3d.UnitY, Vector3d.UnitZ, new Vector3d(1, -1, 1).Normalized() })
        {
            var g = cluster.AccelerationAt(direction * 1e5);
            Assert.InRange(g.Length / (gm / 1e10), 1 - 2e-4, 1 + 2e-4);
            Assert.True(Vector3d.Dot(g.Normalized(), -direction) > 1 - 1e-6);
        }
    }

    [Fact]
    public void Surface_gravity_is_far_too_weak_to_walk_and_not_always_toward_the_centre()
    {
        var field = HostField();
        var settings = new CharacterSettings();
        var tilts = new List<double>();
        for (var i = 0; i < Rock.Vertices.Count; i += 37)
        {
            var v = Rock.Vertices[i];
            var g = field.Evaluate(v + v.Normalized() * 2, Vector3d.Zero).Total;
            Assert.InRange(g.Length, 1e-4, 3e-3);
            Assert.True(g.Length < settings.FloatThreshold);
            Assert.True(Vector3d.Dot(g, v) < 0, "pulls into the rock, roughly");
            tilts.Add(Math.Acos(Vector3d.Dot(g.Normalized(), -v.Normalized())) * 180 / Math.PI);
        }

        // An elongated, lumpy body: in places "down" is well off the line to the centre.
        Assert.True(tilts.Max() > 15, $"largest tilt {tilts.Max():F1}°");
    }

    [Fact]
    public void The_station_sits_on_the_models_hub_marker_with_its_port_down_the_pier()
    {
        var hub = Host.FindMarker("Hub")!.Value;
        Assert.True(InStation(hub.Position).Length < 0.1, $"the system file's station frame is where the model's Hub marker is: {InStation(hub.Position)} off");
        var down = new Quaterniond(Enlil.Entries["safford"].Orientation![0], Enlil.Entries["safford"].Orientation![1], Enlil.Entries["safford"].Orientation![2], Enlil.Entries["safford"].Orientation![3]).Rotate(Vector3d.UnitZ);
        Assert.True(Vector3d.Dot(down, hub.Orientation.Rotate(Vector3d.UnitZ)) > 0.9999, $"port {down} vs marker {hub.Orientation.Rotate(Vector3d.UnitZ)}");

        // The pier's platform: on the axis, under the port, just past the arc's bounds.
        var platform = Host.Colliders.Single(c => c.Name == "PierPlatform-col");
        var top = InStation(platform.Centre) - new Vector3d(0, 0, platform.HalfExtents.Y);
        Assert.True(Math.Abs(top.X) < 0.05 && Math.Abs(top.Y) < 0.05, $"platform top at {top}");
        Assert.InRange(top.Z, ArcHalfDepth + 0.5, ArcHalfDepth + 1.5);
    }

    [Fact]
    public void The_arc_sweeps_clear_of_the_whole_rock_and_everything_on_it()
    {
        // Every rock vertex, and every collider but the pier, lies well beyond the arc's slab (station z ≤ 10.5).
        Assert.All(Rock.Vertices, v => Assert.True(InStation(v).Z > ArcHalfDepth + 30));
        foreach (var box in Host.Colliders.Where(c => !c.Name.StartsWith("Pier", StringComparison.Ordinal)))
        {
            foreach (var corner in Corners(box))
            {
                Assert.True(InStation(corner).Z > ArcHalfDepth + 10, $"{box.Name} reaches up into the arc's path");
            }
        }
    }

    [Fact]
    public void The_hosts_bounds_meet_the_arcs_at_the_pier_top_and_stay_out_of_its_path()
    {
        var station = Enlil.Entries["safford"];
        var o = station.Orientation!;
        var turn = new Quaterniond(o[0], o[1], o[2], o[3]);
        var at = new Vector3d(station.Position![0], station.Position[1], station.Position[2]);
        Vector3d ToHost(Vector3d s) => at + turn.Rotate(s);

        // Overlap on the axis just past the arc's bounds, so floating from the port to the pier hands over cleanly.
        var handover = new Vector3d(0, 0, ArcHalfDepth - 0.1);
        Assert.True(Host.Owns(ToHost(handover)));
        Assert.True(Arc.Owns(handover));

        // Nowhere the arc sweeps, beyond the pier's column of bounds (12 m square), does the host claim.
        for (var r = 20.0; r <= ArcReach; r += 15)
        for (var a = 0.0; a < 2 * Math.PI; a += Math.PI / 12)
        for (var z = -ArcHalfDepth; z <= ArcHalfDepth; z += 3.5)
        {
            Assert.False(Host.Owns(ToHost(new Vector3d(r * Math.Cos(a), r * Math.Sin(a), z))), $"host claims r {r}, z {z}");
        }
    }

    [Fact]
    public void A_crate_let_go_above_the_raft_drifts_down_and_stays_on_it()
    {
        using var space = new FramePhysicsSpace(Host.Colliders, Host.MeshColliders) { Gravity = HostField() };
        var spawn = Host.FindMarker("Spawn")!.Value;
        var crate = space.AddBox(spawn.Position + spawn.Up * 1.3, spawn.Orientation, Vector3d.Zero, new Vector3d(0.6, 0.6, 0.6), 20);
        for (var i = 0; i < 180 * 60; i++)
        {
            space.Step(Dt);
        }

        // Under a millimetre per second squared it takes about a minute to come down, and then it rocks and slides
        // on the raft for minutes more: on it (no higher than its corner), not far from below where it was let go.
        var (p, v, o) = space.GetState(crate);
        var offset = p - spawn.Position;
        var height = Vector3d.Dot(offset, spawn.Up);
        Assert.True((offset - spawn.Up * height).Length < 2, $"slid {(offset - spawn.Up * height).Length:F2} m");
        Assert.True(v.Length < 0.02, $"speed {v.Length:G3}");
        Assert.True(height is > 0.25 and < 0.55,
            $"height {Vector3d.Dot(p - spawn.Position, spawn.Up):F3}, speed {v.Length:G3}, tilt {Math.Acos(Math.Abs(Vector3d.Dot(o.Rotate(Vector3d.UnitY), spawn.Up))) * 180 / Math.PI:F1}°, spin {space.GetAngularVelocity(crate).Length:G3}"); // resting on the raft
        Assert.True(v.Length < 0.01, $"speed {v.Length}");
    }

    [Fact]
    public void A_ball_on_the_far_side_falls_onto_the_rock_not_through_it()
    {
        using var space = new FramePhysicsSpace(Host.Colliders, Host.MeshColliders) { Gravity = HostField() };
        var site = Host.FindMarker("Spawn")!.Value.Position;
        var far = Rock.Vertices.MinBy(v => Vector3d.Dot(v.Normalized(), site.Normalized()));
        var ball = space.AddSphere(far + far.Normalized() * 1.5, Vector3d.Zero, 0.3, 10);
        for (var i = 0; i < 90 * 60; i++)
        {
            space.Step(Dt);
        }

        var (p, _, _) = space.GetState(ball);
        Assert.True(p.Length > far.Length - 1, "still outside the surface");
        Assert.True((p - far).Length < 3, "came down where it was let go, near enough");
        var hit = space.RayCast(p, -p.Normalized(), 5);
        Assert.NotNull(hit);
        Assert.True(hit.Value.Distance < 0.5, $"resting on the rock, {hit.Value.Distance:F2} m above it");
    }

    /// <summary>Volume of a closed, outward-wound mesh (sum of signed tetrahedra from the origin).</summary>
    private static double Volume(ColliderMesh mesh)
    {
        var sum = 0.0;
        for (var i = 0; i < mesh.TriangleCount; i++)
        {
            var (a, b, c) = mesh.Triangle(i);
            sum += Vector3d.Dot(a, Vector3d.Cross(b, c)) / 6;
        }

        return sum;
    }

    private static IEnumerable<Vector3d> Corners(OrientedBox box)
    {
        foreach (var x in new[] { -1, 1 })
        foreach (var y in new[] { -1, 1 })
        foreach (var z in new[] { -1, 1 })
        {
            yield return box.Centre + box.AxisX * (x * box.HalfExtents.X) + box.AxisY * (y * box.HalfExtents.Y) + box.AxisZ * (z * box.HalfExtents.Z);
        }
    }
}
