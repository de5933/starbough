using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Text;
using Starbough.Hosting;
using Starbough.Simulation.Content;

[assembly: SupportedOSPlatform("browser")]

namespace Starbough.Browser;

/// <summary>
/// The whole game for one player, in the browser: the same worlds and messages as the WebSocket server, called from
/// JavaScript (client/src/sim/worker.ts). JavaScript fetches the content and keeps time; nothing here waits.
/// Order: <see cref="AddSystem"/> for each system, <see cref="Start"/>, then for each world joined <see cref="MissingModels"/>
/// and <see cref="AddModel"/> before <see cref="Join"/>.
/// </summary>
public static partial class Simulation
{
    private static readonly Dictionary<string, ModelLayout> Models = new(StringComparer.Ordinal);
    private static readonly List<HostedWorld> Systems = [];
    private static WorldHost? _host;
    private static PlayerSession? _session;

    private static WorldHost Host => _host ?? throw new InvalidOperationException("Not started");

    private static PlayerSession Session => _session ?? throw new InvalidOperationException("Not started");

    /// <summary>The runtime needs an entry point; JavaScript drives everything after it.</summary>
    public static void Main()
    {
    }

    /// <summary>Adds the world <paramref name="id"/> from its system file's text.</summary>
    [JSExport]
    internal static void AddSystem(string id, string json) =>
        Systems.Add(new HostedWorld(id, SystemDefinition.Parse(json, id), path => Models[path]));

    /// <summary>Starts every world's clock. Returns the world to join: <paramref name="world"/>, or the first if there is no such world.</summary>
    [JSExport]
    internal static string Start(string world)
    {
        _host = new WorldHost(Systems, world, warpBudget: 0.75); // the worker has nothing else to do
        _session = new PlayerSession(_host, "local");
        return _host.DefaultWorld.Id;
    }

    /// <summary>The models (paths under content/) to add before joining <paramref name="world"/>; none for an unknown world.</summary>
    [JSExport]
    internal static string[] MissingModels(string world) =>
        Host.FindWorld(world)?.System.Entries.Values
            .Where(e => e.Walkable)
            .Select(e => e.Model)
            .OfType<string>()
            .Distinct()
            .Where(m => !Models.ContainsKey(m))
            .ToArray() ?? [];

    [JSExport]
    internal static void AddModel(string path, byte[] glb) => Models[path] = ModelLayout.Parse(glb);

    /// <summary>Puts the player in <paramref name="world"/>, out of any other. Returns the hello, or null for an unknown world.</summary>
    [JSExport]
    internal static string? Join(string world) =>
        Host.FindWorld(world) is { } target ? Json(Session.Join(target)) : null;

    /// <summary>Acts on any other client message.</summary>
    [JSExport]
    internal static void Receive(string message)
    {
        if (Protocol.Deserialize(Encoding.UTF8.GetBytes(message)) is { } parsed)
        {
            Session.Handle(parsed);
        }
    }

    /// <summary>One tick of every world. Returns the player's world's snapshot when one is due, else null.</summary>
    [JSExport]
    internal static string? Tick()
    {
        Host.Tick();
        return Host.SnapshotDue && Session.World is { } world ? Json(Host.Snapshot(world)) : null;
    }

    private static string Json(ServerMessage message) => Encoding.UTF8.GetString(Protocol.Serialize(message));
}
