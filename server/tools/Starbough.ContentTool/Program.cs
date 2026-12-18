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
