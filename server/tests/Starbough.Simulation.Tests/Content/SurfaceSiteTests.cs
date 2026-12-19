using Starbough.Simulation.Content;
using Starbough.Simulation.Frames;
using Starbough.Simulation.Gravity;
using Starbough.Simulation.Mathematics;

namespace Starbough.Simulation.Tests.Content;

/// <summary>
/// Ereshkigal's settlement site (content/models/ereshkigal-site.glb, the content tool's <c>surface ereshkigal</c>):
/// terrain curved with the planet, the night side, the planet's gravity, and the settlement's works.
/// </summary>
public class SurfaceSiteTests
{
    private const double Radius = 4.1425e6, SurfaceGravity = 9.29;

    // The tool's layout (SurfaceLayout): the ramp's cut, the hall, the radiators.
    private const double RampHalfWidth = 3, CorridorEndZ = 16, HallFloor = -8.5, HallCeilingTop = -3.1, HallZ = 40, HallHalf = 12;

    private static readonly SystemDefinition Enlil = SystemDefinition.Load(Path.Combine(ContentPaths.Root(), "systems", "enlil.system.json"));
    private static readonly ModelLayout Site = ModelLayout.Load(ContentPaths.Model("ereshkigal-site.glb"));
    private static ColliderMesh Terrain => Assert.Single(Site.MeshColliders);

    private static double RampTopZ => CorridorEndZ + HallFloor / Math.Tan(10 * Math.PI / 180);

    [Fact]
    public void The_planet_is_drawn_in_the_colour_of_the_sites_ground()
    {
        var model = SharpGLTF.Schema2.ModelRoot.Load(ContentPaths.Model("ereshkigal-site.glb"));
        var ground = model.LogicalNodes.Single(n => n.Name == "Terrain-colmesh").Mesh.Primitives.Single().Material;
        var colour = ground.FindChannel("BaseColor")!.Value.Color;
        var body = Enlil.Entries["ereshkigal"].Body!.Colour!;
        Assert.Equal(colour.X, body[0], 3);
        Assert.Equal(colour.Y, body[1], 3);
        Assert.Equal(colour.Z, body[2], 3);
    }

    [Fact]
    public void The_site_frame_sits_on_the_planets_surface_with_up_pointing_straight_out()
    {
        var site = FrameKinematics.Of(Enlil.Frames["ereshkigal-site"], 0);
        var planet = FrameKinematics.Of(Enlil.Frames["ereshkigal"], 0);
        var offset = site.Position - planet.Position;
        Assert.InRange(offset.Length - Radius, -300, 300);
        Assert.True(Vector3d.Dot(site.Orientation.Rotate(Vector3d.UnitY), offset.Normalized()) > 1 - 1e-9);
    }

    [Fact]
    public void The_settlement_is_on_the_night_side_where_the_planet_hides_the_white_dwarf()
    {
        var site = FrameKinematics.Of(Enlil.Frames["ereshkigal-site"], 0);
        var star = FrameKinematics.Of(Enlil.Frames["enlil-a"], 0);
        var up = site.Orientation.Rotate(Vector3d.UnitY);
        var toStar = (star.Position - site.Position).Normalized();
        Assert.InRange(Math.Acos(Vector3d.Dot(up, toStar)) * 180 / Math.PI, 110, 150); // 33° from the antistellar point: the star 57° under the horizon
    }

    [Fact]
    public void Standing_on_the_pad_you_weigh_what_Ereshkigal_says_less_its_spin_and_the_white_dwarfs_tide()
    {
        // Ereshkigal turns once per orbit (n² = GM★/a³). Upward, the spin's centrifugal term gives n²R cos²(latitude)
        // and the white dwarf's tide n²R (3cos²θ − 1), θ from the sub- or antistellar point: about 0.06 m/s² here.
        foreach (var t in new[] { 0, 5e4, 1e7 })
        {
            var field = GravityField.For(Enlil.Frames, Enlil.Frames["ereshkigal-site"], t);
            var spawn = Site.FindMarker("Spawn")!.Value;
            var g = field.Evaluate(spawn.Position, Vector3d.Zero).Total;

            var planet = FrameKinematics.Of(Enlil.Frames["ereshkigal"], t).Position;
            var up = (FrameKinematics.Of(Enlil.Frames["ereshkigal-site"], t).Position - planet).Normalized();
            var axis = FrameKinematics.Of(Enlil.Frames["ereshkigal-surface"], t).AngularVelocity;
            var n2 = axis.LengthSquared;
            var cosLatitude2 = 1 - Math.Pow(Vector3d.Dot(up, axis.Normalized()), 2);
            var cosTheta = Vector3d.Dot(up, (FrameKinematics.Of(Enlil.Frames["enlil-a"], t).Position - planet).Normalized());
            var expected = SurfaceGravity - n2 * Radius * (cosLatitude2 + 3 * cosTheta * cosTheta - 1);

            Assert.InRange(SurfaceGravity - expected, 0.04, 0.08);
            Assert.Equal(expected, g.Length, 0.003);
            Assert.True(Vector3d.Dot(g.Normalized(), -Vector3d.UnitY) > Math.Cos(0.5 * Math.PI / 180));
        }
    }

    [Fact]
    public void The_terrain_faces_up_and_follows_the_planets_curve()
    {
        for (var i = 0; i < Terrain.TriangleCount; i += 11)
        {
            var (a, b, c) = Terrain.Triangle(i);
            Assert.True(Vector3d.Cross(b - a, c - a).Y > 0, "counter-clockwise seen from above");
        }

        // Out at the edge the ground has dropped by about d²/2R under the levelled settlement, give or take the relief.
        var far = Terrain.Vertices.Where(v => Math.Abs(v.X) > 5700 && Math.Abs(v.Z) < 100).ToList();
        Assert.NotEmpty(far);
        Assert.All(far, v => Assert.InRange(v.Y, -5800.0 * 5800 / (2 * Radius) - 150, 150));
    }

    [Fact]
    public void The_ramp_is_cut_into_the_ground_from_the_surface_down_to_the_corridor()
    {
        // No terrain over the cut.
        for (var i = 0; i < Terrain.TriangleCount; i++)
        {
            var (a, b, c) = Terrain.Triangle(i);
            var centre = (a + b + c) * (1.0 / 3);
            Assert.False(Math.Abs(centre.X) < RampHalfWidth && centre.Z > RampTopZ && centre.Z < CorridorEndZ, $"terrain over the cut at {centre}");
        }

        // The ramp's top surface runs from the ground at its north end to the corridor floor.
        var ramp = Site.Colliders.Single(c => c.Name == "Ramp-col");
        var top = ramp.AxisY * ramp.HalfExtents.Y;
        var north = ramp.Centre + top - ramp.AxisZ * ramp.HalfExtents.Z;
        var south = ramp.Centre + top + ramp.AxisZ * ramp.HalfExtents.Z;
        Assert.Equal(RampTopZ, north.Z, 0.01);
        Assert.Equal(0, north.Y, 0.05);
        Assert.Equal(CorridorEndZ, south.Z, 0.01);
        Assert.Equal(HallFloor, south.Y, 0.01);
    }

    [Fact]
    public void The_hall_is_buried_under_two_to_three_metres_of_regolith()
    {
        var over = Terrain.Vertices.Where(v => Math.Abs(v.X) < HallHalf && Math.Abs(v.Z - HallZ) < HallHalf).ToList();
        Assert.NotEmpty(over);
        Assert.All(over, v => Assert.InRange(v.Y - HallCeilingTop, 2.5, 3.5));
    }

    [Fact]
    public void The_radiator_fields_add_up_to_the_canon_area()
    {
        var area = Site.Colliders.Where(c => c.Name.StartsWith("Radiator.", StringComparison.Ordinal)).Sum(c => 4 * c.HalfExtents.X * c.HalfExtents.Z);
        Assert.InRange(area, 0.95 * 104_000, 1.05 * 104_000);
    }

    [Fact]
    public void Walls_and_bounds_close_the_patch_so_nobody_walks_off_its_edge()
    {
        var walls = Site.Colliders.Where(c => c.Name.StartsWith("Edge", StringComparison.Ordinal)).ToList();
        Assert.Equal(4, walls.Count);
        var bounds = Assert.Single(Site.Bounds);
        var reach = Terrain.Vertices.Max(v => Math.Max(Math.Abs(v.X), Math.Abs(v.Z)));
        // The walls stand inside the terrain's edge, and the bounds stop at the walls.
        Assert.All(walls, w => Assert.True(Math.Max(Math.Abs(w.Centre.X), Math.Abs(w.Centre.Z)) + 5 < reach));
        Assert.True(bounds.HalfExtents.X < reach && bounds.HalfExtents.Z < reach);
        Assert.True(bounds.HalfExtents.Y > 25_000, "high enough that climbing on RCS stays in the site");
    }
}
