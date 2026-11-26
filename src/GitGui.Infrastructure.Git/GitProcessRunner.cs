using System.Diagnostics;
using System.Text;
using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

public sealed class GitProcessRunner : IGitProcessRunner
{
    // After termination, wait this long for output pipes to close; a process that escaped must not hang the UI.
    private static readonly TimeSpan PipeDrainTimeout = TimeSpan.FromSeconds(3);

    public Task<GitCommandResult> RunAsync(
        string executablePath,
        string workingDirectory,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken = default,
        int? maxOutputChars = null) =>
        RunCoreAsync(executablePath, workingDirectory, arguments, null, cancellationToken, maxOutputChars);

    public Task<GitCommandResult> RunStreamingAsync(
        string executablePath,
        string workingDirectory,
        IReadOnlyList<string> arguments,
        Action<string> onErrorLine,
        CancellationToken cancellationToken = default) =>
        RunCoreAsync(executablePath, workingDirectory, arguments, onErrorLine, cancellationToken, null);

    public Task<GitCommandResult> RunWithEnvironmentAsync(
        string executablePath,
        string workingDirectory,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string> environment,
        CancellationToken cancellationToken = default) =>
        RunCoreAsync(executablePath, workingDirectory, arguments, null, cancellationToken, null, environment);

    public async Task<GitBytesResult> RunBytesAsync(
        string executablePath,
        string workingDirectory,
        IReadOnlyList<string> arguments,
        byte[]? input,
        CancellationToken cancellationToken = default)
    {
        Validate(executablePath, workingDirectory);
        using var process = new Process { StartInfo = CreateStartInfo(executablePath, workingDirectory, arguments) };
        process.Start();
        using var guard = ProcessTreeGuard.Attach(process);

        // Readers start before the input is written, so Git never blocks on a full output pipe while we write.
        using var output = new MemoryStream();
        var error = new BoundedOutputReader(process.StandardError, null, guard.Terminate);
        var errorText = error.ReadAsync();
        var readers = Task.WhenAll(process.StandardOutput.BaseStream.CopyToAsync(output), errorText);

        try
        {
            await WriteInputAsync(process, input, cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            await TerminateAndWaitAsync(process, guard, readers);
            throw;
        }

        await readers;
        await process.WaitForExitAsync(CancellationToken.None);
        return new GitBytesResult(process.ExitCode, output.ToArray(), await errorText);
    }

    private static async Task WriteInputAsync(Process process, byte[]? input, CancellationToken cancellationToken)
    {
        var stdin = process.StandardInput.BaseStream;
        if (input is not null)
        {
            try
            {
                await stdin.WriteAsync(input, cancellationToken);
                await stdin.FlushAsync(cancellationToken);
            }
            catch (IOException)
            {
                // Git exited before reading everything (it refused); its exit code and stderr say why.
            }
        }

        process.StandardInput.Close();
    }

    private static void Validate(string executablePath, string workingDirectory)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            throw new ArgumentException("Executable path is required.", nameof(executablePath));
        }

        if (string.IsNullOrWhiteSpace(workingDirectory))
        {
            throw new ArgumentException("Working directory is required.", nameof(workingDirectory));
        }
    }

    private static async Task<GitCommandResult> RunCoreAsync(
        string executablePath,
        string workingDirectory,
        IReadOnlyList<string> arguments,
        Action<string>? onErrorLine,
        CancellationToken cancellationToken,
        int? maxOutputChars,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        Validate(executablePath, workingDirectory);
        using var process = new Process { StartInfo = CreateStartInfo(executablePath, workingDirectory, arguments) };
        foreach (var (name, value) in environment ?? new Dictionary<string, string>())
        {
            process.StartInfo.Environment[name] = value;
        }

        process.Start();
        using var guard = ProcessTreeGuard.Attach(process);
        process.StandardInput.Close();

        var output = new BoundedOutputReader(process.StandardOutput, maxOutputChars, guard.Terminate);
        var error = new BoundedOutputReader(process.StandardError, maxOutputChars, guard.Terminate, onErrorLine);
        var readers = Task.WhenAll(output.ReadAsync(), error.ReadAsync());

        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            await TerminateAndWaitAsync(process, guard, readers);
            throw;
        }

        var texts = await readers;
        await process.WaitForExitAsync(CancellationToken.None);
        return new GitCommandResult(process.ExitCode, texts[0], texts[1], output.Exceeded || error.Exceeded);
    }

    private static ProcessStartInfo CreateStartInfo(
        string executablePath,
        string workingDirectory,
        IReadOnlyList<string> arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executablePath,
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
            UseShellExecute = false,
            CreateNoWindow = true
        };

        // Never block on credential prompts, and avoid opportunistic index writes during reads.
        startInfo.Environment["GIT_TERMINAL_PROMPT"] = "0";
        startInfo.Environment["GIT_OPTIONAL_LOCKS"] = "0";

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        return startInfo;
    }

    // Returns only once the process (and, via the guard, everything it started) is gone.
    private static async Task TerminateAndWaitAsync(Process process, ProcessTreeGuard guard, Task readers)
    {
        guard.Terminate();
        await process.WaitForExitAsync(CancellationToken.None);

        try
        {
            await readers.WaitAsync(PipeDrainTimeout);
        }
        catch (Exception)
        {
            // Output of a cancelled command is irrelevant; the task is observed so none is left faulted.
        }
    }
}
