namespace GitGui.Domain.Git;

public enum CreateTargetState
{
    /// <summary>Nothing there yet: Git creates the folder.</summary>
    Missing,

    /// <summary>An empty folder, which is used as it is and never deleted.</summary>
    Empty,

    NotEmpty,

    /// <summary>A file, not a folder.</summary>
    NotAFolder,

    /// <summary>Not a usable absolute path, or no folder name.</summary>
    Invalid
}

/// <summary>Where a clone or a new repository would go, and whether it can go there.</summary>
public sealed record CreateTarget(string Path, CreateTargetState State)
{
    public bool IsUsable => State is CreateTargetState.Missing or CreateTargetState.Empty;

    /// <summary>Why the target cannot be used, or null when it can.</summary>
    public string? Problem => State switch
    {
        CreateTargetState.NotEmpty => $"{Path} already exists and is not empty.",
        CreateTargetState.NotAFolder => $"{Path} is a file.",
        CreateTargetState.Invalid => "Choose a location (a full folder path) and a folder name.",
        _ => null
    };
}
