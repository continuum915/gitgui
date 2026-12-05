using GitGui.Domain.App;

namespace GitGui.Application.Abstractions;

/// <summary>The platform's terminal: opens a shell window in a folder for the user. Never changes anything itself.</summary>
public interface ITerminalLauncher
{
    /// <summary>
    /// Opens <paramref name="choice"/> with <paramref name="path"/>, an existing folder, as its working directory. When that
    /// terminal can't be used, the auto-detected one opens instead and the result says why; otherwise the result is null.
    /// </summary>
    /// <exception cref="DirectoryNotFoundException">The folder does not exist.</exception>
    string? OpenAt(string path, TerminalChoice choice);

    /// <summary>Why <paramref name="choice"/> can't be used on this machine ("not installed"), or null when it can.</summary>
    string? Unavailable(TerminalChoice choice);
}
