namespace SignBridge.Tests.Nlp;

/// <summary>How the site writes each sign it knows: <c>tools/sign_names.tsv</c>, which is also inside the published model.</summary>
internal static class SignTexts
{
    /// <summary>Text in Portuguese by the name of the sign. The signs that the site never offers have none.</summary>
    public static IReadOnlyDictionary<string, string> Portuguese { get; } = File.ReadLines(Find("tools", "sign_names.tsv"))
        .Select(static line => line.Split('\t'))
        .Where(static row => row[1].Length > 0)
        .ToDictionary(static row => row[0], static row => row[1], StringComparer.Ordinal);

    /// <summary>A file of the repository, by its path from the root.</summary>
    public static string Find(params string[] path)
    {
        DirectoryInfo? folder = new(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "SignBridge.sln")))
        {
            folder = folder.Parent;
        }

        folder.Should().NotBeNull("the tests run from inside the repository");
        return Path.Combine([folder!.FullName, .. path]);
    }
}
