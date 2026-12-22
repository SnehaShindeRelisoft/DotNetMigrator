using DotNetMigrator.Core.Catalog;
using DotNetMigrator.Core.Models;
using DotNetMigrator.Core.Packages;
using Xunit;

namespace DotNetMigrator.Tests;

public sealed class RecipeAndCatalogTests
{
    [Fact]
    public void Default_recipe_has_no_system_web_namespace_engine()
    {
        var recipe = MigrationRecipe.CreateDefault();
        Assert.Empty(recipe.NamespaceMappings);
        Assert.Equal("net10.0", recipe.TargetFramework);
        Assert.True(recipe.UpgradePackages);
    }

    [Fact]
    public void Package_map_pins_newtonsoft_instead_of_latest()
    {
        var map = PackageMap.LoadDefault();
        Assert.Equal("13.0.3", map.MappedVersion("Newtonsoft.Json"));
        Assert.Equal("Microsoft.Data.SqlClient", map.ResolveId("System.Data.SqlClient"));
    }

    [Fact]
    public void Central_package_management_strips_version_from_package_reference()
    {
        var xml = """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <PackageReference Include="xunit" Version="2.9.3" />
              </ItemGroup>
            </Project>
            """;
        var doc = System.Xml.Linq.XDocument.Parse(xml);
        var stripped = DotNetMigrator.Core.ProjectSystem.CentralPackageManagement.StripVersionsFromProject(doc);
        Assert.Equal(1, stripped);
        Assert.DoesNotContain("Version", doc.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Catalog_sqlclient_rule_matches_cs0246()
    {
        var catalog = RoslynRuleCatalog.LoadDefault();
        var match = catalog.Match("CS0246", "The type or namespace name 'SqlClient' could not be found (are you missing a using directive for 'System.Data.SqlClient'?)", "net10.0", "ClassLibrary").ToArray();
        Assert.Contains(match, rule => rule.Id == "sqlclient-package-move");
    }
}
