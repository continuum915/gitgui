using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.UnitTests.Support;

/// <summary>In-memory ignore files, one text per destination, appended to the way the real service does.</summary>
internal sealed class FakeIgnores : IGitIgnoreService
{
    public Dictionary<IgnoreDestination, string> Files { get; } = new();

    public List<(string Root, IgnoreDestination Destination, string[] Lines)> AppendCalls { get; } = new();

    public Exception? Failure { get; set; }

    public static string PathOf(string root, IgnoreDestination destination) => destination switch
    {
        IgnoreDestination.Clone => root + "/.git/info/exclude",
        IgnoreDestination.Global => "C:/Users/test/.config/git/ignore",
        _ => root + "/.gitignore"
    };

    public Task<string> LocateAsync(string repositoryPath, IgnoreDestination destination, GitExecutableInfo executable, CancellationToken cancellationToken = default) =>
        Failure is { } failure ? Task.FromException<string>(failure) : Task.FromResult(PathOf(repositoryPath, destination));

    public Task<int> AppendAsync(string repositoryPath, IgnoreDestination destination, IReadOnlyList<string> lines, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        AppendCalls.Add((repositoryPath, destination, lines.ToArray()));
        if (Failure is { } failure)
        {
            return Task.FromException<int>(failure);
        }

        var (text, added) = IgnoreFileText.Append(Files.GetValueOrDefault(destination, string.Empty), lines);
        Files[destination] = text;
        return Task.FromResult(added);
    }
}
