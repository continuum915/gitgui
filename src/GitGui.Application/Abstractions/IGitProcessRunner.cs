using GitGui.Domain.Git;

namespace GitGui.Application.Abstractions;

public interface IGitProcessRunner
{
    /// <summary>
    /// Runs Git. When cancelled, the process tree is terminated and awaited before the
    /// returned task completes, so callers may treat completion as "no process is running".
    /// A <paramref name="maxOutputChars"/> limit stops the process and flags the result as truncated.
    /// </summary>
    Task<GitCommandResult> RunAsync(
        string executablePath,
        string workingDirectory,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken = default,
        int? maxOutputChars = null);

    /// <summary>
    /// As <see cref="RunAsync"/>, and also reports each line Git writes to stderr as it arrives (split on CR and LF, since
    /// Git redraws a progress line with CR). <paramref name="onErrorLine"/> runs on a background thread.
    /// </summary>
    Task<GitCommandResult> RunStreamingAsync(
        string executablePath,
        string workingDirectory,
        IReadOnlyList<string> arguments,
        Action<string> onErrorLine,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs Git with <paramref name="input"/> written to its stdin (when given) and returns stdout as raw bytes, for
    /// patches that must survive byte for byte (no text decoding on the way in or out).
    /// </summary>
    Task<GitBytesResult> RunBytesAsync(
        string executablePath,
        string workingDirectory,
        IReadOnlyList<string> arguments,
        byte[]? input,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// As <see cref="RunAsync"/>, with <paramref name="environment"/> set for this one call (for example <c>GIT_EDITOR=:</c>
    /// so Git keeps a prepared message instead of opening an editor). Entries override the inherited environment.
    /// </summary>
    Task<GitCommandResult> RunWithEnvironmentAsync(
        string executablePath,
        string workingDirectory,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string> environment,
        CancellationToken cancellationToken = default);
}
