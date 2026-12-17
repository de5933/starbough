using System.Numerics;
using Starbough.ContentTool;

// Generates placeholder content until real Blender assets exist.
//   dotnet run --project tools/Starbough.ContentTool -- ring ../content/models/ring.glb
if (args.Length != 2 || args[0] != "ring")
{
    Console.Error.WriteLine("usage: Starbough.ContentTool ring <output.glb>");
    return 1;
}

var layout = RingLayout.Build(RingParameters.Default);
GlbWriter.Write(layout, args[1]);
Console.WriteLine($"Wrote {args[1]}: {layout.Boxes.Count} boxes, {layout.Markers.Count} markers");
return 0;
