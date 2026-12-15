using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.UnitTests.Support;

/// <summary>An in-memory stash list. Its own class, because <see cref="FakeGit"/> already has a ListAsync for branches.</summary>
internal sealed class FakeStash : IGitStashService, IGitStashChangeService
{
    public List<GitStash> Stashes { get; } = new();

    public int ListCalls { get; private set; }

    public Exception? ListFailure { get; set; }

    public Func<CancellationToken, Task>? ListHook { get; set; }

    public List<(string? Message, bool IncludeUntracked)> PushCalls { get; } = new();

    public List<(int Index, bool Drop)> ApplyCalls { get; } = new();

    public List<int> DropCalls { get; } = new();

    public Exception? WriteFailure { get; set; }

    public GitStashApplyResult ApplyResult { get; set; } = GitStashApplyResult.Clean;

    /// <summary>Runs after a successful push, e.g. to clean the fake working tree.</summary>
    public Action? Pushed { get; set; }

    /// <summary>
    /// A stash as the parser would list it ("On &lt;branch&gt;: &lt;message&gt;", or the subject alone without a branch).
    /// Indexes are renumbered by <see cref="Add"/>.
    /// </summary>
    public static GitStash Make(string message, string? branch = "main", string? id = null, DateTimeOffset? date = null, bool untracked = false)
    {
        IReadOnlyList<string> parents = untracked ? ["aaa", "bbb", "ccc"] : ["aaa", "bbb"];
        var subject = branch is null ? message : $"On {branch}: {message}";
        return new GitStash(0, id ?? Guid.NewGuid().ToString("N"), subject, parents, date ?? DateTimeOffset.Now.AddHours(-2)) { Branch = branch, Message = message };
    }

    /// <summary>Puts stashes on top of the list, newest last in the arguments, like repeated <c>git stash push</c>.</summary>
    public void Add(params GitStash[] stashes)
    {
        foreach (var stash in stashes)
        {
            Stashes.Insert(0, stash);
        }

        Renumber();
    }

    public async Task<IReadOnlyList<GitStash>> ListAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        ListCalls++;
        if (ListHook is not null)
        {
            await ListHook(cancellationToken);
        }

        return ListFailure is null ? Stashes.ToArray() : throw ListFailure;
    }

    public Task PushAsync(string repositoryPath, string? message, bool includeUntracked, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        PushCalls.Add((message, includeUntracked));
        if (WriteFailure is not null)
        {
            throw WriteFailure;
        }

        Add(Make(string.IsNullOrWhiteSpace(message) ? "WIP on main" : message.Trim()));
        Pushed?.Invoke();
        return Task.CompletedTask;
    }

    public Task<GitStashApplyResult> ApplyAsync(string repositoryPath, int index, bool drop, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        ApplyCalls.Add((index, drop));
        if (WriteFailure is not null)
        {
            throw WriteFailure;
        }

        if (drop && ApplyResult == GitStashApplyResult.Clean)
        {
            Stashes.RemoveAt(index);
            Renumber();
        }

        return Task.FromResult(ApplyResult);
    }

    public List<bool> ReapplyCalls { get; } = new();

    /// <summary>False: Git could not restore the index, so the fake reports a plain apply.</summary>
    public bool IndexKept { get; set; } = true;

    public Task<GitStashReapply> ReapplyAsync(string repositoryPath, bool drop, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        ReapplyCalls.Add(drop);
        if (WriteFailure is not null)
        {
            throw WriteFailure;
        }

        if (drop && ApplyResult == GitStashApplyResult.Clean)
        {
            Stashes.RemoveAt(0);
            Renumber();
        }

        return Task.FromResult(new GitStashReapply(ApplyResult, IndexKept));
    }

    public Task DropAsync(string repositoryPath, int index, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        DropCalls.Add(index);
        if (WriteFailure is not null)
        {
            throw WriteFailure;
        }

        Stashes.RemoveAt(index);
        Renumber();
        return Task.CompletedTask;
    }

    private void Renumber()
    {
        for (var i = 0; i < Stashes.Count; i++)
        {
            Stashes[i] = Stashes[i] with { Index = i };
        }
    }
}
