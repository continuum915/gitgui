namespace GitGui.Domain.Git;

/// <summary>A finished clone: where it is and whether it has submodules, which a plain clone does not fetch.</summary>
public sealed record GitCloneResult(string Path, bool UsesSubmodules);
