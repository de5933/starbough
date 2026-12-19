using System.Globalization;

namespace Starbough.ContentTool;

/// <summary>Writes where a surface site's frame goes on its planet, for the system file.</summary>
public static class SurfaceWriter
{
    /// <summary>A JSON object: the site frame's <c>position</c> (the planet's surface frame, m) and <c>orientation</c> ([x, y, z, w]).</summary>
    public static void WritePlacement(string path, SitePlacement placement)
    {
        static string N(double v, string format) => v.ToString(format, CultureInfo.InvariantCulture);
        var p = placement.Position;
        var q = placement.Orientation;
        File.WriteAllText(path,
            "{\n" +
            $"  \"position\": [{N(p.X, "F3")}, {N(p.Y, "F3")}, {N(p.Z, "F3")}],\n" +
            $"  \"orientation\": [{N(q.X, "G9")}, {N(q.Y, "G9")}, {N(q.Z, "G9")}, {N(q.W, "G9")}]\n" +
            "}\n");
    }
}
