using DotNetMigrator.Core.Catalog;
using DotNetMigrator.Core.Infrastructure;
using DotNetMigrator.Core.Models;
using DotNetMigrator.Core.Validation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DotNetMigrator.Core.Phases;

/// <summary>
/// Phase 3: diagnostic-driven catalog loop. Recipe mappings are extras only.
/// Static System.Web string replace is not the engine.
/// </summary>
public sealed class SemanticCatalogPhase
{
    public const int MaxIterations = 12;

    public SemanticCatalogResult Execute(string repositoryPath, MigrationSettings settings)
    {
        var catalog = RoslynRuleCatalog.LoadDefault().Merge(settings.Recipe.CatalogExtras);
        var result = new SemanticCatalogResult();
        var sandbox = new DotNetBuildSandbox();
        var applied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var recipeApplied = false;

        for (var iteration = 0; iteration < MaxIterations; iteration++)
        {
            var build = sandbox.Build(repositoryPath);
            if (build.Succeeded)
            {
                result.StableBuild = true;
                break;
            }

            var appliedThisRound = 0;
            foreach (var diagnostic in build.FileDiagnostics)
            {
                var rules = catalog.Match(
                    diagnostic.ErrorCode,
                    diagnostic.Message,
                    settings.TargetFramework,
                    "*");

                foreach (var rule in rules)
                {
                    var key = $"{rule.Id}|{diagnostic.FilePath}|{diagnostic.Line}|{diagnostic.ErrorCode}";
                    if (!applied.Add(key))
                    {
                        continue;
                    }

                    if (rule.Kind.Equals("report-only", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!string.IsNullOrWhiteSpace(rule.Leftover))
                        {
                            result.Leftovers.Add(rule.Leftover);
                        }

                        continue;
                    }

                    if (settings.DryRun)
                    {
                        result.Notes.Add($"Would apply catalog rule '{rule.Id}' to {Path.GetFileName(diagnostic.FilePath)}.");
                        continue;
                    }

                    if (ApplyRule(diagnostic, rule))
                    {
                        appliedThisRound++;
                        result.RulesApplied++;
                    }
                }
            }

            if (!recipeApplied)
            {
                recipeApplied = true;
                appliedThisRound += ApplyRecipeNamespaceOverrides(repositoryPath, settings, result);
            }
            if (appliedThisRound == 0)
            {
                result.RemainingErrors = build.Diagnostics.Select(item => item.Display).Take(20).ToList();
                break;
            }
        }

        foreach (var mapping in settings.Recipe.GetOrderedNamespaceMappings())
        {
            result.Notes.Add($"Recipe namespace extra: {mapping.From} → {mapping.To}");
        }

        return result;
    }

    private static int ApplyRecipeNamespaceOverrides(
        string repositoryPath,
        MigrationSettings settings,
        SemanticCatalogResult result)
    {
        var mappings = settings.Recipe.GetOrderedNamespaceMappings();
        if (mappings.Count == 0 || settings.DryRun)
        {
            return 0;
        }

        var rewriter = new CatalogUsingRewriter(mappings.Select(pair => (pair.From, pair.To)).ToArray());
        var mutated = 0;
        foreach (var file in EnumerateCSharp(repositoryPath))
        {
            var original = File.ReadAllText(file);
            var tree = CSharpSyntaxTree.ParseText(original, path: file);
            var updated = rewriter.Visit(tree.GetRoot()).ToFullString();
            if (updated == original)
            {
                continue;
            }

            File.WriteAllText(file, updated);
            mutated++;
        }

        result.RulesApplied += mutated;
        return mutated;
    }

    private static bool ApplyRule(CompilerDiagnostic diagnostic, RoslynCatalogRule rule)
    {
        if (string.IsNullOrWhiteSpace(diagnostic.FilePath) || !File.Exists(diagnostic.FilePath))
        {
            return false;
        }

        var original = File.ReadAllText(diagnostic.FilePath);
        var tree = CSharpSyntaxTree.ParseText(original, path: diagnostic.FilePath);
        var root = tree.GetRoot();
        SyntaxNode updated = root;
        var kind = rule.Kind.Trim().ToLowerInvariant();

        if (kind is "replace-using" && !string.IsNullOrWhiteSpace(rule.From) && !string.IsNullOrWhiteSpace(rule.To))
        {
            updated = new CatalogUsingRewriter([(rule.From, rule.To)]).Visit(root);
        }
        else if (kind is "add-using" && !string.IsNullOrWhiteSpace(rule.AddUsing))
        {
            updated = AddUsing(root, rule.AddUsing);
        }
        else if (kind is "replace-identifier" && !string.IsNullOrWhiteSpace(rule.From) && !string.IsNullOrWhiteSpace(rule.To))
        {
            updated = new IdentifierRewriter(rule.From, rule.To).Visit(root);
        }

        var text = updated.ToFullString();
        if (text == original)
        {
            return false;
        }

        File.WriteAllText(diagnostic.FilePath, text);
        return true;
    }

    private static SyntaxNode AddUsing(SyntaxNode root, string ns)
    {
        if (root is not CompilationUnitSyntax unit)
        {
            return root;
        }

        if (unit.Usings.Any(item => item.Name?.ToString() == ns))
        {
            return unit;
        }

        var directive = SyntaxFactory.UsingDirective(SyntaxFactory.ParseName(ns))
            .WithTrailingTrivia(SyntaxFactory.CarriageReturnLineFeed);
        return unit.WithUsings(unit.Usings.Add(directive));
    }

    private static IEnumerable<string> EnumerateCSharp(string root)
    {
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            if (!ProjectFileDiscovery.IsIgnoredPath(root, file))
            {
                yield return file;
            }
        }
    }

    private sealed class CatalogUsingRewriter : CSharpSyntaxRewriter
    {
        private readonly IReadOnlyList<(string From, string To)> _mappings;

        public CatalogUsingRewriter(IReadOnlyList<(string From, string To)> mappings) => _mappings = mappings;

        public override SyntaxNode? VisitUsingDirective(UsingDirectiveSyntax node)
        {
            var visited = (UsingDirectiveSyntax)base.VisitUsingDirective(node)!;
            if (visited.Name is null)
            {
                return visited;
            }

            var name = visited.Name.ToString();
            foreach (var (from, to) in _mappings)
            {
                if (name.Equals(from, StringComparison.Ordinal) || name.StartsWith(from + ".", StringComparison.Ordinal))
                {
                    var rewritten = name.Equals(from, StringComparison.Ordinal) ? to : to + name[from.Length..];
                    return visited.WithName(SyntaxFactory.ParseName(rewritten).WithTriviaFrom(visited.Name));
                }
            }

            return visited;
        }
    }

    private sealed class IdentifierRewriter(string from, string to) : CSharpSyntaxRewriter
    {
        public override SyntaxNode? VisitIdentifierName(IdentifierNameSyntax node)
        {
            if (node.Identifier.ValueText == from)
            {
                return node.WithIdentifier(SyntaxFactory.Identifier(to).WithTriviaFrom(node.Identifier));
            }

            return base.VisitIdentifierName(node);
        }
    }
}

public sealed class SemanticCatalogResult
{
    public int RulesApplied { get; set; }

    public bool StableBuild { get; set; }

    public List<string> Leftovers { get; } = [];

    public List<string> RemainingErrors { get; set; } = [];

    public List<string> Notes { get; } = [];
}
