using System.Xml.Linq;
using DotNetMigrator.Core.Infrastructure;

namespace DotNetMigrator.Core.ProjectSystem;

internal static class LegacySdkConverter
{
    public static bool TryConvert(string csprojPath, string targetFramework, IList<string> notes)
    {
        var doc = CsprojXml.Load(csprojPath);
        if (CsprojXml.IsSdkStyle(doc))
        {
            return false;
        }

        var xml = File.ReadAllText(csprojPath);
        if (xml.Contains("Microsoft.WebApplication.targets", StringComparison.OrdinalIgnoreCase)
            || xml.Contains("System.ServiceModel", StringComparison.OrdinalIgnoreCase))
        {
            notes.Add($"Skipped built-in SDK rewrite for '{Path.GetFileName(csprojPath)}' (web/WCF targets).");
            return false;
        }

        var projectDirectory = Path.GetDirectoryName(csprojPath)!;
        var outputType = CsprojXml.Locals(doc, "OutputType").FirstOrDefault()?.Value.Trim();
        var rootNamespace = CsprojXml.Locals(doc, "RootNamespace").FirstOrDefault()?.Value.Trim();
        var assemblyName = CsprojXml.Locals(doc, "AssemblyName").FirstOrDefault()?.Value.Trim();
        var useWpf = CsprojXml.EqualsIgnore(CsprojXml.Locals(doc, "UseWPF").FirstOrDefault()?.Value, "true");
        var useWinForms = CsprojXml.EqualsIgnore(CsprojXml.Locals(doc, "UseWindowsForms").FirstOrDefault()?.Value, "true");
        var tfm = TfmPinning.ResolveTfm(targetFramework, useWpf || useWinForms || string.Equals(outputType, "WinExe", StringComparison.OrdinalIgnoreCase));

        var packages = PackagesConfigConverter.ReadPackages(Path.Combine(projectDirectory, "packages.config"));
        var projectReferences = CsprojXml.Locals(doc, "ProjectReference")
            .Select(el => CsprojXml.Attr(el, "Include"))
            .Where(include => include.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var assemblyInfo = Directory.EnumerateFiles(projectDirectory, "AssemblyInfo.cs", SearchOption.AllDirectories)
            .Any(path => !ProjectFileDiscovery.IsIgnoredPath(projectDirectory, path));

        var project = new XElement("Project", new XAttribute("Sdk", "Microsoft.NET.Sdk"));
        var properties = new XElement("PropertyGroup",
            new XElement("TargetFramework", tfm),
            new XElement("Nullable", "disable"),
            new XElement("ImplicitUsings", "disable"),
            new XElement("Deterministic", "true"));

        if (!string.IsNullOrWhiteSpace(outputType) && !outputType.Equals("Library", StringComparison.OrdinalIgnoreCase))
        {
            properties.Add(new XElement("OutputType", outputType));
        }

        if (!string.IsNullOrWhiteSpace(rootNamespace))
        {
            properties.Add(new XElement("RootNamespace", rootNamespace));
        }

        if (!string.IsNullOrWhiteSpace(assemblyName))
        {
            properties.Add(new XElement("AssemblyName", assemblyName));
        }

        if (assemblyInfo)
        {
            properties.Add(new XElement("GenerateAssemblyInfo", "false"));
        }

        if (useWpf)
        {
            properties.Add(new XElement("UseWPF", "true"));
        }

        if (useWinForms)
        {
            properties.Add(new XElement("UseWindowsForms", "true"));
        }

        project.Add(properties);

        if (packages.Count > 0)
        {
            var itemGroup = new XElement("ItemGroup");
            foreach (var package in packages)
            {
                itemGroup.Add(new XElement("PackageReference",
                    new XAttribute("Include", package.Id),
                    new XAttribute("Version", package.Version)));
            }

            project.Add(itemGroup);
        }

        if (projectReferences.Length > 0)
        {
            var referenceGroup = new XElement("ItemGroup");
            foreach (var reference in projectReferences)
            {
                referenceGroup.Add(new XElement("ProjectReference",
                    new XAttribute("Include", reference)));
            }

            project.Add(referenceGroup);
        }

        var output = new XDocument(new XDeclaration("1.0", "utf-8", "yes"), project);
        output.Save(csprojPath);

        var packagesConfig = Path.Combine(projectDirectory, "packages.config");
        if (File.Exists(packagesConfig))
        {
            File.Delete(packagesConfig);
        }

        notes.Add($"Converted '{Path.GetFileName(csprojPath)}' to SDK-style ({tfm}).");
        return true;
    }
}
