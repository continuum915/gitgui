using GitGui.Application.Abstractions;

namespace GitGui.UnitTests.Support;

/// <summary>Records the folders the app asked to open a terminal in instead of starting one; can be told to fail.</summary>
internal sealed class FakeTerminalLauncher : ITerminalLauncher
{
    public List<string> Opened { get; } = [];

    public Exception? Failure { get; set; }

    public void OpenAt(string path)
    {
        if (Failure is not null)
        {
            throw Failure;
        }

        Opened.Add(path);
    }
}
