using System.Text;
using Starbough.Hosting;
using Starbough.Simulation.Content;

namespace Starbough.Server.Tests;

/// <summary>The worlds as the browser hosts them: from bytes, built when first joined, with no server.</summary>
public class WorldHostTests
{
    private static string Content { get; } = FindContent();

    private static string FindContent()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "content", "systems")))
            {
                return Path.Combine(dir.FullName, "content");
            }
        }

        throw new DirectoryNotFoundException("content");
    }

    private static HostedWorld World(string id, List<string>? loads = null) => new(
        id,
        SystemDefinition.Parse(File.ReadAllText(Path.Combine(Content, "systems", id + ".system.json"))),
        path =>
        {
            loads?.Add(path);
            return ModelLayout.Parse(File.ReadAllBytes(Path.Combine(Content, path)));
        });

    [Fact]
    public void A_world_loads_when_first_joined_at_the_time_its_clock_has_reached()
    {
        var loads = new List<string>();
        using var host = new WorldHost([World("sample", loads)], "sample");
        for (var i = 0; i < 120; i++)
        {
            host.Tick();
        }

        Assert.Empty(loads);
        var session = new PlayerSession(host, "local");
        var hello = session.Join(host.DefaultWorld);
        Assert.NotEmpty(loads);
        Assert.Equal("sample", hello.World);
        Assert.Equal(2, host.DefaultWorld.World.Time, 9);
    }

    [Fact]
    public void A_session_plays_and_changes_world()
    {
        using var host = new WorldHost([World("sample"), World("orbits")], "sample");
        var session = new PlayerSession(host, "local");
        var hello = session.Join(host.DefaultWorld);
        EntityMessage Me() => host.Snapshot(session.World!).Entities.Single(e => e.Id == hello.PlayerId);

        var before = Me().Position;
        var facing = string.Join(",", hello.Player.Facing.Select(v => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture)));
        var input = Protocol.Deserialize(Encoding.UTF8.GetBytes(
            $$"""{"type":"input","forward":1,"right":0,"up":0,"jump":false,"interact":false,"drop":false,"frame":"ring","view":[{{facing}}]}"""));
        session.Handle(input!);
        for (var i = 0; i < 60; i++)
        {
            host.Tick();
        }

        Assert.True(before.Zip(Me().Position, (a, b) => (a - b) * (a - b)).Sum() > 1);

        var sample = session.World!;
        hello = session.Join(host.FindWorld("orbits")!);
        Assert.Equal("orbits", hello.World);
        Assert.False(sample.Active);
        Assert.Equal("orbits", session.World!.Id);
        Me();
    }

    [Fact]
    public void An_unknown_default_world_falls_back_to_the_first_in_menu_order()
    {
        using var host = new WorldHost([World("sample"), World("nova-reach")], "gone");
        Assert.Equal("nova-reach", host.DefaultWorld.Id);
    }

    [Fact]
    public void Models_read_the_same_from_bytes_unvalidated_as_from_the_file()
    {
        var path = Path.Combine(Content, "models", "ship.glb");
        var (file, bytes) = (ModelLayout.Load(path), ModelLayout.Parse(File.ReadAllBytes(path)));
        Assert.Equal(file.Colliders, bytes.Colliders);
        Assert.Equal(file.Markers, bytes.Markers);
        Assert.Equal(file.Doors, bytes.Doors);
        Assert.Equal(file.Bounds, bytes.Bounds);
    }
}
