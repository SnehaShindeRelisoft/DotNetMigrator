using DotNetMigrator.AI;
using DotNetMigrator.Core.Infrastructure;
using DotNetMigrator.Core.Models;
using DotNetMigrator.Core.Reporting;
using DotNetMigrator.Core.Validation;

namespace DotNetMigrator.Core.Phases;

/// <summary>
/// Phase 5: build, optional tests, capped AI mop, git rollback. AI is not the migrator.
/// </summary>
public sealed class ValidationPhase
{
    public const int MaxRepairAttempts = 8;

    private readonly ISyntaxFixClient _syntaxFixClient;
    private readonly DotNetBuildSandbox _sandbox = new();

    public ValidationPhase(ISyntaxFixClient syntaxFixClient)
    {
        _syntaxFixClient = syntaxFixClient ?? throw new ArgumentNullException(nameof(syntaxFixClient));
    }

    public async Task<RepositoryValidationResult> ExecuteAsync(
        string repositoryPath,
        MigrationSettings? settings = null,
        CancellationToken cancellationToken = default)
    {
        settings ??= new MigrationSettings { Recipe = MigrationRecipe.CreateDefault() };
        var repo = Path.GetFullPath(repositoryPath);
        var result = new RepositoryValidationResult { RepositoryPath = repo };
        var aiPatchedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (settings.DryRun)
        {
            result.Notes.Add("Dry-run: skipped build, tests, and AI.");
            result.Outcome = MigrationOutcome.DryRun;
            result.BuildSucceeded = true;
            result.FinalBuildSucceeded = true;
            return result;
        }

        var build = _sandbox.Build(repo);
        result.InitialBuildSucceeded = build.Succeeded;
        result.LastExitCode = build.ExitCode;

        string? snapshotPath = null;
        try
        {
            if (!build.Succeeded && !settings.SkipAi && _syntaxFixClient.IsAvailable)
            {
                // Create a working snapshot so we can restore the repo on catastrophic failures (tests failed or AI gone wrong).
                try
                {
                    snapshotPath = CreateRepositorySnapshot(repo);
                    result.Notes.Add($"Created local snapshot: {snapshotPath}");
                }
                catch (Exception ex)
                {
                    result.Notes.Add($"Failed to create repository snapshot: {ex.Message}");
                    snapshotPath = null;
                }

                build = await RepairWithAiAsync(repo, build, settings, result, aiPatchedFiles, snapshotPath, cancellationToken);
            }
            else if (!build.Succeeded && !_syntaxFixClient.IsAvailable && !settings.SkipAi)
            {
                result.Notes.Add("No AI API key is configured (set GEMINI_API_KEY or OPENAI_API_KEY); compiler errors were left unfixed.");
            }

            result.FinalBuildSucceeded = build.Succeeded;
            result.BuildSucceeded = build.Succeeded;
            result.RemainingErrors = build.Diagnostics.Take(12).Select(item => item.Display).ToList();

            if (build.Succeeded && settings.RunTests)
            {
                var tests = _sandbox.Test(repo);
                result.TestsRan = tests.Attempted;
                result.TestsSucceeded = tests.Succeeded;
                result.FailedTests = tests.FailedTests.ToList();
                if (tests.Attempted && !tests.Succeeded)
                {
                    result.Notes.Add("Tests failed. Rolling back AI-patched files (compile-only is not enough).");
                    RollbackAllAiPatches(repo, snapshotPath, aiPatchedFiles, result);

                    result.TestsSucceeded = false;
                    result.FinalBuildSucceeded = false;
                    result.Outcome = MigrationOutcome.Failed;
                    return result;
                }
            }

            result.Outcome = !result.FinalBuildSucceeded
                ? MigrationOutcome.Failed
                : result.Rollbacks > 0
                    ? MigrationOutcome.SucceededWithRollbacks
                    : MigrationOutcome.Succeeded;
            return result;
        }
        finally
        {
            if (!string.IsNullOrWhiteSpace(snapshotPath))
            {
                DeleteSnapshot(snapshotPath);
            }
        }
    }

    private static void RollbackAllAiPatches(
        string repositoryPath,
        string? snapshotPath,
        HashSet<string> aiPatchedFiles,
        RepositoryValidationResult result)
    {
        var allReverted = true;
        foreach (var file in aiPatchedFiles.ToArray())
        {
            allReverted &= TryRollbackFile(repositoryPath, file, snapshotPath, result, []);
        }

        if (!allReverted && !string.IsNullOrWhiteSpace(snapshotPath))
        {
            try
            {
                RestoreRepositorySnapshot(repositoryPath, snapshotPath, result);
            }
            catch (Exception ex)
            {
                result.Notes.Add($"Snapshot restore failed: {ex.Message}");
            }
        }

        aiPatchedFiles.Clear();
    }

    private async Task<BuildAttemptResult> RepairWithAiAsync(
        string repo,
        BuildAttemptResult build,
        MigrationSettings settings,
        RepositoryValidationResult result,
        HashSet<string> aiPatchedFiles,
        string? snapshotPath,
        CancellationToken cancellationToken)
    {
        var rolledBack = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var attempts = 0;
        var fileAttempts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        const int MaxAttemptsPerFile = 3;

        while (!build.Succeeded && attempts < MaxRepairAttempts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var diagnostic = SelectNextDiagnostic(repo, build, rolledBack);
            if (diagnostic?.FilePath is null)
            {
                break;
            }

            var filePath = ResolveDiagnosticPath(repo, diagnostic.FilePath);
            if (!File.Exists(filePath) || !filePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            {
                result.Notes.Add($"Skipped non-C# or missing diagnostic target: {diagnostic.FilePath}");
                rolledBack.Add(filePath);
                continue;
            }

            fileAttempts.TryGetValue(filePath, out var thisFileAttempts);
            if (thisFileAttempts >= MaxAttemptsPerFile)
            {
                result.Notes.Add($"Skipped '{Path.GetFileName(filePath)}' after {MaxAttemptsPerFile} AI attempts.");
                rolledBack.Add(filePath);
                continue;
            }

            attempts++;
            result.AiAttempts++;
            fileAttempts[filePath] = thisFileAttempts + 1;

            var snippet = SourceSnippetExtractor.Extract(filePath, diagnostic.Line);
            var request = new SyntaxFixRequest
            {
                FilePath = filePath,
                ErrorCode = diagnostic.ErrorCode,
                ErrorMessage = diagnostic.Message,
                Snippet = snippet.Text,
                StartLine = snippet.StartLine,
                EndLine = snippet.EndLine,
                TargetFramework = settings.TargetFramework,
                Symbol = diagnostic.Message,
            };

            string? fix;
            try
            {
                fix = await _syntaxFixClient.RequestFixAsync(request, cancellationToken);
            }
            catch (Exception ex)
            {
                result.Notes.Add($"AI request failed for '{Path.GetFileName(filePath)}': {ex.Message}");
                // On transient AI errors, prefer to restore the snapshot to avoid partial edits.
                if (!string.IsNullOrWhiteSpace(snapshotPath))
                {
                    try
                    {
                        RestoreRepositorySnapshot(repo, snapshotPath, result);
                        aiPatchedFiles.Clear();
                        result.Notes.Add("Restored repository from snapshot after AI error.");
                    }
                    catch (Exception restoreEx)
                    {
                        result.Notes.Add($"Snapshot restore failed: {restoreEx.Message}");
                    }
                }

                build = _sandbox.Build(repo);
                result.LastExitCode = build.ExitCode;
                break;
            }

            if (string.IsNullOrWhiteSpace(fix))
            {
                result.Notes.Add($"AI returned an empty fix for '{Path.GetFileName(filePath)}'.");
                rolledBack.Add(filePath);
                continue;
            }

            // Apply the fix and rebuild.
            SourceSnippetExtractor.ReplaceRange(filePath, snippet.StartLine, snippet.EndLine, fix);
            aiPatchedFiles.Add(filePath);
            build = _sandbox.Build(repo);
            result.LastExitCode = build.ExitCode;

            if (build.Succeeded)
            {
                result.AiFixesAccepted++;
                break;
            }

            if (FileStillHasErrors(repo, filePath, build))
            {
                result.Notes.Add(
                    $"AI patch failed compilation for '{Path.GetFileName(filePath)}' ({diagnostic.ErrorCode}). Rolling back.");
                // Prefer git checkout rollback when available; otherwise restore the file from the snapshot.
                var reverted = TryRollbackFile(repo, filePath, snapshotPath, result, rolledBack);
                if (!reverted && !string.IsNullOrWhiteSpace(snapshotPath))
                {
                    try
                    {
                        RestoreRepositorySnapshot(repo, snapshotPath, result);
                        aiPatchedFiles.Clear();
                        reverted = true;
                    }
                    catch (Exception restoreEx)
                    {
                        result.Notes.Add($"Snapshot restore failed: {restoreEx.Message}");
                    }
                }

                if (reverted)
                {
                    aiPatchedFiles.Remove(filePath);
                }

                build = _sandbox.Build(repo);
                result.LastExitCode = build.ExitCode;
                continue;
            }

            result.AiFixesAccepted++;
        }

        return build;
    }

    private static CompilerDiagnostic? SelectNextDiagnostic(
        string repositoryPath,
        BuildAttemptResult build,
        HashSet<string> skippedFiles)
    {
        foreach (var diagnostic in build.FileDiagnostics)
        {
            var path = ResolveDiagnosticPath(repositoryPath, diagnostic.FilePath!);
            if (skippedFiles.Contains(path) || IsMsbuildInfrastructure(path) || diagnostic.ErrorCode.Equals("CS2012", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return new CompilerDiagnostic
            {
                FilePath = path,
                Line = diagnostic.Line,
                Column = diagnostic.Column,
                ErrorCode = diagnostic.ErrorCode,
                Message = diagnostic.Message,
            };
        }

        return null;
    }

    private static bool IsMsbuildInfrastructure(string path) =>
        path.Contains($"{Path.DirectorySeparatorChar}sdk{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
        || path.EndsWith(".targets", StringComparison.OrdinalIgnoreCase)
        || path.EndsWith(".props", StringComparison.OrdinalIgnoreCase);

    private static bool FileStillHasErrors(string repositoryPath, string filePath, BuildAttemptResult build)
    {
        return build.FileDiagnostics.Any(diagnostic =>
        {
            var path = ResolveDiagnosticPath(repositoryPath, diagnostic.FilePath!);
            return string.Equals(path, filePath, StringComparison.OrdinalIgnoreCase);
        });
    }

    private static string ResolveDiagnosticPath(string repositoryPath, string diagnosticPath)
    {
        return Path.IsPathRooted(diagnosticPath)
            ? Path.GetFullPath(diagnosticPath)
            : Path.GetFullPath(Path.Combine(repositoryPath, diagnosticPath));
    }

    private static bool TryRollbackFile(
        string repositoryPath,
        string filePath,
        string? snapshotPath,
        RepositoryValidationResult result,
        HashSet<string> rolledBack)
    {
        try
        {
            return RollbackFile(repositoryPath, filePath, snapshotPath, result, rolledBack);
        }
        catch (Exception ex)
        {
            result.Notes.Add($"Rollback failed for '{Path.GetFileName(filePath)}': {ex.Message}");
            return false;
        }
    }

    private static bool RollbackFile(
        string repositoryPath,
        string filePath,
        string? snapshotPath,
        RepositoryValidationResult result,
        HashSet<string> rolledBack)
    {
        rolledBack.Add(filePath);
        var relative = Path.GetRelativePath(repositoryPath, filePath).Replace('\\', '/');
        if (IsGitRepository(repositoryPath))
        {
            var process = ExternalProcess.Run(
                "git",
                ["checkout", "--", relative],
                repositoryPath,
                TimeSpan.FromSeconds(30));

            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"git checkout failed for '{relative}'. {process.CombinedOutput.Trim()}");
            }

            RecordRollback(result, relative);
            return true;
        }

        if (!string.IsNullOrWhiteSpace(snapshotPath))
        {
            var snapshotFile = Path.Combine(snapshotPath, Path.GetRelativePath(repositoryPath, filePath));
            if (File.Exists(snapshotFile))
            {
                File.Copy(snapshotFile, filePath, overwrite: true);
                RecordRollback(result, relative);
                result.Notes.Add($"Restored '{relative}' from local snapshot (not a Git repository).");
                return true;
            }
        }

        result.Notes.Add($"Cannot roll back '{relative}': target is not a Git repository and no snapshot copy exists.");
        return false;
    }

    private static void RecordRollback(RepositoryValidationResult result, string relative)
    {
        result.Rollbacks++;
        result.RolledBackFiles.Add(relative);
    }

    private static bool IsGitRepository(string directory)
    {
        var gitMetadata = Path.Combine(directory, ".git");
        return Directory.Exists(gitMetadata) || File.Exists(gitMetadata);
    }

    // Create a lightweight snapshot of the repository (files copy) so we can restore on catastrophic failures.
    private static string CreateRepositorySnapshot(string repositoryPath)
    {
        var snapshotRoot = Path.Combine(Path.GetTempPath(), "dotnetmigrator_snapshot_" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(snapshotRoot);
        CopyDirectory(repositoryPath, snapshotRoot, new[] { ".git", "bin", "obj", ".vs", "packages", "node_modules" });
        return snapshotRoot;
    }

    private static void RestoreRepositorySnapshot(string repositoryPath, string snapshotPath, RepositoryValidationResult result)
    {
        if (!Directory.Exists(snapshotPath))
        {
            result.Notes.Add($"Snapshot not found: {snapshotPath}");
            return;
        }

        CopyDirectory(snapshotPath, repositoryPath, Array.Empty<string>(), overwrite: true);
        result.Notes.Add("Repository restored from snapshot.");
    }

    private static void DeleteSnapshot(string snapshotPath)
    {
        try
        {
            if (Directory.Exists(snapshotPath))
            {
                Directory.Delete(snapshotPath, recursive: true);
            }
        }
        catch

        {
            // ignore cleanup failures
        }
    }

    private static void CopyDirectory(string sourceDir, string destDir, IEnumerable<string> excludedNames, bool overwrite = false)
    {
        var excluded = new HashSet<string>(excludedNames, StringComparer.OrdinalIgnoreCase);
        foreach (var dir in Directory.EnumerateDirectories(sourceDir, "*", SearchOption.AllDirectories))
        {
            var name = Path.GetFileName(dir) ?? string.Empty;
            if (excluded.Contains(name))
            {
                continue;
            }

            var relative = Path.GetRelativePath(sourceDir, dir);
            var targetDir = Path.Combine(destDir, relative);
            Directory.CreateDirectory(targetDir);
        }

        foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            var parts = file.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (parts.Any(part => excluded.Contains(part)))
            {
                continue;
            }

            var relative = Path.GetRelativePath(sourceDir, file);
            var dest = Path.Combine(destDir, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(dest) ?? destDir);
            File.Copy(file, dest, overwrite);
        }
    }
}
