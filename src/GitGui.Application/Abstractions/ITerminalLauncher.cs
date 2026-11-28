namespace GitGui.Application.Abstractions;

/// <summary>The platform's terminal: opens a shell window in a folder for the user. Never changes anything itself.</summary>
public interface ITerminalLauncher
{
    /// <summary>Opens a terminal window whose working directory is <paramref name="path"/>, an existing folder.</summary>
    /// <exception cref="DirectoryNotFoundException">The folder does not exist.</exception>
    void OpenAt(string path);
}
