namespace DotNetMigrator.Tests;

internal static class RepoPaths
{
    public static string Root
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "DotNetMigrator.sln"))
                    && Directory.Exists(Path.Combine(dir.FullName, "fixtures")))
                {
                    return dir.FullName;
                }

                dir = dir.Parent;
            }

            throw new InvalidOperationException("Could not locate the DotNetMigrator repository root.");
        }
    }

    public static string Fixture(string name) => Path.Combine(Root, "fixtures", name);

    public static string CopyFixture(string name)
    {
        var source = Fixture(name);
        var dest = Path.Combine(Path.GetTempPath(), "dnm-" + name + "-" + Guid.NewGuid().ToString("N"));
        CopyDirectory(source, dest);
        return dest;
    }

    private static void CopyDirectory(string source, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (var dir in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, dir);
            if (relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .Any(segment => segment is "bin" or "obj" or ".git"))
            {
                continue;
            }

            Directory.CreateDirectory(Path.Combine(dest, relative));
        }

        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, file);
            if (relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .Any(segment => segment is "bin" or "obj" or ".git"))
            {
                continue;
            }

            var target = Path.Combine(dest, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }
}
