using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>Finds merge/rebase/cherry-pick/revert operations paused inside the repository, and how far along they are.</summary>
internal sealed class GitOperationDetector
{
    private static readonly (string GitPath, GitOperationKind Kind)[] Markers =
    [
        ("MERGE_HEAD", GitOperationKind.Merge),
        ("rebase-merge", GitOperationKind.Rebase),
        ("rebase-apply", GitOperationKind.Rebase),
        ("CHERRY_PICK_HEAD", GitOperationKind.CherryPick),
        ("REVERT_HEAD", GitOperationKind.Revert)
    ];

    // Read alongside the markers in the same rev-parse call, at Markers.Length + their index.
    private static readonly string[] Extras = ["MERGE_MSG", "MERGE_AUTOSTASH", "REBASE_HEAD", "sequencer"];

    private readonly IGitProcessRunner _processRunner;

    public GitOperationDetector(IGitProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    /// <summary>The operation in progress with its details; <see cref="GitOperationKind.None"/> when there is none.</summary>
    public async Task<GitOperationProgress> DescribeAsync(
        string repositoryPath,
        GitExecutableInfo executable,
        CancellationToken cancellationToken)
    {
        var names = Markers.Select(marker => marker.GitPath).Concat(Extras).ToArray();
        var result = await _processRunner.RunAsync(
            executable.ExecutablePath,
            repositoryPath,
            ["rev-parse", .. names.SelectMany(name => new[] { "--git-path", name })],
            cancellationToken);

        var paths = result.ExitCode == 0
            ? result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(path => Path.GetFullPath(path, repositoryPath)).ToArray()
            : [];
        if (paths.Length != names.Length)
        {
            return new GitOperationProgress(GitOperationKind.None);
        }

        string Extra(int index) => paths[Markers.Length + index];
        var found = Enumerable.Range(0, Markers.Length).FirstOrDefault(index => File.Exists(paths[index]) || Directory.Exists(paths[index]), -1);
        if (found < 0)
        {
            return new GitOperationProgress(GitOperationKind.None) { HasLeftoverList = Directory.Exists(Extra(3)) };
        }

        var git = new Reader(this, repositoryPath, executable, cancellationToken);
        var kind = Markers[found].Kind;
        return kind switch
        {
            GitOperationKind.Merge => new GitOperationProgress(kind)
            {
                Source = OperationFiles.MergeSource(Read(Extra(0))) ?? OperationFiles.ShortId(Read(paths[found])),
                HasAutostash = File.Exists(Extra(1))
            },
            GitOperationKind.Rebase => await RebaseAsync(git, paths[found], Read(Extra(2))),
            _ => await SequenceAsync(git, kind, Read(paths[found]), Read(Path.Combine(Extra(3), "todo")))
        };
    }

    // A cherry-pick or revert: the commit being applied, and how many of a multi-commit sequence follow it.
    private static async Task<GitOperationProgress> SequenceAsync(Reader git, GitOperationKind kind, string? commit, string? todo)
    {
        var progress = await git.WithCommitAsync(new GitOperationProgress(kind) { Source = OperationFiles.ShortId(commit) }, commit);
        return progress with { Remaining = OperationFiles.SequencerRemaining(todo, progress.CurrentCommitId ?? commit?.Trim()) };
    }

    // rebase-merge writes msgnum/end, rebase-apply writes next/last; both write head-name, onto, orig-head and autostash.
    private static async Task<GitOperationProgress> RebaseAsync(Reader git, string folder, string? rebaseHead)
    {
        string? File(string name) => Read(Path.Combine(folder, name));
        var onto = File("onto")?.Trim();
        var plan = OperationFiles.PlanProgress(File("done"), File("git-rebase-todo"));
        var progress = new GitOperationProgress(GitOperationKind.Rebase)
        {
            Branch = OperationFiles.BranchName(File("head-name")),
            Onto = onto is null ? null : await git.NameAsync(onto) ?? OperationFiles.ShortId(onto),
            Step = plan?.Step ?? OperationFiles.Number(File("msgnum") ?? File("next")),
            Total = plan?.Total ?? OperationFiles.Number(File("end") ?? File("last")),
            OriginalHead = File("orig-head")?.Trim(),
            HasAutostash = System.IO.File.Exists(Path.Combine(folder, "autostash")),
            CurrentAction = plan?.Current,
            StoppedToEdit = System.IO.File.Exists(Path.Combine(folder, "amend"))
        };
        return await git.WithCommitAsync(progress, rebaseHead ?? File("stopped-sha") ?? File("original-commit"));
    }

    // These files are tiny; one that vanished between the check and the read (the operation just ended) reads as absent.
    private static string? Read(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private sealed class Reader(GitOperationDetector owner, string root, GitExecutableInfo executable, CancellationToken token)
    {
        private Task<GitCommandResult> RunAsync(IReadOnlyList<string> arguments) =>
            owner._processRunner.RunAsync(executable.ExecutablePath, root, arguments, token);

        public async Task<string?> NameAsync(string id)
        {
            var named = await RunAsync(["name-rev", "--name-only", "--no-undefined", id]);
            return named.ExitCode == 0 ? OperationFiles.RefName(named.StandardOutput) : null;
        }

        /// <summary>Adds the full id and subject of <paramref name="id"/> (which may be abbreviated); unchanged when it does not resolve.</summary>
        public async Task<GitOperationProgress> WithCommitAsync(GitOperationProgress progress, string? id)
        {
            var trimmed = id?.Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith('-'))
            {
                return progress;
            }

            var shown = await RunAsync(["log", "-1", "--no-color", "--format=%H%x00%s", trimmed, "--"]);
            var parts = shown.StandardOutput.TrimEnd('\n', '\r').Split('\0');
            return shown.ExitCode == 0 && parts.Length == 2
                ? progress with { CurrentCommitId = parts[0], CurrentSubject = parts[1] }
                : progress;
        }
    }
}
