namespace GitGui.Domain.Git;

public sealed record GitExecutableInfo(
    string ExecutablePath,
    string Version,
    GitExecutableSourceKind SourceKind);
