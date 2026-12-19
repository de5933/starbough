using System.Numerics;

namespace Starbough.ContentTool;

/// <summary>
/// Ship dimensions in metres. The ship's thrust axis is local +Y (fore); under thrust "down" is aft, so the
/// decks are stacked along Y with their floors facing +Y. The origin is the turning point for flips.
/// </summary>
public sealed record ShipParameters(
    float HalfWidth,
    float CargoFloor,
    float MidFloor,
    float TopFloor,
    float Ceiling,
    float AirlockLength,
    float AirlockHalfSize)
{
    public static readonly ShipParameters Default = new(
        HalfWidth: 4, CargoFloor: -4, MidFloor: 0, TopFloor: 4, Ceiling: 8,
        AirlockLength: 2, AirlockHalfSize: RingLayout.PortHalfSize);

    /// <summary>The aft end of the airlock tube: the docking port.</summary>
    public float PortY => CargoFloor - Shell - AirlockLength;

    internal const float Shell = 0.3f;
}

/// <summary>
/// Lays out a small torch ship: a cargo deck, a mid deck and a glazed top deck in a square hull, a ladder
/// through hatches in the floors, an airlock tube on the axis below the cargo deck (a hatch in the cargo floor,
/// an outer door near its aft end, which docks with the ring's hub port, and a ladder between), static containers and loose crates in the hold, a flight deck with the pilot's seat,
/// crew seats, and a bounds box.
/// </summary>
public static class ShipLayout
{
    private const float Shell = ShipParameters.Shell;

    // Ladder against the +X wall, climbing +Y through hatches in the mid and top floors.
    private const float HatchMinX = 2.3f, HatchHalfZ = 0.9f, RungX = 3.8f, LadderLineX = RungX - 0.4f;

    // The flight deck's console: centre line (z), against the south wall's inner face (z = −4).
    private const float ConsoleZ = -3.5f;

    // Side windows on the mid and top decks, in every wall: sill height, height and half-width.
    private const float WindowSill = 1.0f, WindowHeight = 1.6f, WindowHalfWidth = 2.8f;

    public static BoxModel Build(ShipParameters p)
    {
        var boxes = new List<BoxNode>();
        var markers = new List<MarkerNode>();
        var w = p.HalfWidth;

        // Floors: the cargo floor (the aft hull) has the airlock opening, the others the ladder hatch.
        var port = p.AirlockHalfSize;
        Floor(boxes, "CargoFloor", "ShipDeck", p.CargoFloor, w, -port, port, -port, port);
        Floor(boxes, "MidFloor", "ShipDeck", p.MidFloor, w, HatchMinX, w, -HatchHalfZ, HatchHalfZ);
        Floor(boxes, "TopFloor", "ShipDeck", p.TopFloor, w, HatchMinX, w, -HatchHalfZ, HatchHalfZ);
        boxes.Add(Box("Canopy-col", "Glass", new Vector3(0, p.Ceiling + Shell / 2, 0), new Vector3(2 * (w + Shell), Shell, 2 * (w + Shell))) with { Inside = -Vector3.UnitY });

        // Hull walls from the aft hull to the canopy, with a band of windows on the mid and top decks.
        // The W and E walls overlap the corners; the S and N walls fit between them.
        var bottom = p.CargoFloor - Shell;
        var top = p.Ceiling + Shell;
        var bands = new[] { p.MidFloor, p.TopFloor }.Select(f => (Low: f + WindowSill, High: f + WindowSill + WindowHeight)).ToArray();
        foreach (var side in new[] { -1, 1 })
        {
            var x = side * (w + Shell / 2);
            Wall(boxes, side < 0 ? "W" : "E", w + Shell, bottom, top, bands, -side * Vector3.UnitX, (u, v, size) => (new Vector3(x, v, u), new Vector3(Shell, size.Y, size.X)));
            var z = side * (w + Shell / 2);
            Wall(boxes, side < 0 ? "S" : "N", w, bottom, top, bands, -side * Vector3.UnitZ, (u, v, size) => (new Vector3(u, v, z), new Vector3(size.X, size.Y, Shell)));
        }

        // Airlock tube below the cargo floor; its aft end is open (the docking port).
        var tubeY = (bottom + p.PortY) / 2;
        foreach (var side in new[] { -1, 1 })
        {
            boxes.Add(Box($"Airlock{(side < 0 ? "W" : "E")}-col", "Hull", new Vector3(side * (port + Shell / 2), tubeY, 0), new Vector3(Shell, p.AirlockLength, 2 * (port + Shell))));
            boxes.Add(Box($"Airlock{(side < 0 ? "S" : "N")}-col", "Hull", new Vector3(0, tubeY, side * (port + Shell / 2)), new Vector3(2 * port, p.AirlockLength, Shell)));
        }

        // The airlock's doors: a hatch in the cargo floor (sliding east into the floor slab, its top just under the
        // floor's) and an outer door half a metre in from the port (sliding west through a slot into a housing on the
        // tube's side). Doors slide along their local +X by their width (content/README.md).
        var leaf = 2 * port + 0.2f; // overlapping the opening's edges by 10 cm
        boxes.Add(Box("Airlock.Ship.Inner-door", "Door", new Vector3(0, p.CargoFloor - 0.07f, 0), new Vector3(leaf, 0.1f, leaf)));
        var outerY = p.PortY + 0.5f;
        boxes.Add(new BoxNode("Airlock.Ship.Outer-door", "Door", new Vector3(0, outerY, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI), new Vector3(leaf, 0.1f, leaf)));
        var housingInner = port + Shell; // the tube wall's outer face
        var housingOuter = 1.5f * leaf + 0.1f; // past the open leaf's far edge
        boxes.Add(Box("AirlockHousing-col", "Hull", new Vector3(-(housingInner + housingOuter) / 2, outerY, 0), new Vector3(housingOuter - housingInner, 0.3f, 2 * (port + Shell))));

        // A ladder up the tube's north wall, from the outer door to a metre above the cargo floor, so the airlock can
        // be climbed out of under thrust. Its rails stop short of the hatch.
        var tubeLadderBottom = outerY + 0.05f;
        var tubeLadderTop = p.CargoFloor + 1.0f;
        var railTop = p.CargoFloor - 0.15f;
        var railZ = port - 0.08f;
        foreach (var side in new[] { -1, 1 })
        {
            boxes.Add(Box($"AirlockLadderRail{(side < 0 ? "W" : "E")}", "Ladder", new Vector3(side * 0.3f, (tubeLadderBottom + railTop) / 2, railZ), new Vector3(0.06f, railTop - tubeLadderBottom, 0.06f)));
        }

        var tubeRung = 0;
        for (var y = tubeLadderBottom + 0.3f; y < railTop; y += 0.35f)
        {
            boxes.Add(Box($"AirlockLadderRung.{tubeRung++:000}", "Ladder", new Vector3(0, y, railZ), new Vector3(0.6f, 0.04f, 0.04f)));
        }

        // Climb +Y; the rungs 0.4 m along local +X (here north) from the centre line.
        boxes.Add(new BoxNode("AirlockTube-ladder", "Ladder", new Vector3(0, (tubeLadderBottom + tubeLadderTop) / 2, railZ - 0.4f),
            BoxModel.Basis(Vector3.UnitZ, Vector3.UnitY, -Vector3.UnitX), new Vector3(1.2f, tubeLadderTop - tubeLadderBottom, 1.6f)));

        // Engines at the aft corners (visual only).
        foreach (var (sx, sz) in new[] { (-1, -1), (-1, 1), (1, -1), (1, 1) })
        {
            boxes.Add(Box($"Engine.{(sx < 0 ? "W" : "E")}{(sz < 0 ? "S" : "N")}", "Engine", new Vector3(sx * (w - 1), bottom - 0.9f, sz * (w - 1)), new Vector3(1.6f, 1.8f, 1.6f)));
        }

        // Ladder from the cargo floor up through both hatches to 1.5 m above the top floor.
        var ladderBottom = p.CargoFloor;
        var ladderTop = p.TopFloor + 1.5f;
        var ladderY = (ladderBottom + ladderTop) / 2;
        var ladderLen = ladderTop - ladderBottom;
        foreach (var side in new[] { -1, 1 })
        {
            boxes.Add(Box($"LadderRail{(side < 0 ? "S" : "N")}", "Ladder", new Vector3(RungX, ladderY, side * 0.3f), new Vector3(0.06f, ladderLen, 0.06f)));
        }

        var rung = 0;
        for (var y = ladderBottom + 0.3f; y < ladderTop; y += 0.35f)
        {
            boxes.Add(Box($"LadderRung.{rung++:000}", "Ladder", new Vector3(RungX, y, 0), new Vector3(0.04f, 0.04f, 0.6f)));
        }

        // Climbable volume: climb +Y; rungs 0.4 m along local +X from the centre line.
        boxes.Add(Box("Shaft-ladder", "Ladder", new Vector3(LadderLineX, ladderY, 0), new Vector3(1.6f, ladderLen, 2 * HatchHalfZ)));

        // Hold: two fixed containers against the -X wall, loose crates in the opposite corner.
        foreach (var side in new[] { -1, 1 })
        {
            boxes.Add(Box($"Container.{(side < 0 ? "S" : "N")}-col", "Cargo", new Vector3(-w + 1.3f, p.CargoFloor + 0.6f, side * 2.6f), new Vector3(2.4f, 1.2f, 2.4f)));
        }

        var crateY = p.CargoFloor + 0.35f; // 0.6 m crates, a few centimetres clear of the floor
        var crate = 0;
        foreach (var x in new[] { 1.9f, 2.7f }) // clear of the airlock opening (|x| < 1.2) and the ladder rails (x ≈ 3.8)
        {
            foreach (var z in new[] { -2.6f, -3.4f })
            {
                markers.Add(new MarkerNode($"Crate.{crate++:000}", new Vector3(x, crateY, z), Quaternion.Identity));
            }
        }

        markers.Add(new MarkerNode($"Crate.{crate++:000}", new Vector3(-2, p.MidFloor + 0.35f, 2), Quaternion.Identity));

        // Flight deck (the top deck, under the canopy): the pilot's seat and the co-pilot's, facing the south (−Z)
        // window over a console, clear of the ladder hatch (x > 2.3).
        var seatY = p.TopFloor + ChairLayout.SeatHeight;
        ChairLayout.Add(boxes, markers, "Seat.Pilot", "Pilot", new Vector3(0, seatY, ConsoleZ + 1.2f), Vector3.UnitY, -Vector3.UnitZ);
        ChairLayout.Add(boxes, markers, "Seat.000", "CoPilot", new Vector3(-1.6f, seatY, ConsoleZ + 1.2f), Vector3.UnitY, -Vector3.UnitZ);
        boxes.Add(Box("Console-col", "Console", new Vector3(-0.8f, p.TopFloor + 0.5f, ConsoleZ), new Vector3(3.2f, 1.0f, 0.5f)));

        // Mid deck: two crew seats against the west (−X) wall, facing east.
        foreach (var (z, i) in new[] { (-1f, 1), (1f, 2) })
        {
            ChairLayout.Add(boxes, markers, $"Seat.{i:000}", $"Crew{i}", new Vector3(-w + 0.8f, p.MidFloor + ChairLayout.SeatHeight, z), Vector3.UnitY, Vector3.UnitX);
        }

        // The docking port, facing aft (local -Z of the marker points along -Y), up along the tube.
        markers.Add(new MarkerNode("Dock", new Vector3(0, p.PortY, 0), BoxModel.Basis(Vector3.UnitX, Vector3.UnitZ, -Vector3.UnitY)));

        // The ship's frame owns its hull and airlock, reaching a little past the port to overlap the ring's.
        var boundsBottom = p.PortY - 0.3f;
        var boundsTop = top + 0.3f;
        boxes.Add(Box("Hull-bounds", "Bounds", new Vector3(0, (boundsBottom + boundsTop) / 2, 0), new Vector3(2 * (w + 0.6f), boundsTop - boundsBottom, 2 * (w + 0.6f))));

        return new BoxModel(boxes, markers);
    }

    /// <summary>
    /// A hull wall as panels round its windows: solid from <paramref name="bottom"/> to <paramref name="top"/>
    /// except for one glazed window in each band. <paramref name="place"/> maps a panel's centre (u along the
    /// wall, v = y) and its size in (u, v) to a position and box size. The windows are seen through from
    /// <paramref name="inside"/>.
    /// </summary>
    private static void Wall(List<BoxNode> boxes, string side, float halfLength, float bottom, float top,
        (float Low, float High)[] bands, Vector3 inside, Func<float, float, Vector2, (Vector3 Position, Vector3 Size)> place)
    {
        var panel = 0;
        void Add(string name, string material, float u0, float u1, float v0, float v1)
        {
            if (u1 - u0 < 0.01f || v1 - v0 < 0.01f)
            {
                return;
            }

            var (position, size) = place((u0 + u1) / 2, (v0 + v1) / 2, new Vector2(u1 - u0, v1 - v0));
            boxes.Add(Box(name, material, position, size) with { Inside = inside });
        }

        var below = bottom;
        for (var i = 0; i < bands.Length; i++)
        {
            var (low, high) = bands[i];
            Add($"Hull{side}.{panel++}-col", "Hull", -halfLength, halfLength, below, low);
            Add($"Hull{side}.{panel++}-col", "Hull", -halfLength, -WindowHalfWidth, low, high);
            Add($"Hull{side}.{panel++}-col", "Hull", WindowHalfWidth, halfLength, low, high);
            Add($"Window{side}.{i}-col", "Glass", -WindowHalfWidth, WindowHalfWidth, low, high);
            below = high;
        }

        Add($"Hull{side}.{panel}-col", "Hull", -halfLength, halfLength, below, top);
    }

    /// <summary>A floor slab (top surface at <paramref name="y"/>) over ±<paramref name="half"/> in X and Z, with one rectangular opening.</summary>
    private static void Floor(List<BoxNode> boxes, string name, string material, float y, float half,
        float holeMinX, float holeMaxX, float holeMinZ, float holeMaxZ)
    {
        var cy = y - Shell / 2;
        void Add(string suffix, float x0, float x1, float z0, float z1)
        {
            if (x1 - x0 > 0.01f && z1 - z0 > 0.01f)
            {
                boxes.Add(Box($"{name}{suffix}-col", material, new Vector3((x0 + x1) / 2, cy, (z0 + z1) / 2), new Vector3(x1 - x0, Shell, z1 - z0)));
            }
        }

        Add("W", -half, holeMinX, -half, half);
        Add("E", holeMaxX, half, -half, half);
        Add("S", holeMinX, holeMaxX, -half, holeMinZ);
        Add("N", holeMinX, holeMaxX, holeMaxZ, half);
    }

    private static BoxNode Box(string name, string material, Vector3 position, Vector3 size) =>
        new(name, material, position, Quaternion.Identity, size);
}
