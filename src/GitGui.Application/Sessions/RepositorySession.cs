using GitGui.Domain.Git;

namespace GitGui.Application.Sessions;

/// <summary>An immutable, validated repository target. Only the session service replaces it.</summary>
public sealed record RepositorySession(Guid Id, string Root, GitExecutableInfo Executable);
