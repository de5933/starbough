namespace Starbough.Simulation.Tests;

internal static class ContentPaths
{
    public static string Root()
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

    public static string Model(string name) => Path.Combine(Root(), "models", name);
}
