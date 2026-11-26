namespace GitGui.Domain.Git;

public sealed record GitDiffTarget(string Path, string? OriginalPath, GitDiffSide Side);
