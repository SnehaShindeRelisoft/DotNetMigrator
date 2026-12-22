namespace DotNetMigrator.Core.Infrastructure;

internal static class ProjectFileDiscovery
{
    public static readonly HashSet<string> IgnoredDirectoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "obj", ".git", "packages", "node_modules", "Backup",
    };

    public static IReadOnlyList<string> EnumerateProjectFiles(string root)
    {
        var fullRoot = Path.GetFullPath(root);
        if (!Directory.Exists(fullRoot))
        {
            throw new DirectoryNotFoundException($"Directory does not exist: {fullRoot}");
        }

        return Directory.EnumerateFiles(fullRoot, "*.csproj", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(fullRoot, "*.vbproj", SearchOption.AllDirectories))
            .Concat(Directory.EnumerateFiles(fullRoot, "*.fsproj", SearchOption.AllDirectories))
            .Where(file => !IsIgnoredPath(fullRoot, file))
            .OrderBy(file => file, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static bool IsIgnoredPath(string root, string filePath)
    {
        var relative = Path.GetRelativePath(root, filePath);
        return relative
            .Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(segment => IgnoredDirectoryNames.Contains(segment));
    }
}
