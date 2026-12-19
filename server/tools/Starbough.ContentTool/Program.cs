using Starbough.ContentTool;

// Generates placeholder content until real Blender assets exist.
//   dotnet run --project tools/Starbough.ContentTool -- ring ../content/models/ring.glb
//   dotnet run --project tools/Starbough.ContentTool -- ship ../content/models/ship.glb
// Fallen Branch's Safford wings (Infrastructure §2.1: tubes of 4.5 m decks stacked outward from 111.8 m, 0.5 g at
// 2 rpm). Nova Reach's rings A (a quad of 45° arc-modules), B (5 decks) and C (20 decks), each spun by two frames in
// opposite directions; the branch wings' arc-modules at their canon arc angles and their counter-rotating ballast; the
// non-rotating works (anchors, bridge, gate chambers; at Nova Reach the spine and Ring D's skeleton):
//   dotnet run --project tools/Starbough.ContentTool -- safford-ring a ../content/models/safford-ring-a.glb   (a | b | c)
//   dotnet run --project tools/Starbough.ContentTool -- safford-arc danu ../content/models/safford-danu.glb   (danu | obatala | enlil)
//   dotnet run --project tools/Starbough.ContentTool -- safford-counterweights danu ../content/models/safford-danu-counterweights.glb
//   dotnet run --project tools/Starbough.ContentTool -- safford-anchor danu ../content/models/safford-danu-anchor.glb   (danu | obatala | nova-reach)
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
    ["safford-ring", "a", var output] => ("SaffordRingA", () => SaffordLayout.Build(TubeParameters.RingA), output),
    ["safford-ring", "b", var output] => ("SaffordRingB", () => SaffordLayout.Build(TubeParameters.RingB), output),
    ["safford-ring", "c", var output] => ("SaffordRingC", () => SaffordLayout.Build(TubeParameters.RingC), output),
    ["safford-arc", var arc, var output] when arcs.TryGetValue(arc, out var degrees) =>
        ("SaffordArc", () => SaffordLayout.Build(TubeParameters.ArcModule(degrees)), output),
    ["safford-counterweights", var arc, var output] when arcs.TryGetValue(arc, out var degrees) =>
        ("SaffordCounterweights", () => SaffordLayout.BuildCounterweights(TubeParameters.ArcModule(degrees), AnchorParameters.FiveDeckSpacing), output),
    ["safford-anchor", "nova-reach", var output] => ("SaffordAnchor", () => AnchorLayout.Build(AnchorParameters.NovaReach()), output),
    ["safford-anchor", var wing and ("danu" or "obatala"), var output] => ("SaffordAnchor", () => AnchorLayout.Build(AnchorParameters.Branch(wing)), output),
    _ => null,
};

if (kind is not { } k)
{
    Console.Error.WriteLine("usage: Starbough.ContentTool (ring | ship | avatar) <output.glb>");
    Console.Error.WriteLine("       Starbough.ContentTool safford-ring (a | b | c) <output.glb>");
    Console.Error.WriteLine("       Starbough.ContentTool (safford-arc | safford-counterweights) (danu | obatala | enlil) <output.glb>");
    Console.Error.WriteLine("       Starbough.ContentTool safford-anchor (danu | obatala | nova-reach) <output.glb>");
    Console.Error.WriteLine("       Starbough.ContentTool asteroid enlil <output.glb> <gravity.json>");
    Console.Error.WriteLine("       Starbough.ContentTool surface ereshkigal <output.glb> <site.json>");
    return 1;
}

var model = k.Build();
GlbWriter.Write(model, k.Name, k.Output);
Console.WriteLine($"Wrote {k.Output}: {model.Boxes.Count} boxes, {model.Markers.Count} markers");
return 0;
