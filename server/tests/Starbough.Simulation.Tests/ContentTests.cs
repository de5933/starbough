using System.Text.Json;
using Starbough.Simulation.Content;
using Starbough.Simulation.World;

namespace Starbough.Simulation.Tests;

public class ContentTests
{
    private static string ContentRoot() => ContentPaths.Root();

    public static TheoryData<string> SystemFiles()
    {
        var data = new TheoryData<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(ContentRoot(), "systems"), "*.system.json"))
        {
            data.Add(Path.GetFileName(file));
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(SystemFiles))]
    public void System_file_parses_and_referenced_models_exist(string fileName)
    {
        var root = ContentRoot();
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "systems", fileName)));

        foreach (var frame in doc.RootElement.GetProperty("frames").EnumerateArray())
        {
            Assert.True(frame.TryGetProperty("id", out _), "every frame needs an id");
            if (frame.TryGetProperty("model", out var model))
            {
                var path = Path.Combine(root, model.GetString()!);
                Assert.True(File.Exists(path), $"missing model {path}");
            }
        }
    }

    [Theory]
    [MemberData(nameof(SystemFiles))]
    public void World_loads_and_every_travel_point_is_somewhere_a_player_can_be(string fileName)
    {
        var root = ContentRoot();
        var system = SystemDefinition.Load(Path.Combine(root, "systems", fileName));
        using var world = new GameWorld(system, model => ModelLayout.Load(Path.Combine(root, model)));
        foreach (var point in world.TravelPoints)
        {
            world.AddPlayer(point.Id);
            Assert.True(world.Teleport(point.Id, point.Id));
        }

        for (var i = 0; i < 30; i++)
        {
            world.Step(1.0 / 60);
        }

        foreach (var point in world.TravelPoints)
        {
            var player = world.Snapshot().Single(e => e.Id == point.Id);
            Assert.True(player.Frame == point.Frame.Id, $"{fileName}: travel point '{point.Id}' left its frame '{point.Frame.Id}' for '{player.Frame}' within half a second");
            Assert.True(player.Position.Length < 1e7, $"{fileName}: travel point '{point.Id}' is {player.Position.Length:G3} m from its frame's origin: too far for single-precision physics");
        }
    }
}
