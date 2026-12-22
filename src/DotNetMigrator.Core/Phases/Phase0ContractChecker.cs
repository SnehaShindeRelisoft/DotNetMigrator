using DotNetMigrator.Core.Contract;
using DotNetMigrator.Core.Validation;
using DotNetMigrator.Core.Infrastructure;
using System.Xml.Linq;

namespace DotNetMigrator.Core.Phases;

/// <summary>
/// Phase 0: contract validation and golden-fixtures checks per repository.
/// Ensures target repository contains sample projects needed to judge pipeline results.
/// </summary>
public static class Phase0ContractChecker
{
    public static Phase0Result ValidateRepository(string repositoryPath)
    {
        var result = new Phase0Result { RepositoryPath = Path.GetFullPath(repositoryPath) };
        if (!Directory.Exists(result.RepositoryPath))
        {
            result.Notes.Add($"Repository path not found: {result.RepositoryPath}");
            return result;
        }

        var csprojFiles = ProjectFileDiscovery.EnumerateProjectFiles(result.RepositoryPath).ToArray();
        if (csprojFiles.Length == 0)
        {
            result.Notes.Add("No project files found.");
            return result;
        }

        foreach (var csproj in csprojFiles)
        {
            try
            {
                var doc = XDocument.Load(csproj);
                // Detect legacy TargetFrameworkVersion v4.8
                var tfv = doc.Descendants().FirstOrDefault(el => el.Name.LocalName == "TargetFrameworkVersion")?.Value;
                if (!string.IsNullOrWhiteSpace(tfv) && tfv.Contains("4.8"))
                {
                    result.FoundNet48Library = true;
                }

                // Detect SDK-style net8.0
                foreach (var el in doc.Descendants().Where(el => el.Name.LocalName == "TargetFramework" || el.Name.LocalName == "TargetFrameworks"))
                {
                    var val = el.Value ?? string.Empty;
                    if (val.IndexOf("net8.0", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        result.FoundNet8SdkLibrary = true;
                    }
                }

                // Detect packages.config presence
                var projDir = Path.GetDirectoryName(csproj)!;
                if (File.Exists(Path.Combine(projDir, "packages.config")))
                {
                    result.FoundPackagesConfig = true;
                }

                // Detect MVC5 by Web.config or package reference to Microsoft.AspNet.Mvc
                if (File.Exists(Path.Combine(projDir, "Web.config")))
                {
                    result.FoundMvc5 = true;
                }

                var packageRefs = doc.Descendants().Where(el => el.Name.LocalName == "PackageReference" || el.Name.LocalName == "Reference");
                foreach (var pr in packageRefs)
                {
                    var include = (string?)pr.Attribute("Include") ?? pr.Element("Include")?.Value ?? string.Empty;
                    if (include.IndexOf("Microsoft.AspNet.Mvc", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        result.FoundMvc5 = true;
                    }
                }
            }
            catch
            {
                // ignore malformed project files for contract detection
            }
        }

        // Contract success requires the first three fixtures; MVC5 is optional but reported.
        result.Passed = result.FoundNet48Library && result.FoundNet8SdkLibrary && result.FoundPackagesConfig;
        if (!result.Passed)
        {
            if (!result.FoundNet48Library) result.Notes.Add("Missing golden fixture: legacy .NET Framework 4.8 library.");
            if (!result.FoundNet8SdkLibrary) result.Notes.Add("Missing golden fixture: SDK-style net8.0 project.");
            if (!result.FoundPackagesConfig) result.Notes.Add("Missing golden fixture: project with packages.config.");
        }

        if (result.FoundMvc5)
        {
            result.Notes.Add("Optional fixture: detected MVC5/Web API project (report-only)." );
        }

        return result;
    }
}

public sealed class Phase0Result
{
    public string RepositoryPath { get; set; } = string.Empty;

    public bool FoundNet48Library { get; set; }

    public bool FoundNet8SdkLibrary { get; set; }

    public bool FoundPackagesConfig { get; set; }

    public bool FoundMvc5 { get; set; }

    public bool Passed { get; set; }

    public List<string> Notes { get; } = new();
}
