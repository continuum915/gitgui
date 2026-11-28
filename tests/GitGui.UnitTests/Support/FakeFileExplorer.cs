using GitGui.Application.Abstractions;

namespace GitGui.UnitTests.Support;

/// <summary>Records the folders the app asked to show instead of opening Explorer; can be told to fail.</summary>
internal sealed class FakeFileExplorer : IFileExplorer
{
    public List<string> Opened { get; } = [];

    public Exception? Failure { get; set; }

    public void OpenFolder(string path)
    {
        if (Failure is not null)
        {
            throw Failure;
        }

        Opened.Add(path);
    }
}
