using Starbough.ContentTool;

// Generates placeholder content until real Blender assets exist.
//   dotnet run --project tools/Starbough.ContentTool -- ring ../content/models/ring.glb
//   dotnet run --project tools/Starbough.ContentTool -- ship ../content/models/ship.glb
// Fallen Branch's Safford habitats (111.8 m, 0.5 g at 2 rpm): the full Ring B at Nova Reach, and the
// branch wings' arc-modules at their canon arc angles.
//   dotnet run --project tools/Starbough.ContentTool -- safford-ring ../content/models/safford-ring.glb
//   dotnet run --project tools/Starbough.ContentTool -- safford-arc danu ../content/models/safford-danu.glb
//   (safford-arc takes danu | obatala | enlil, or an arc angle in degrees)
// The player's rigged, animated avatar:
//   dotnet run --project tools/Starbough.ContentTool -- avatar ../content/models/avatar.glb
// Safford Enlil's rubble-pile host with the habitat anchor on it, and its mascon gravity model (a JSON snippet for the
// host frame's "gravity" in the system file, with where the station frame goes):
//   dotnet run --project tools/Starbough.ContentTool -- asteroid enlil ../content/models/enlil-host.glb enlil-host.gravity.json
if (args is ["asteroid", "enlil", var rockPath, var gravityPath])
{
    var p = AsteroidParameters.SaffordEnlil;
    var mascons = AsteroidLayout.Mascons(p);
    var rock = AsteroidLayout.Build(p, mascons, out var placement);
    GlbWriter.Write(rock, "EnlilHost", rockPath);
    var com = (Vector3d)placement.CentreOfMass;
    AsteroidWriter.WriteGravity(gravityPath, mascons.Select(m => m with { Position = m.Position - com }).ToList(), placement);
    Console.WriteLine($"Wrote {rockPath}: {rock.Surfaces[0].Indices.Count / 3} rock triangles, {rock.Boxes.Count} boxes, {rock.Markers.Count} markers");
    Console.WriteLine($"Wrote {gravityPath}: {mascons.Count} mascons, GM {mascons.Sum(m => m.Gm):G6} m³/s²");
    return 0;
}

// Ereshkigal's settlement site: terrain round it and its surface works (a JSON snippet with the site frame's place
// on the planet for the system file):
//   dotnet run --project tools/Starbough.ContentTool -- surface ereshkigal ../content/models/ereshkigal-site.glb ereshkigal-site.json
if (args is ["surface", "ereshkigal", var sitePath, var siteJson])
{
    var site = SurfaceLayout.Build(SurfaceParameters.Ereshkigal, out var placement);
    GlbWriter.Write(site, "EreshkigalSite", sitePath);
    SurfaceWriter.WritePlacement(siteJson, placement);
    Console.WriteLine($"Wrote {sitePath}: {site.Surfaces[0].Indices.Count / 3} terrain triangles, {site.Boxes.Count} boxes, {site.Markers.Count} markers");
    Console.WriteLine($"Wrote {siteJson}: site at {placement.Position.Length - SurfaceParameters.Ereshkigal.PlanetRadius:F1} m above the planet's radius");
    return 0;
}

if (args is ["avatar", var avatarPath])
{
    AvatarWriter.Write(avatarPath);
    Console.WriteLine($"Wrote {avatarPath}: {AvatarLayout.Joints.Length} joints, {AvatarLayout.Parts.Length} boxes, {AvatarLayout.Clips.Length} clips");
    return 0;
}

var arcs = new Dictionary<string, float>
{
    ["danu"] = 33.9f,
    ["obatala"] = 20.3f,
    ["enlil"] = 11.3f,
};

(string Name, Func<BoxModel> Build, string Output)? kind = args switch
{
    ["ring", var output] => ("Ring", () => RingLayout.Build(RingParameters.Default), output),
    ["ship", var output] => ("Ship", () => ShipLayout.Build(ShipParameters.Default), output),
    ["safford-ring", var output] => ("SaffordRing", () => RingLayout.Build(RingParameters.Safford), output),
    ["safford-arc", var arc, var output] when ArcDegrees(arc) is { } degrees =>
        ("SaffordArc", () => RingLayout.Build(RingParameters.SaffordArc(degrees)), output),
    _ => null,
};

if (kind is not { } k)
{
    Console.Error.WriteLine("usage: Starbough.ContentTool (ring | ship | safford-ring | avatar) <output.glb>");
    Console.Error.WriteLine("       Starbough.ContentTool safford-arc (danu | obatala | enlil | <degrees>) <output.glb>");
    Console.Error.WriteLine("       Starbough.ContentTool asteroid enlil <output.glb> <gravity.json>");
    Console.Error.WriteLine("       Starbough.ContentTool surface ereshkigal <output.glb> <site.json>");
    return 1;
}

var model = k.Build();
GlbWriter.Write(model, k.Name, k.Output);
Console.WriteLine($"Wrote {k.Output}: {model.Boxes.Count} boxes, {model.Markers.Count} markers");
return 0;

float? ArcDegrees(string arc) =>
    arcs.TryGetValue(arc, out var named) ? named
    : float.TryParse(arc, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) && d is > 0 and < 360 ? d
    : null;
