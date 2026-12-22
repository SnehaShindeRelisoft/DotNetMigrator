using System.Xml.Linq;
using DotNetMigrator.Core.Models;
using DotNetMigrator.Core.Phases;
using DotNetMigrator.Core.ProjectSystem;
using Xunit;

namespace DotNetMigrator.Tests;

public sealed class Phase2ProjectSystemTests
{
    [Fact]
    public void Net48_library_becomes_sdk_net10_and_builds_without_ai()
    {
        var copy = RepoPaths.CopyFixture("net48-library");
        try
        {
            var result = RunPhase2(copy);
            Assert.True(result.RestoreSucceeded, result.RestoreOutput);
            AssertCsprojContains(copy, "Sdk=", "net10.0");
            AssertBuild(copy);
        }
        finally
        {
            TryDelete(copy);
        }
    }

    [Fact]
    public void Net8_sdk_library_pins_net10_and_builds_without_ai()
    {
        var copy = RepoPaths.CopyFixture("net8-sdk-library");
        try
        {
            var result = RunPhase2(copy);
            Assert.True(result.RestoreSucceeded, result.RestoreOutput);
            Assert.Equal(0, result.ProjectsConverted);
            AssertCsprojContains(copy, "<TargetFramework>net10.0</TargetFramework>");
            AssertBuild(copy);
        }
        finally
        {
            TryDelete(copy);
        }
    }

    [Fact]
    public void Packages_config_console_converts_to_package_reference_and_builds()
    {
        var copy = RepoPaths.CopyFixture("packages-config-console");
        try
        {
            var result = RunPhase2(copy);
            Assert.True(result.RestoreSucceeded, result.RestoreOutput);
            Assert.False(File.Exists(Path.Combine(copy, "packages.config")));
            AssertCsprojContains(copy, "PackageReference", "Newtonsoft.Json", "net10.0");
            AssertBuild(copy);
        }
        finally
        {
            TryDelete(copy);
        }
    }

    [Fact]
    public void Dry_run_does_not_write_the_net8_library()
    {
        var copy = RepoPaths.CopyFixture("net8-sdk-library");
        try
        {
            var settings = Settings(dryRun: true);
            new StructuringPhase().Execute(copy, settings);
            var xml = File.ReadAllText(Directory.GetFiles(copy, "*.csproj")[0]);
            Assert.Contains("net8.0", xml, StringComparison.Ordinal);
            Assert.DoesNotContain("net10.0", xml, StringComparison.Ordinal);
        }
        finally
        {
            TryDelete(copy);
        }
    }

    private static StructuringResult RunPhase2(string path) =>
        new StructuringPhase().Execute(path, Settings(dryRun: false));

    private static MigrationSettings Settings(bool dryRun) => new()
    {
        TargetFramework = "net10.0",
        UpgradePackages = true,
        SkipPackageAudit = true,
        DryRun = dryRun,
        SkipAi = true,
        Recipe = MigrationRecipe.CreateDefault(),
    };

    private static void AssertCsprojContains(string repo, params string[] tokens)
    {
        var csproj = Directory.GetFiles(repo, "*.csproj").Single();
        var xml = File.ReadAllText(csproj);
        foreach (var token in tokens)
        {
            Assert.Contains(token, xml, StringComparison.OrdinalIgnoreCase);
        }

        Assert.NotNull(XDocument.Parse(xml).Root?.Attribute("Sdk"));
    }

    private static void AssertBuild(string repo)
    {
        var start = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "dotnet",
            WorkingDirectory = repo,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add("build");
        start.ArgumentList.Add("--nologo");
        using var process = System.Diagnostics.Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit();
            Assert.True(process.ExitCode == 0, output);
    }

    [Fact]
    public void Sdk_project_without_local_tfm_gets_net10_injected()
    {
        var copy = Path.Combine(Path.GetTempPath(), "dnm-tfm-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(copy);
        File.WriteAllText(Path.Combine(copy, "Directory.Build.props"),
            """
            <Project>
              <PropertyGroup>
                <NetCoreFrameworks>net6.0;net8.0</NetCoreFrameworks>
                <TargetFrameworks>netstandard2.0;$(NetCoreFrameworks)</TargetFrameworks>
              </PropertyGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(copy, "Lib.csproj"),
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <AssemblyName>Lib</AssemblyName>
              </PropertyGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(copy, "Class1.cs"), "namespace Lib { public class C { } }\n");
        try
        {
            var result = RunPhase2(copy);
            Assert.True(result.RestoreSucceeded, result.RestoreOutput);
            Assert.Contains("<TargetFramework>net10.0</TargetFramework>", File.ReadAllText(Path.Combine(copy, "Lib.csproj")), StringComparison.Ordinal);
            AssertBuild(copy);
        }
        finally
        {
            TryDelete(copy);
        }
    }

    [Fact]
    public void Central_package_management_strips_csproj_versions_and_pins_directory_build_props()
    {
        var copy = Path.Combine(Path.GetTempPath(), "dnm-cpm-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(copy);
        File.WriteAllText(Path.Combine(copy, "Directory.Packages.props"),
            """
            <Project>
              <PropertyGroup>
                <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
              </PropertyGroup>
              <ItemGroup>
                <PackageVersion Include="Newtonsoft.Json" Version="13.0.1" />
              </ItemGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(copy, "Directory.Build.props"),
            """
            <Project>
              <PropertyGroup>
                <NetCoreFrameworks>net6.0;net8.0</NetCoreFrameworks>
                <TargetFrameworks>net48;$(NetCoreFrameworks)</TargetFrameworks>
              </PropertyGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(copy, "Lib.csproj"),
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <PackageReference Include="Newtonsoft.Json" Version="13.0.3" />
              </ItemGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(copy, "Class1.cs"), "namespace Lib { public class C { } }\n");
        try
        {
            var result = RunPhase2(copy);
            Assert.True(result.RestoreSucceeded, result.RestoreOutput);
            var csproj = File.ReadAllText(Path.Combine(copy, "Lib.csproj"));
            Assert.DoesNotContain("Version=\"13.0.3\"", csproj, StringComparison.Ordinal);
            Assert.Contains("<TargetFramework>net10.0</TargetFramework>", csproj, StringComparison.Ordinal);
            Assert.DoesNotContain("TargetFrameworks", csproj, StringComparison.Ordinal);
            var props = File.ReadAllText(Path.Combine(copy, "Directory.Build.props"));
            Assert.Contains("<TargetFramework>net10.0</TargetFramework>", props, StringComparison.Ordinal);
            Assert.DoesNotContain("TargetFrameworks", props, StringComparison.Ordinal);
            Assert.DoesNotContain("net48", props, StringComparison.Ordinal);
        }
        finally
        {
            TryDelete(copy);
        }
    }

    [Fact]
    public void Inherited_tfm_and_compatible_condition_are_pinned_by_phase2()
    {
        var copy = Path.Combine(Path.GetTempPath(), "dnm-empty-tfm-" + Guid.NewGuid().ToString("N"));
        var src = Path.Combine(copy, "src");
        Directory.CreateDirectory(src);
        File.WriteAllText(Path.Combine(copy, "Directory.Packages.props"),
            """
            <Project>
              <PropertyGroup>
                <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
              </PropertyGroup>
              <ItemGroup Condition="'$(IsPackable)' == 'true'">
                <GlobalPackageReference Include="Microsoft.SourceLink.GitHub" Version="1.1.1" Condition="!$([MSBuild]::IsTargetFrameworkCompatible('$(TargetFramework)', 'net8.0'))" />
              </ItemGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(src, "Directory.Build.props"),
            """
            <Project>
              <PropertyGroup>
                <NetCoreFrameworks>net6.0;net8.0</NetCoreFrameworks>
                <TargetFrameworks>netstandard2.0;$(NetCoreFrameworks)</TargetFrameworks>
                <GeneratePackageOnBuild>true</GeneratePackageOnBuild>
                <IsPackable>true</IsPackable>
              </PropertyGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(src, "Lib.csproj"),
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <PackageId>Lib</PackageId>
              </PropertyGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(src, "Class1.cs"), "namespace Lib { public class C { } }\n");
        File.WriteAllText(Path.Combine(copy, "Lib.sln"),
            """
            Microsoft Visual Studio Solution File, Format Version 12.00
            Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "Lib", "src\Lib.csproj", "{11111111-1111-1111-1111-111111111111}"
            EndProject
            """);
        try
        {
            var result = RunPhase2(copy);
            Assert.True(result.RestoreSucceeded, result.RestoreOutput);
            var csproj = File.ReadAllText(Path.Combine(src, "Lib.csproj"));
            Assert.Contains("<TargetFramework>net10.0</TargetFramework>", csproj, StringComparison.Ordinal);
            var packages = File.ReadAllText(Path.Combine(copy, "Directory.Packages.props"));
            Assert.Contains("'$(TargetFramework)' != '' and", packages, StringComparison.Ordinal);
            var buildProps = File.ReadAllText(Path.Combine(src, "Directory.Build.props"));
            Assert.Contains("<TargetFramework>net10.0</TargetFramework>", buildProps, StringComparison.Ordinal);
            AssertBuild(copy);
        }
        finally
        {
            TryDelete(copy);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch
        {
            // temp leftovers are acceptable
        }
    }
}
