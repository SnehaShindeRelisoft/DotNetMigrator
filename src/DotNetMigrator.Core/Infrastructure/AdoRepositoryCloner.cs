using System.Text;

namespace DotNetMigrator.Core.Infrastructure;

public sealed class CloneResult
{
    public bool Succeeded { get; init; }

    public string ClonePath { get; init; } = string.Empty;

    public string SourceUrl { get; init; } = string.Empty;

    public string? Branch { get; init; }

    public string Output { get; init; } = string.Empty;

    public string? Error { get; init; }
}

/// <summary>
/// Clones an Azure DevOps (or any Git) repository before the pipeline starts.
/// Tokens are read from environment variables and never written to logs.
/// </summary>
public static class AdoRepositoryCloner
{
    public static CloneResult Clone(string url, string destinationPath, string? branch = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);

        var destination = Path.GetFullPath(destinationPath);
        if (Directory.Exists(destination) && Directory.EnumerateFileSystemEntries(destination).Any())
        {
            return new CloneResult
            {
                Succeeded = false,
                ClonePath = destination,
                SourceUrl = url,
                Branch = branch,
                Error = $"Clone destination already exists and is not empty: {destination}",
            };
        }

        if (File.Exists(destination))
        {
            return new CloneResult
            {
                Succeeded = false,
                ClonePath = destination,
                SourceUrl = url,
                Branch = branch,
                Error = $"Clone destination is a file, not a folder: {destination}",
            };
        }

        var parent = Path.GetDirectoryName(destination);
        if (!string.IsNullOrWhiteSpace(parent))
        {
            Directory.CreateDirectory(parent);
        }

        var arguments = new List<string>();
        var header = BuildAuthHeader(url);
        if (header is not null)
        {
            arguments.Add("-c");
            arguments.Add("http.extraheader=" + header);
        }

        arguments.Add("clone");
        arguments.Add("--depth");
        arguments.Add("1");
        if (!string.IsNullOrWhiteSpace(branch))
        {
            arguments.Add("--branch");
            arguments.Add(branch.Trim());
        }

        arguments.Add(url);
        arguments.Add(destination);

        try
        {
            var process = ExternalProcess.Run("git", arguments, Path.GetTempPath(), TimeSpan.FromMinutes(10));
            if (process.ExitCode != 0)
            {
                return new CloneResult
                {
                    Succeeded = false,
                    ClonePath = destination,
                    SourceUrl = url,
                    Branch = branch,
                    Output = process.CombinedOutput,
                    Error = $"git clone exited with code {process.ExitCode}.",
                };
            }

            return new CloneResult
            {
                Succeeded = true,
                ClonePath = destination,
                SourceUrl = url,
                Branch = branch,
                Output = process.CombinedOutput,
            };
        }
        catch (Exception ex)
        {
            return new CloneResult
            {
                Succeeded = false,
                ClonePath = destination,
                SourceUrl = url,
                Branch = branch,
                Error = ex.Message,
            };
        }
    }

    private static string? BuildAuthHeader(string url)
    {
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var pat = FirstNonEmpty(
            Environment.GetEnvironmentVariable("AZURE_DEVOPS_EXT_PAT"),
            Environment.GetEnvironmentVariable("ADO_PAT"),
            Environment.GetEnvironmentVariable("AZURE_DEVOPS_PAT"));
        if (pat is not null)
        {
            return "Authorization: Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(":" + pat));
        }

        var systemToken = Environment.GetEnvironmentVariable("SYSTEM_ACCESSTOKEN");
        if (!string.IsNullOrWhiteSpace(systemToken))
        {
            return "Authorization: Bearer " + systemToken.Trim();
        }

        return null;
    }

    private static string? FirstNonEmpty(params string?[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return null;
    }
}
