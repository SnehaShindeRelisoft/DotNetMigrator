using DotNetMigrator.Core.Infrastructure;

namespace DotNetMigrator.Core.ProjectSystem;

internal static class DirectoryBuildPropsPinning
{
    public static int PinAll(string repositoryPath, string requestedTfm)
    {
        var tfm = TfmPinning.ResolveTfm(requestedTfm, windows: false);
        var pinned = 0;
        foreach (var fileName in new[] { "Directory.Build.props", "Directory.Build.targets" })
        {
            foreach (var file in Directory.EnumerateFiles(repositoryPath, fileName, SearchOption.AllDirectories))
            {
                if (ProjectFileDiscovery.IsIgnoredPath(repositoryPath, file))
                {
                    continue;
                }

                if (PinFile(file, tfm))
                {
                    pinned++;
                }
            }
        }

        return pinned;
    }

    private static bool PinFile(string path, string tfm)
    {
        var doc = CsprojXml.Load(path);
        if (doc.Root is null)
        {
            return false;
        }

        var changed = false;
        foreach (var element in CsprojXml.Locals(doc, "NetCoreFrameworks").ToArray())
        {
            if (!element.Value.Trim().Equals(tfm, StringComparison.OrdinalIgnoreCase))
            {
                element.Value = tfm;
                changed = true;
            }
        }

        var hasTfmRelated = CsprojXml.Locals(doc, "NetCoreFrameworks").Any()
            || CsprojXml.Locals(doc, "TargetFrameworks").Any()
            || CsprojXml.Locals(doc, "TargetFramework").Any();

        changed |= TfmPinning.PinFrameworkElements(doc, tfm, injectIfMissing: hasTfmRelated);

        if (changed)
        {
            doc.Save(path);
        }

        return changed;
    }
}
