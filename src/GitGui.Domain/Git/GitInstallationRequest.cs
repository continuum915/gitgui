namespace GitGui.Domain.Git;

public sealed record GitInstallationRequest(
    string? BundledGitPath = null,
    string? UserConfiguredGitPath = null,
    IReadOnlyList<string>? AdditionalSearchPaths = null);
