using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;

namespace GitGui.UnitTests;

/// <summary><see cref="RemoteFailure"/> on recorded Git output (spec Comments), lock files and readable Details.</summary>
public sealed class RemoteFailureTests
{
    private const string Pad = "        ";

    private static GitCommandResult Failed(string stderr) => new(1, "", stderr);

    [Fact]
    public void A_stale_ref_lock_names_the_file_from_its_git_folder_and_exposes_the_full_path()
    {
        var stderr =
            "error: cannot lock ref 'refs/remotes/origin/main': Unable to create 'C:/work/ledger/.git/refs/remotes/origin/main.lock': File exists.\n\n" +
            "Another git process seems to be running in this repository, e.g.\nan editor opened by 'git commit'. Please make sure all processes\n" +
            "are terminated then try again. If it still fails, a git process\nmay have crashed in this repository earlier:\nremove the file manually to continue.\n" +
            "From C:/work/origin\n ! b57d43b..d528a0d  main       -> origin/main  (unable to update local ref)\n";

        var failure = RemoteFailure.For("Fetch", Failed(stderr));

        Assert.Equal(
            "Fetch failed: Git found a lock file (.git/refs/remotes/origin/main.lock). Another Git program may be running, or it was left behind.",
            failure.Message);
        Assert.Equal("C:/work/ledger/.git/refs/remotes/origin/main.lock", failure.LockPath);
        Assert.False(failure.IsRefusal);
        Assert.Contains("unable to update local ref", failure.Details);
    }

    [Fact]
    public void A_stale_index_lock_during_the_fast_forward_is_a_pull_lock_failure()
    {
        var failure = RemoteFailure.For("Pull", Failed(
            "fatal: Unable to create 'C:/work/ledger/.git/index.lock': File exists.\n\nAnother git process seems to be running in this repository, or the lock file may be stale\n"));

        Assert.StartsWith("Pull failed: Git found a lock file (.git/index.lock).", failure.Message);
        Assert.Equal("C:/work/ledger/.git/index.lock", failure.LockPath);
    }

    [Fact]
    public void A_lock_outside_a_git_folder_is_named_in_full()
    {
        var failure = RemoteFailure.For("Fetch", Failed("fatal: Unable to create 'D:/repos/ledger.git/packed-refs.lock': File exists.\n"));

        Assert.Contains("(D:/repos/ledger.git/packed-refs.lock)", failure.Message);
        Assert.Equal("D:/repos/ledger.git/packed-refs.lock", failure.LockPath);
    }

    [Fact]
    public void Other_failures_carry_no_lock_path_and_refused_pushes_keep_their_advice()
    {
        var stderr =
            "Enumerating objects: 3, done.\nTo ../remote.git\n ! [rejected]        main -> main (fetch first)\n" +
            "error: failed to push some refs to '../remote.git'\nhint: Updates were rejected because the remote contains work that you do not\n";

        var failure = RemoteFailure.For("Push", Failed(stderr));

        Assert.Null(failure.LockPath);
        Assert.True(failure.IsRefusal);
        Assert.Equal(
            "Push was refused: the remote has commits you do not have. Nothing was changed. Pull, then push again, or force push to replace them.",
            failure.Message);
    }

    [Fact]
    public void Details_keep_each_phase_final_line_instead_of_every_redraw()
    {
        var stderr =
            "remote: Counting objects:   0% (1/607)" + Pad + "\rremote: Counting objects: 100% (607/607), done." + Pad + "\n" +
            "Receiving objects:  15% (91/606), 7.31 MiB | 14.47 MiB/s\rReceiving objects:  42% (254/606), 20.10 MiB | 14.47 MiB/s\r" +
            "error: RPC failed; curl 56 Recv failure: Connection was reset\nfatal: early EOF\n";

        var failure = RemoteFailure.For("Fetch", Failed(stderr));

        Assert.Equal("Fetch failed.", failure.Message);
        Assert.DoesNotContain("15% (91/606)", failure.Details);
        Assert.Contains("Receiving objects:  42% (254/606), 20.10 MiB | 14.47 MiB/s", failure.Details);
        Assert.Contains("remote: Counting objects: 100% (607/607), done.", failure.Details);
        Assert.Contains("fatal: early EOF", failure.Details);
    }
}
