namespace GitGui.Domain.Git;

public sealed record GitCommandResult(
    int ExitCode,
    string StandardOutput,
    string StandardError,
    bool OutputTruncated = false)
{
    public void EnsureSuccess(string? message = null)
    {
        if (ExitCode == 0)
        {
            return;
        }

        throw new GitCommandException(
            message ?? $"Git command failed with exit code {ExitCode}.",
            this);
    }
}
