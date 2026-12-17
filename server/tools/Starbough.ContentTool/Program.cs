using Starbough.ContentTool;

// Generates placeholder content until real Blender assets exist.
//   dotnet run --project tools/Starbough.ContentTool -- ring ../content/models/ring.glb
//   dotnet run --project tools/Starbough.ContentTool -- ship ../content/models/ship.glb
(string Name, Func<BoxModel> Build)? kind = args is [_, _] ? args[0] switch
{
    "ring" => ("Ring", () => RingLayout.Build(RingParameters.Default)),
    "ship" => ("Ship", () => ShipLayout.Build(ShipParameters.Default)),
    _ => null,
} : null;

if (kind is not { } k)
{
    Console.Error.WriteLine("usage: Starbough.ContentTool (ring | ship) <output.glb>");
    return 1;
}

var model = k.Build();
GlbWriter.Write(model, k.Name, args[1]);
Console.WriteLine($"Wrote {args[1]}: {model.Boxes.Count} boxes, {model.Markers.Count} markers");
return 0;
