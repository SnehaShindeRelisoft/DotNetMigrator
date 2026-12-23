using System.Diagnostics;
using System.Text;

namespace DotNetMigrator.Core.Infrastructure;

internal static class ExternalProcess
{
    public static ExternalProcessResult Run(
        string fileName,
        IEnumerable<string> arguments,
        string workingDirectory,
        TimeSpan? timeout = null)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        try
        {
            using var process = Process.Start(startInfo)
                ?? throw new InvalidOperationException($"Failed to start '{fileName}'.");

            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            using var timeoutCts = new CancellationTokenSource(timeout ?? TimeSpan.FromMinutes(5));

            try
            {
                process.WaitForExitAsync(timeoutCts.Token).GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                    process.WaitForExit(5000);
                }
                catch
                {
                    // ignored
                }

                try
                {
                    Task.WhenAll(stdoutTask, stderrTask).Wait(TimeSpan.FromSeconds(5));
                }
                catch
                {
                    // ignored
                }

                throw new TimeoutException($"'{fileName}' exceeded the allotted time in '{workingDirectory}'.");
            }

            Task.WhenAll(stdoutTask, stderrTask).GetAwaiter().GetResult();
            return new ExternalProcessResult(process.ExitCode, stdoutTask.Result, stderrTask.Result);
        }
        catch (Exception ex) when (ex is not InvalidOperationException and not TimeoutException)
        {
            throw new InvalidOperationException(
                $"Unable to run '{fileName}' in '{workingDirectory}'. Ensure it is installed and on PATH.",
                ex);
        }
    }
}

internal readonly record struct ExternalProcessResult(int ExitCode, string StandardOutput, string StandardError)
{
    public string CombinedOutput =>
        string.Join(Environment.NewLine, new[] { StandardOutput, StandardError }.Where(static text => !string.IsNullOrWhiteSpace(text)));
}
