using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;

namespace GitGui.IntegrationTests.Support;

/// <summary>
/// What the streaming remote tests share. Git runs against local bare remotes; a held phase is a
/// server-side script that prints a status line ("Checking policy...") and waits, so a test cancels on that report, never
/// on a timer.
/// </summary>
internal static class RemoteProgress
{
    public static readonly GitRemoteService Service = new(new GitProcessRunner());

    /// <summary>Commits <paramref name="count"/> files of random bytes (incompressible), enough objects for a real pack.</summary>
    public static async Task CommitRandomFilesAsync(TempRepo repo, int count = 120, int size = 40_000, int seed = 7)
    {
        var random = new Random(seed);
        Directory.CreateDirectory(Path.Combine(repo.Root, "data"));
        for (var i = 0; i < count; i++)
        {
            var bytes = new byte[size];
            random.NextBytes(bytes);
            File.WriteAllBytes(Path.Combine(repo.Root, "data", $"blob{seed}-{i}.bin"), bytes);
        }

        await repo.GitAsync("add", "data");
        await repo.GitAsync("commit", "-q", "-m", $"{count} random files");
    }

    /// <summary>A hook in a bare remote that prints <paramref name="status"/> to the client and then waits (until killed).</summary>
    public static void HoldingHook(TempRepo bare, string hook, string status) =>
        File.WriteAllText(Path.Combine(bare.Root, "hooks", hook), $"#!/bin/sh\necho '{status}' >&2\nsleep 30\n");

    /// <summary>
    /// Makes the remote's upload-pack stop after sending 1 MiB of the pack and print "Holding the pack..." (via
    /// <c>uploadpack.packObjectsHook</c>, allowed from the command line), so a fetch is held while receiving.
    /// </summary>
    public static async Task HoldPackAfterOneMegabyteAsync(TempRepo local, TempRepo origin)
    {
        var script = Path.Combine(origin.Root, "hold-pack.sh").Replace('\\', '/');
        File.WriteAllText(
            script,
            "#!/bin/sh\n\"$@\" | { dd bs=65536 count=16 iflag=fullblock status=none; echo 'Holding the pack...' >&2; sleep 30; cat; }\n");
        await local.GitAsync("config", "remote.origin.uploadpack", $"git -c uploadpack.packObjectsHook='sh {script}' upload-pack");
    }

    public static string[] TempPackFiles(TempRepo repo) =>
        Directory.GetFiles(Path.Combine(repo.Root, ".git", "objects", "pack"), "tmp_pack_*");
}

/// <summary>Collects reports on the reporting thread (Progress&lt;T&gt; would post them later), with an optional reaction.</summary>
internal sealed class ProgressRecorder(Action<GitProgress>? onReport = null) : IProgress<GitProgress>
{
    private readonly List<GitProgress> _reports = new();

    public GitProgressLog Log { get; } = new();

    public IReadOnlyList<GitProgress> Reports
    {
        get
        {
            lock (_reports)
            {
                return _reports.ToArray();
            }
        }
    }

    public void Report(GitProgress value)
    {
        lock (_reports)
        {
            _reports.Add(value);
        }

        Log.Record(value);
        onReport?.Invoke(value);
    }

    /// <summary>Index of the first report matching <paramref name="match"/>, or -1.</summary>
    public int First(Func<GitProgress, bool> match) => Reports.ToList().FindIndex(report => match(report));

    /// <summary>Index of the last report matching <paramref name="match"/>, or -1.</summary>
    public int Last(Func<GitProgress, bool> match) => Reports.ToList().FindLastIndex(report => match(report));
}
