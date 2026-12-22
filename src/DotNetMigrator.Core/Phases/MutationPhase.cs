using DotNetMigrator.Core.Models;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DotNetMigrator.Core.Phases;

/// <summary>
/// Legacy recipe-only namespace rewriter. Not invoked by the default pipeline.
/// Phase 3 uses SemanticCatalogPhase; System.Web string replace is not the engine.
/// </summary>
public sealed class MutationPhase
{
    private static readonly HashSet<string> IgnoredDirectoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "obj", ".git", "packages", "node_modules", "Backup",
    };

    public int Execute(string targetDirectory, MigrationRecipe recipe)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetDirectory);
        ArgumentNullException.ThrowIfNull(recipe);

        var mappings = recipe.GetOrderedNamespaceMappings();
        if (mappings.Count == 0)
        {
            return 0;
        }

        var root = Path.GetFullPath(targetDirectory);
        var rewriter = new NamespaceMappingRewriter(mappings);
        var mutatedFiles = 0;

        foreach (var file in EnumerateCSharpFiles(root))
        {
            var originalText = File.ReadAllText(file);
            var tree = CSharpSyntaxTree.ParseText(
                originalText,
                CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview),
                path: file);

            var rewrittenRoot = rewriter.Visit(tree.GetRoot());
            var updatedText = rewrittenRoot.ToFullString();
            if (updatedText == originalText)
            {
                continue;
            }

            File.WriteAllText(file, updatedText);
            mutatedFiles++;
        }

        return mutatedFiles;
    }

    private static IEnumerable<string> EnumerateCSharpFiles(string root)
    {
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(root, file);
            var ignored = relative
                .Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .Any(segment => IgnoredDirectoryNames.Contains(segment));

            if (!ignored)
            {
                yield return file;
            }
        }
    }

    private sealed class NamespaceMappingRewriter : CSharpSyntaxRewriter
    {
        private readonly IReadOnlyList<(string From, string To)> _mappings;

        public NamespaceMappingRewriter(IReadOnlyList<(string From, string To)> mappings)
        {
            _mappings = mappings;
        }

        public override SyntaxNode? VisitUsingDirective(UsingDirectiveSyntax node)
        {
            var visited = (UsingDirectiveSyntax)base.VisitUsingDirective(node)!;
            if (visited.Name is null)
            {
                return visited;
            }

            var name = visited.Name.ToString();
            if (!TryRewrite(name, out var rewritten))
            {
                return visited;
            }

            return visited.WithName(ParseNamePreservingTrivia(rewritten, visited.Name));
        }

        public override SyntaxNode? VisitQualifiedName(QualifiedNameSyntax node)
        {
            var text = node.ToString();
            if (TryRewrite(text, out var rewritten))
            {
                return ParseNamePreservingTrivia(rewritten, node);
            }

            return base.VisitQualifiedName(node);
        }

        public override SyntaxNode? VisitAliasQualifiedName(AliasQualifiedNameSyntax node)
        {
            var text = node.ToString();
            if (TryRewrite(text, out var rewritten))
            {
                return ParseNamePreservingTrivia(rewritten, node);
            }

            return base.VisitAliasQualifiedName(node);
        }

        public override SyntaxNode? VisitMemberAccessExpression(MemberAccessExpressionSyntax node)
        {
            var text = node.ToString();
            if (TryRewrite(text, out var rewritten))
            {
                return SyntaxFactory.ParseExpression(rewritten).WithTriviaFrom(node);
            }

            return base.VisitMemberAccessExpression(node);
        }

        public override SyntaxNode? VisitNamespaceDeclaration(NamespaceDeclarationSyntax node)
        {
            var visited = (NamespaceDeclarationSyntax)base.VisitNamespaceDeclaration(node)!;
            var name = visited.Name.ToString();
            if (!TryRewrite(name, out var rewritten))
            {
                return visited;
            }

            return visited.WithName(ParseNamePreservingTrivia(rewritten, visited.Name));
        }

        public override SyntaxNode? VisitFileScopedNamespaceDeclaration(FileScopedNamespaceDeclarationSyntax node)
        {
            var visited = (FileScopedNamespaceDeclarationSyntax)base.VisitFileScopedNamespaceDeclaration(node)!;
            var name = visited.Name.ToString();
            if (!TryRewrite(name, out var rewritten))
            {
                return visited;
            }

            return visited.WithName(ParseNamePreservingTrivia(rewritten, visited.Name));
        }

        private bool TryRewrite(string original, out string rewritten)
        {
            foreach (var (from, to) in _mappings)
            {
                if (original.Equals(from, StringComparison.Ordinal))
                {
                    rewritten = to;
                    return true;
                }

                if (original.StartsWith(from + ".", StringComparison.Ordinal))
                {
                    rewritten = to + original[from.Length..];
                    return true;
                }
            }

            rewritten = original;
            return false;
        }

        private static NameSyntax ParseNamePreservingTrivia(string name, SyntaxNode original)
        {
            return SyntaxFactory.ParseName(name).WithTriviaFrom(original);
        }
    }
}
