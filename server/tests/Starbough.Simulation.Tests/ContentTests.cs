using System.Text.Json;

namespace Starbough.Simulation.Tests;

public class ContentTests
{
    private static string ContentRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "content", "systems")))
        {
            dir = dir.Parent;
        }

        return dir is null
            ? throw new DirectoryNotFoundException("Could not find content/ above the test directory")
            : Path.Combine(dir.FullName, "content");
    }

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
}
