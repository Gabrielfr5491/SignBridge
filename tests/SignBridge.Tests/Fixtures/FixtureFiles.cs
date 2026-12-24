namespace SignBridge.Tests.Fixtures;

/// <summary>Finds the files of this folder, which the tools written in Python read too.</summary>
internal static class FixtureFiles
{
    public static string PathOf(string name)
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SignBridge.sln")))
        {
            dir = dir.Parent;
        }

        return Path.Combine(dir!.FullName, "tests", "SignBridge.Tests", "Fixtures", name);
    }

    /// <summary>The lines of a file of columns with tabs between them.</summary>
    public static IEnumerable<string[]> Rows(string name) => File.ReadLines(PathOf(name)).Select(static line => line.Split('\t'));
}
