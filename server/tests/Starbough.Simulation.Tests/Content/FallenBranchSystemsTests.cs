using Starbough.Simulation.Characters;
using Starbough.Simulation.Content;
using Starbough.Simulation.Frames;
using Starbough.Simulation.Mathematics;
using Starbough.Simulation.World;

namespace Starbough.Simulation.Tests.Content;

/// <summary>
/// The four Fallen Branch worlds (content/systems/*.system.json) against the setting bible's PlanetData.md,
/// Infrastructure.md §2.1/§3 and Cosmology.md. See docs/fallen-branch.md.
/// </summary>
public class FallenBranchSystemsTests
{
    private const double Au = 1.495978707e11, Km = 1e3, SolarRadius = 6.957e8, Sigma = 5.670374419e-8, StandardG = 9.80665;

    public static readonly TheoryData<string> Worlds = new() { "nova-reach", "danu", "obatala", "enlil" };

    private static SystemDefinition Load(string world) => SystemDefinition.Load(Path.Combine(ContentPaths.Root(), "systems", $"{world}.system.json"));

    private static Vector3d RootPosition(SystemDefinition system, string frame) => FrameKinematics.Of(system.Frames[frame], 0).Position;

    private static double Distance(SystemDefinition system, string a, string b) => (RootPosition(system, a) - RootPosition(system, b)).Length;

    private static double Radius(SystemDefinition system, string frame) => system.Entries[frame].Body!.Radius;

    private static void Relative(double expected, double actual, double tolerance = 1e-4) =>
        Assert.True(Math.Abs(actual - expected) <= tolerance * Math.Abs(expected), $"expected {expected:G7}, got {actual:G7}");

    [Theory]
    [MemberData(nameof(Worlds))]
    public void Each_world_loads_with_its_menu_order_spawn_and_travel_points(string world)
    {
        var system = Load(world);
        Assert.Equal(Array.IndexOf(["nova-reach", "danu", "obatala", "enlil"], world) + 1, system.Order);
        Assert.Equal("Spawn", system.Spawn!.Marker);
        Assert.InRange(system.TravelPoints.Count, 4, 8);
        Assert.Equal("safford-deck", system.TravelPoints[0].Id);
        Assert.Equal(system.Spawn.Frame, system.TravelPoints[0].Frame);
    }

    [Theory]
    [MemberData(nameof(Worlds))]
    public void Every_travel_point_is_somewhere_a_player_can_be(string world)
    {
        var system = Load(world);
        foreach (var point in system.TravelPoints)
        {
            var frame = system.Entries[point.Frame];
            Assert.True(frame.Walkable, $"{point.Id}: frame '{point.Frame}' is not walkable");
            if (point.Marker is { } marker)
            {
                Assert.NotNull(frame.Model);
                Assert.NotNull(ModelLayout.Load(Path.Combine(ContentPaths.Root(), frame.Model)).FindMarker(marker));
            }
            else
            {
                // Open space: no model to stand in, nothing to collide with, and outside every body.
                Assert.Null(frame.Model);
                var at = FrameKinematics.Of(system.Frames[point.Frame], 0).ToRoot(new KinematicState(Vec(point.Position!), Vector3d.Zero)).Position;
                foreach (var (id, entry) in system.Entries.Where(e => e.Value.Body is not null))
                {
                    if (entry.Model is { } model)
                    {
                        // A body drawn as a model (an asteroid): clear of the space its model claims.
                        var local = FrameKinematics.Of(system.Frames[id], 0).FromRoot(new KinematicState(at, Vector3d.Zero)).Position;
                        Assert.False(ModelLayout.Load(Path.Combine(ContentPaths.Root(), model)).Owns(local), $"{point.Id} is on {id}");
                    }
                    else
                    {
                        Assert.True((at - RootPosition(system, id)).Length > entry.Body!.Radius + 1000, $"{point.Id} is inside or on {id}");
                    }
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(Worlds))]
    public void Viewpoints_face_their_body_from_its_sunlit_side(string world)
    {
        var system = Load(world);
        foreach (var point in system.TravelPoints.Where(p => p.Frame.EndsWith("-view", StringComparison.Ordinal)))
        {
            var body = system.Frames[point.Frame].Parent!.Id;
            var toBody = (RootPosition(system, body) - RootPosition(system, point.Frame)).Normalized();
            Assert.Equal(1, Vector3d.Dot(Vec(point.Facing!).Normalized(), toBody), 6);
            var distance = Distance(system, body, point.Frame) / Radius(system, body);
            Assert.InRange(distance, 2.5, 4); // the body fills a good part of the view

            var star = system.Entries.Where(e => e.Value.Body?.Luminosity is not null)
                .MinBy(e => Distance(system, e.Key, body)).Key;
            var sunward = Vector3d.Dot(-toBody, (RootPosition(system, star) - RootPosition(system, body)).Normalized());
            Assert.True(point.Id.EndsWith("-night", StringComparison.Ordinal) ? sunward < 0 : sunward > 0.5, $"{point.Id} is on the wrong side of {body}");
        }
    }

    [Theory]
    [MemberData(nameof(Worlds))]
    public void Every_body_has_a_short_display_name_for_its_label(string world)
    {
        var bodies = Load(world).Entries.Values.Where(e => e.Body is not null).ToList();
        Assert.All(bodies, b => Assert.False(string.IsNullOrWhiteSpace(b.Body!.Name), $"{b.Id} has no name"));
        Assert.All(bodies, b => Assert.True(b.Body!.Name!.Length <= 20 && !b.Body.Name.Contains(':'), $"{b.Id}: '{b.Body.Name}' is not a label"));
        Assert.Equal(bodies.Count, bodies.Select(b => b.Body!.Name).Distinct().Count());
    }

    [Theory]
    [InlineData("nova-reach", "nova-reach", 0.733, 4460)]
    [InlineData("danu", "danu-star-a", 0.822, 4830)]
    [InlineData("danu", "danu-star-b", 0.315, 3170)]
    [InlineData("obatala", "obatala", 0.901, 5240)]
    [InlineData("enlil", "enlil-a", 0.009, 15140)]
    [InlineData("enlil", "enlil-b", 0.701, 4390)]
    public void Stars_have_the_bible_radius_and_a_luminosity_from_it_and_their_temperature(string world, string star, double solarRadii, double teff)
    {
        var system = Load(world);
        var r = solarRadii * SolarRadius;
        Relative(r, Radius(system, star));
        Relative(4 * Math.PI * r * r * Sigma * Math.Pow(teff, 4), system.Entries[star].Body!.Luminosity!.Value);
        Assert.Equal(teff, system.Entries[star].Body!.Temperature); // the light's colour
    }

    [Theory]
    [InlineData("nova-reach", "goibniu", "nova-reach", 73424.5, 5.13)]
    [InlineData("nova-reach", "nova-reach-ii", "nova-reach", 4803.3, 0.606)]
    [InlineData("danu", "lugh", "danu-star-a", 6213.3, 0.147)]
    [InlineData("danu", "mannannan", "danu-star-a", 68725.3, 6.04)]
    [InlineData("danu", "danu-f", "danu-star-a", 22303.7, 15.37)]
    [InlineData("obatala", "yemoja", "obatala", 7293.6, 0.452)]
    [InlineData("obatala", "obatala-f", "obatala", 59496.4, 8.07)]
    [InlineData("enlil", "ereshkigal", "enlil-a", 4142.5, 0.015)]
    public void Planets_have_the_bible_radius_and_semi_major_axis(string world, string planet, string star, double radiusKm, double au)
    {
        var system = Load(world);
        Relative(radiusKm * Km, Radius(system, planet));
        Relative(au * Au, Distance(system, planet, star));
    }

    [Theory]
    [InlineData("danu", "boann", "mannannan", 550, 350000)]
    [InlineData("danu", "mannannan-ii", "mannannan", 370.5, 420000)]
    [InlineData("danu", "mannannan-iii", "mannannan", 380, 460000)]
    [InlineData("danu", "safford-host", "mannannan", 31.5, 590000)]
    [InlineData("obatala", "aganju", "olokun", 12.5, 25000)]
    public void Moons_have_the_bible_radius_and_orbital_radius(string world, string moon, string planet, double radiusKm, double orbitKm)
    {
        var system = Load(world);
        Relative(radiusKm * Km, Radius(system, moon));
        Relative(orbitKm * Km, Distance(system, moon, planet));
    }

    [Theory]
    [InlineData("danu", "danu-star-a", "danu-star-b", 148.78, 507.28)]
    [InlineData("enlil", "enlil-a", "enlil-b", 15.32, 14.24)]
    public void Binary_stars_sit_at_their_barycentric_distances_on_opposite_sides(string world, string a, string b, double auA, double auB)
    {
        var system = Load(world);
        Relative(auA * Au, RootPosition(system, a).Length);
        Relative(auB * Au, RootPosition(system, b).Length);
        Relative((auA + auB) * Au, Distance(system, a, b));
    }

    [Fact]
    public void Ereshkigal_orbits_the_white_dwarf_its_equilibrium_temperature_says_so()
    {
        // PlanetData.md: T = Teff √(R★ / 2a) (1 − 0.3)^¼ gives Ereshkigal 517.4 K. Only Enlil A, at its
        // modelled distance, reproduces that; Enlil B, ~29.6 AU away, would leave it near 30 K.
        var system = Load("enlil");
        double Equilibrium(string star, double teff) =>
            teff * Math.Sqrt(Radius(system, star) / (2 * Distance(system, star, "ereshkigal"))) * Math.Pow(0.7, 0.25);
        Assert.Equal(517.4, Equilibrium("enlil-a", 15140), 0);
        Assert.InRange(Equilibrium("enlil-b", 4390), 25, 35);
        Assert.Equal("enlil-a", system.Frames["ereshkigal"].Parent!.Id);
    }

    [Fact]
    public void Safford_Enlil_is_beyond_Ereshkigal_about_0_05_AU_out_and_0_035_AU_from_it()
    {
        var system = Load("enlil");
        Relative(0.05 * Au, Distance(system, "safford-host", "enlil-a"));
        Assert.InRange(Distance(system, "safford-host", "ereshkigal") / Au, 0.035, 0.04);
    }

    [Fact]
    public void Nova_Reach_Safford_moon_orbits_Goibniu_just_outside_its_ring()
    {
        var system = Load("nova-reach");
        Assert.Equal("goibniu", system.Frames["safford-host"].Parent!.Id);
        Assert.InRange(Distance(system, "safford-host", "goibniu"), 113800 * Km, 150000 * Km);
    }

    [Theory]
    [MemberData(nameof(Worlds))]
    public void Safford_spins_at_the_network_standard_for_half_a_g_at_111_8_m(string world)
    {
        var system = Load(world);
        var habitat = system.Entries[system.Spawn!.Frame];
        Assert.Equal("rotating", habitat.Kind);
        var omega = new Vector3d(habitat.AngularVelocity![0], habitat.AngularVelocity[1], habitat.AngularVelocity[2]);
        Relative(2 * Math.PI * 2.000 / 60, omega.Length, 1e-4); // 2.000 rpm
        Relative(0.5 * StandardG, omega.Length * omega.Length * 111.8, 0.005);

        // The habitat hangs off an open-space station frame: a few km above its host body, or, on a host with a model
        // of its own (Enlil's rubble pile), on the host's pier (AsteroidModelTests) and outside the host's body sphere.
        var station = system.Frames[system.Spawn.Frame].Parent!;
        Assert.True(system.Entries[station.Id].Walkable);
        Assert.Null(system.Entries[station.Id].Model);
        var host = station.Parent!.Id;
        var clearance = Distance(system, station.Id, host) - Radius(system, host);
        if (system.Entries[host].Model is null)
        {
            Assert.InRange(clearance, 2 * Km, 10 * Km);
        }
        else
        {
            Assert.True(clearance > 0);
        }
    }

    [Theory]
    [MemberData(nameof(Worlds))]
    public void A_player_spawns_on_the_Safford_deck_at_half_a_g(string world)
    {
        var root = ContentPaths.Root();
        using var game = new GameWorld(Load(world), model => ModelLayout.Load(Path.Combine(root, model)));
        game.AddPlayer("p");
        for (var i = 0; i < 60; i++)
        {
            game.Step(1.0 / 60);
        }

        var s = game.Snapshot().Single(e => e.Id == "p");
        Assert.Equal(game.SpawnFrame.Id, s.Frame);
        Assert.True(s.Player!.Grounded);
        Assert.Equal(CharacterMode.Walking, s.Player.Mode);
        var axis = Math.Sqrt(s.Position.X * s.Position.X + s.Position.Y * s.Position.Y);
        Assert.InRange(axis, 111.8 - 0.95, 111.8 - 0.85); // capsule centre above the deck
        Assert.InRange(s.Player.Gravity.Total.Length / StandardG, 0.49, 0.5);
    }

    [Theory]
    [MemberData(nameof(Worlds))]
    public void Every_travel_point_keeps_a_player_who_teleports_there(string world)
    {
        var root = ContentPaths.Root();
        using var game = new GameWorld(Load(world), model => ModelLayout.Load(Path.Combine(root, model)));
        game.AddPlayer("p");
        foreach (var point in game.System.TravelPoints)
        {
            Assert.True(game.Teleport("p", point.Id), point.Id);
            for (var i = 0; i < 30; i++)
            {
                game.Step(1.0 / 60);
            }

            var s = game.Snapshot().Single(e => e.Id == "p");
            Assert.Equal(point.Frame, s.Frame);
            if (point.Marker is not null)
            {
                Assert.True(s.Player!.Grounded, $"{point.Id}: not standing");
            }
            else
            {
                Assert.True(s.Velocity.Length < 0.01, $"{point.Id}: drifting at {s.Velocity.Length} m/s"); // open space, no gravity yet
            }
        }
    }

    private static Vector3d Vec(double[] v) => new(v[0], v[1], v[2]);
}
