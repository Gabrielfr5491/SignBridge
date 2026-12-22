namespace SignBridge.Core.Data;

/// <summary>
/// Locates the repository's <c>models/</c> files next to the published application or, during development and tests,
/// in one of the parent directories.
/// </summary>
public static class ModelFiles
{
    public static string Find(string relativePath) => TryFind(relativePath)
        ?? throw new FileNotFoundException($"Required file 'models/{relativePath}' was not found above '{AppContext.BaseDirectory}'.");

    public static string? TryFind(string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);

        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "models", relativePath);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
