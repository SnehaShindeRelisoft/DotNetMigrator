using System.Collections.Immutable;
using DotNetMigrator.Core.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using Project2015To2017;
using Project2015To2017.Transforms;
using Project2015To2017.Writing;

namespace DotNetMigrator.Core.ProjectSystem;

/// <summary>
/// Fallback when the built-in SDK rewrite refuses a still-legacy csproj.
/// </summary>
internal static class SdkStyleFallbackConverter
{
    public static bool TryConvert(string csprojPath, string targetFramework, IList<string> notes)
    {
        try
        {
            var targetFrameworks = ImmutableArray.Create(targetFramework);
            var conversionOptions = new ConversionOptions
            {
                TargetFrameworks = targetFrameworks,
                ForceOnUnsupportedProjects = true,
                AppendTargetFrameworkToOutputPath = false,
            };

            var transformationSet = new ChainTransformationSet(
                BasicReadTransformationSet.Instance,
                new BasicSimplifyTransformationSet(new Version(15, 0)),
                new BasicTransformationSet(
                    new TargetFrameworkReplaceTransformation(
                        conversionOptions.TargetFrameworks,
                        conversionOptions.AppendTargetFrameworkToOutputPath)));

            var converter = new ProjectConverter(NullLogger.Instance, transformationSet, conversionOptions);
            var writer = new ProjectWriter(NullLogger.Instance, new ProjectWriteOptions
            {
                MakeBackups = false,
                DeleteFileOperation = item => item.Delete(),
            });

            var project = converter.ProcessProjectFile(new FileInfo(csprojPath), null);
            if (project is null || !writer.TryWrite(project))
            {
                return false;
            }

            notes.Add($"Converted '{Path.GetFileName(csprojPath)}' via Project2015To2017 fallback.");
            return true;
        }
        catch (Exception ex)
        {
            notes.Add($"Project2015To2017 fallback failed for '{Path.GetFileName(csprojPath)}': {ex.Message}");
            return false;
        }
    }
}
