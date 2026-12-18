using System.Globalization;
using System.Numerics;
using System.Text;

namespace Starbough.ContentTool;

/// <summary>Writes an asteroid's mascons as a system-file gravity entry, with where its station frame goes.</summary>
public static class AsteroidWriter
{
    /// <summary>
    /// A JSON object: <c>gravity</c>, the host frame's gravity list (one mascon cluster, one mascon per line), and
    /// <c>station</c>, the position and orientation to give the station frame (a child of the host), and
    /// <c>bodyRadius</c>, the host's body radius (the sphere inside the rock).
    /// </summary>
    public static void WriteGravity(string path, IReadOnlyList<Mascon> mascons, AnchorPlacement placement)
    {
        static string N(double v, string format = "G7") => v.ToString(format, CultureInfo.InvariantCulture);
        static string V(Vector3 v) => $"[{N(v.X, "F1")}, {N(v.Y, "F1")}, {N(v.Z, "F1")}]";
        var q = placement.HubOrientation;
        var json = new StringBuilder();
        json.AppendLine("{");
        json.AppendLine($"  \"station\": {{ \"position\": {V(placement.Hub)}, \"orientation\": [{N(q.X)}, {N(q.Y)}, {N(q.Z)}, {N(q.W)}] }},");
        json.AppendLine($"  \"bodyRadius\": {N(MathF.Floor(placement.InscribedRadius), "F0")},");
        json.AppendLine("  \"gravity\": [");
        json.AppendLine("    {");
        json.AppendLine("      \"type\": \"mascons\",");
        json.AppendLine("      \"mascons\": [");
        for (var i = 0; i < mascons.Count; i++)
        {
            var m = mascons[i];
            json.AppendLine($"        {{ \"position\": {V(m.Position.ToFloat())}, \"gm\": {N(m.Gm, "G5")} }}{(i + 1 < mascons.Count ? "," : "")}");
        }

        json.AppendLine("      ]");
        json.AppendLine("    }");
        json.AppendLine("  ]");
        json.AppendLine("}");
        File.WriteAllText(path, json.ToString());
    }
}
