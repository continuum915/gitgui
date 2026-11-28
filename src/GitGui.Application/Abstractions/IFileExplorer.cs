namespace GitGui.Application.Abstractions;

/// <summary>The platform's file manager (Explorer on Windows): shows a folder to the user. Never changes anything.</summary>
public interface IFileExplorer
{
    /// <summary>Opens a file manager window on <paramref name="path"/>, an existing folder.</summary>
    /// <exception cref="DirectoryNotFoundException">The folder does not exist.</exception>
    void OpenFolder(string path);
}
