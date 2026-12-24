using Starbough.Simulation.Characters;
using Starbough.Simulation.Content;
using Starbough.Simulation.Frames;
using Starbough.Simulation.Gravity;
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

    private static Vector3d RootPosition(SystemDefinition system, string frame, double time = 0) => FrameKinematics.Of(system.Frames[frame], time).Position;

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
        Assert.InRange(system.TravelPoints.Count, 4, 10);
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
                // Open space: clear of the frame's own structure (a station's spine or anchors), and outside every body.
                if (frame.Model is { } own)
                {
                    var local = Vec(point.Position!);
                    Assert.DoesNotContain(ModelLayout.Load(Path.Combine(ContentPaths.Root(), own)).Colliders, c => c.Contains(local));
                }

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
                        Assert.True((at - RootPosition(system, id)).Length > entry.Body!.Radius + 10, $"{point.Id} is inside or on {id}"); // stations stand on their hosts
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
            var body = point.FaceToward!;
            Assert.Null(point.Facing);
            Assert.NotNull(system.Entries[body].Body);
            var toBody = (RootPosition(system, body) - RootPosition(system, point.Frame)).Normalized();
            var distance = Distance(system, body, point.Frame) / Radius(system, body);
            Assert.InRange(distance, 2.5, 5); // the body fills a good part of the view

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
    [InlineData("danu", "danu-star-a", "danu-star-b", 656)]
    [InlineData("enlil", "enlil-a", "enlil-b", 29.56)]
    public void Binary_stars_orbit_their_barycentre_on_opposite_sides_at_the_bible_separation(string world, string a, string b, double au)
    {
        var system = Load(world);
        var gmA = ((PointMass)system.Frames[a].GravitySources[0]).GravitationalParameter;
        var gmB = ((PointMass)system.Frames[b].GravitySources[0]).GravitationalParameter;
        var d = Distance(system, a, b);
        Relative(au * Au, d, 1e-3);
        var period = 2 * Math.PI * Math.Sqrt(Math.Pow(d, 3) / (gmA + gmB));
        Assert.Equal(period, ((KeplerMotion)system.Frames[a].Motion).Period, period * 1e-6);
        Assert.Equal(period, ((KeplerMotion)system.Frames[b].Motion).Period, period * 1e-6);

        foreach (var t in new[] { 0, period / 7, period / 2 })
        {
            var ra = FrameKinematics.Of(system.Frames[a], t).Position;
            var rb = FrameKinematics.Of(system.Frames[b], t).Position;
            Relative(d, (ra - rb).Length, 1e-9);
            Assert.True((ra * gmA + rb * gmB).Length < 1e-6 * d * (gmA + gmB), "the barycentre stays at the origin");
        }
    }

    [Theory]
    [MemberData(nameof(Worlds))]
    public void Viewpoints_and_stations_are_in_free_fall(string world)
    {
        // Open-space frames ride orbits (or, at Ereshkigal, its L1 and L2 points), so a body there floats: what is
        // left is the tide of what their body orbits, and at a Safford station the host's own pull (at most Enlil's
        // rubble pile, under a millimetre per second squared).
        var system = Load(world);
        foreach (var t in new[] { 0.0, 4e4, 3e6 })
        {
            foreach (var frame in system.Frames.Frames.Where(f => f.Id.EndsWith("-view", StringComparison.Ordinal) || f.Id == "safford"))
            {
                var felt = GravityField.For(system.Frames, frame, t).Evaluate(Vector3d.Zero, Vector3d.Zero).Static.Length;
                Assert.True(felt < 0.01, $"{frame.Id} at t = {t}: {felt:G3} m/s²");
            }
        }
    }

    [Fact]
    public void Ereshkigal_turns_once_per_orbit_and_its_night_view_stays_in_its_shadow()
    {
        var system = Load("enlil");
        var orbit = (KeplerMotion)system.Frames["ereshkigal"].Motion;
        Assert.Equal(-orbit.Period, 2 * Math.PI / system.Frames["ereshkigal-surface"].SampleMotion(0).AngularVelocity.Z, 1e-6);

        foreach (var t in new[] { 0, orbit.Period / 3, orbit.Period * 40.6 })
        {
            var view = RootPosition(system, "ereshkigal-night-view", t);
            var toStar = (RootPosition(system, "enlil-a", t) - view).Normalized();
            var toPlanet = RootPosition(system, "ereshkigal", t) - view;
            var halfAngle = Math.Asin(Radius(system, "ereshkigal") / toPlanet.Length);
            Assert.True(Math.Acos(Vector3d.Dot(toStar, toPlanet.Normalized())) < halfAngle / 2, $"Enlil A peeks out at t = {t}");

            var site = FrameKinematics.Of(system.Frames["ereshkigal-site"], t);
            var siteUp = site.Orientation.Rotate(Vector3d.UnitY);
            Assert.True(Vector3d.Dot(siteUp, (RootPosition(system, "enlil-a", t) - site.Position).Normalized()) < -0.5, $"the settlement sees the sun at t = {t}");
        }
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

    private static Vector3d Direction(double[] v) => new Vector3d(v[0], v[1], v[2]).Normalized();

    [Fact]
    public void Nova_Reach_sky_is_an_old_E3_elliptical_seen_from_inside_it()
    {
        // Cosmology §1.2, §3.2: a giant elliptical (E3: axis ratio 0.7), old and metal-poor, no young blue stars.
        var sky = Load("nova-reach").Sky!;
        var galaxy = sky.Galaxy![0]; // its body; then a compact nucleus on the same centre
        Assert.Equal("spheroid", galaxy.Type);
        Assert.Equal(0.7, galaxy.AxisRatio!.Value, 6);
        Assert.All(sky.Galaxy, g => Assert.True(Vector3d.Cross(Direction(g.Centre!), Direction(galaxy.Centre!)).Length < 1e-3));
        Assert.InRange(Math.Sqrt(galaxy.Centre!.Sum(c => c * c)), 0.5, 2); // inside the glow, not looking at it from afar
        Assert.InRange(sky.StarTemperature![1], 5000, 6500);
        Assert.InRange(galaxy.Temperature!.Value, 4000, 5500);
    }

    /// <summary>
    /// Cosmology §1.2: SBb, Sc and S0. A disc seen from well off its plane fills a patch of the sky; only from near the
    /// plane, inside it, would it be a Milky Way: a band right round the sky.
    /// </summary>
    [Theory]
    [InlineData("danu", true, true)]
    [InlineData("obatala", true, false)]
    [InlineData("enlil", false, false)]
    public void Disc_galaxies_match_their_type_and_are_seen_from_off_the_plane(string world, bool spiral, bool barred)
    {
        var galaxy = Load(world).Sky!.Galaxy!;
        var disc = Assert.Single(galaxy, g => g.Type == "disc");
        Assert.Equal(spiral, disc.Arms > 0);
        Assert.Equal(spiral, disc.Dust > 0);
        Assert.Equal(spiral, disc.Knots > 0);
        Assert.Equal(barred, disc.Bar > 0);
        var centre = new Vector3d(disc.Centre![0], disc.Centre[1], disc.Centre[2]);
        var height = centre.Length * Math.Sqrt(1 - Math.Pow(Vector3d.Cross(Direction(disc.Centre), Direction(disc.Pole!)).Length, 2));
        Assert.InRange(height, 0.3, 2);
        Assert.All(galaxy, g => Assert.True(Vector3d.Cross(Direction(g.Centre!), Direction(disc.Centre)).Length < 0.01)); // the bulge is at its heart
    }

    [Theory]
    [MemberData(nameof(Worlds))]
    public void Every_body_without_light_of_its_own_has_a_surface(string world)
    {
        Assert.All(Load(world).Entries.Values.Where(e => e.Body is not null), e => Assert.Equal(e.Body!.Luminosity is > 0, e.Body.Surface is null));
    }

    /// <summary>The kinds of world Cosmology §3–§6 describes.</summary>
    [Theory]
    [InlineData("nova-reach", "goibniu", "banded", false)]
    [InlineData("danu", "mannannan", "banded", false)]
    [InlineData("danu", "lugh", "eyeball", true)]
    [InlineData("danu", "boann", "ice", true)]
    [InlineData("obatala", "obatala-b", "molten", true)]
    [InlineData("obatala", "yemoja", "veiled", false)]
    [InlineData("obatala", "olokun", "veiled", false)]
    [InlineData("enlil", "ereshkigal", "rocky", true)]
    public void Planets_look_as_the_bible_describes_them(string world, string id, string type, bool locked)
    {
        var surface = Load(world).Entries[id].Body!.Surface!;
        Assert.Equal((type, locked), (surface.Type, surface.Locked));
    }

    [Fact]
    public void Planets_turn_and_tilt_and_carry_the_marks_the_bible_gives_them()
    {
        var danu = Load("danu");
        var obatala = Load("obatala");
        Assert.Equal(30 * 3600, obatala.Entries["yemoja"].Body!.Surface!.Day);
        Assert.Equal(0, obatala.Entries["yemoja"].Body!.Surface!.Caps);
        Assert.Equal(22, obatala.Entries["olokun"].Body!.Surface!.Tilt);
        Assert.True(danu.Entries["lugh"].Body!.Surface!.Lights > 0); // the terminator belt's settlements
        var ereshkigal = Load("enlil").Entries["ereshkigal"].Body!.Surface!;
        Assert.True(ereshkigal.Scar > 0); // quarries and the mass driver
        Assert.Null(ereshkigal.Atmosphere);
    }

    [Fact]
    public void Goibniu_s_ring_is_thin_and_Mannannan_s_bold()
    {
        var thin = Load("nova-reach").Entries["goibniu"].Body!.Ring!;
        var bold = Load("danu").Entries["mannannan"].Body!.Ring!;
        Assert.Equal((99100 * Km, 113800 * Km), (thin.Inner, thin.Outer));
        Assert.Equal((84636.3 * Km, 148067.9 * Km), (bold.Inner, bold.Outer));
        Assert.True(thin.Opacity < bold.Opacity);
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

        // The habitat hangs off a walkable station frame anchored on its host (Infrastructure §2.1): its hub stands on
        // a pier over the host's surface (the anchor model's raft), or, on a host with a model of its own (Enlil's
        // rubble pile), on the host's pier (AsteroidModelTests) and outside the host's body sphere.
        var station = system.Frames[system.Spawn.Frame].Parent!;
        Assert.True(system.Entries[station.Id].Walkable);
        var host = station.Parent!.Id;
        var clearance = Distance(system, station.Id, host) - Radius(system, host);
        if (system.Entries[host].Model is null)
        {
            Assert.NotNull(system.Entries[station.Id].Model);
            Assert.InRange(clearance, 40, 200);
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
        // Deck 0's floor, 4 m out from the tube's inner wall at 111.8 m (0.5 g there): 0.518 g.
        Assert.InRange(axis, 115.8 - 0.95, 115.8 - 0.85); // capsule centre above the deck
        Assert.InRange(s.Player.Gravity.Total.Length / StandardG, 0.51, 0.52);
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
