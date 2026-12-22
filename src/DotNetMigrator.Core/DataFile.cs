namespace DotNetMigrator.Core;

internal static class DataFile
{
    public static string Resolve(string fileName)
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "Data", fileName),
            Path.Combine(AppContext.BaseDirectory, fileName),
        };

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var nested = Path.Combine(dir.FullName, "src", "DotNetMigrator.Core", "Data", fileName);
            if (File.Exists(nested))
            {
                return nested;
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Data file '{fileName}' was not found next to the CLI or under src/DotNetMigrator.Core/Data.");
    }
}
