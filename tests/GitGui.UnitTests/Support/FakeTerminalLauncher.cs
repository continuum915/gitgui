using GitGui.Application.Abstractions;
using GitGui.Domain.App;

namespace GitGui.UnitTests.Support;

/// <summary>
/// Records the folders and terminals the app asked to open instead of starting one; can be told to fail, or that a terminal
/// is missing (it then records the auto-detected one and returns a note, as the real launcher does).
/// </summary>
internal sealed class FakeTerminalLauncher : ITerminalLauncher
{
    public List<string> Opened { get; } = [];

    public List<TerminalChoice> Choices { get; } = [];

    public Dictionary<TerminalChoice, string> Missing { get; } = [];

    public Exception? Failure { get; set; }

    public string? OpenAt(string path, TerminalChoice choice)
    {
        if (Failure is not null)
        {
            throw Failure;
        }

        Opened.Add(path);
        if (Unavailable(choice) is { } reason)
        {
            Choices.Add(TerminalChoice.AutoDetect);
            return $"{choice.Label()} couldn't be used ({reason}), so the detected terminal opened instead.";
        }

        Choices.Add(choice);
        return null;
    }

    public string? Unavailable(TerminalChoice choice) => Missing.GetValueOrDefault(choice);
}
