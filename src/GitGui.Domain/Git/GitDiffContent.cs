namespace GitGui.Domain.Git;

public sealed record GitDiffContent(GitDiffKind Kind, string Text, string? Notice = null);
