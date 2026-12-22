namespace DotNetMigrator.Core.ProjectSystem;

internal static class IntermediateOutputCleaner
{
    public static void Clean(string repositoryPath)
    {
        var root = Path.GetFullPath(repositoryPath);
        foreach (var name in new[] { "bin", "obj" })
        {
            foreach (var dir in Directory.EnumerateDirectories(root, name, SearchOption.AllDirectories).ToArray())
            {
                var relative = Path.GetRelativePath(root, dir);
                if (relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    .Any(segment => segment is ".git" or "node_modules"))
                {
                    continue;
                }

                try
                {
                    Directory.Delete(dir, recursive: true);
                }
                catch
                {
                    TryDeleteContents(dir);
                }
            }
        }
    }

    private static void TryDeleteContents(string dir)
    {
        if (!Directory.Exists(dir))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).ToArray())
        {
            try
            {
                File.SetAttributes(file, FileAttributes.Normal);
                File.Delete(file);
            }
            catch
            {
                // locked files are overwritten by a forced restore
            }
        }
    }
}
