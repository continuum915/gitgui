using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;

namespace GitGui.UnitTests;

/// <summary>Readable Details (<see cref="ProgressFreeText"/>) and the finished-phase log (<see cref="GitProgressLog"/>).</summary>
public sealed class ProgressTextTests
{
    private const string Pad = "        ";

    [Fact]
    public void Fetch_details_keep_each_phases_final_line_and_the_ref_lines()
    {
        var stderr =
            "remote: Enumerating objects: 607, done." + Pad + "\n" +
            "remote: Counting objects:   0% (1/607)" + Pad + "\rremote: Counting objects: 100% (607/607), done." + Pad + "\n" +
            "remote: Total 606 (delta 2), reused 606 (delta 2), pack-reused 0 (from 0)" + Pad + "\n" +
            "Receiving objects:  15% (91/606), 7.31 MiB | 14.47 MiB/s\rReceiving objects: 100% (606/606), 47.80 MiB | 14.47 MiB/s, done.\n" +
            "Resolving deltas:   0% (0/3)\rResolving deltas: 100% (3/3), done.\n" +
            "From ../remote\n" +
            "   b57d43b..d528a0d  main       -> origin/main\n";

        Assert.Equal(
            "remote: Enumerating objects: 607, done.\n" +
            "remote: Counting objects: 100% (607/607), done.\n" +
            "remote: Total 606 (delta 2), reused 606 (delta 2), pack-reused 0 (from 0)" + Pad + "\n" +
            "Receiving objects: 100% (606/606), 47.80 MiB | 14.47 MiB/s, done.\n" +
            "Resolving deltas: 100% (3/3), done.\n" +
            "From ../remote\n" +
            "   b57d43b..d528a0d  main       -> origin/main\n",
            ProgressFreeText.Strip(stderr));
    }

    [Fact]
    public void Push_details_keep_the_final_writing_line_and_the_servers_deltas()
    {
        var stderr =
            "Enumerating objects: 1\rEnumerating objects: 910, done.\n" +
            "Delta compression using up to 32 threads\n" +
            "Writing objects:  25% (1/4)\rWriting objects:  50% (2/4)\rWriting objects: 100% (909/909), 22.94 MiB | 30.54 MiB/s, done.\n" +
            "remote: Resolving deltas:  66% (2/3)" + Pad + "\rremote: Resolving deltas: 100% (3/3), completed with 1 local object." + Pad + "\n" +
            "To ../remote.git\n" +
            "   db7dd71..db6ae1d  main -> main\n";

        Assert.Equal(
            "Enumerating objects: 910, done.\n" +
            "Delta compression using up to 32 threads\n" +
            "Writing objects: 100% (909/909), 22.94 MiB | 30.54 MiB/s, done.\n" +
            "remote: Resolving deltas: 100% (3/3), completed with 1 local object.\n" +
            "To ../remote.git\n" +
            "   db7dd71..db6ae1d  main -> main\n",
            ProgressFreeText.Strip(stderr));
    }

    [Fact]
    public void A_stopped_phase_keeps_the_last_line_git_drew()
    {
        // Git writes the error straight after the last redraw, on the same line.
        var stderr = "Updating files:  18% (1081/6004)\rUpdating files:  36% (2162/6004)\r" +
            "error: Unable to create 'C:/r/.git/index.lock': File exists.\r\n";

        Assert.Equal(
            "Updating files:  36% (2162/6004)\n" +
            "error: Unable to create 'C:/r/.git/index.lock': File exists.\n",
            ProgressFreeText.Strip(stderr));
    }

    [Fact]
    public void Separate_lines_of_the_same_phase_collapse_to_the_last()
    {
        Assert.Equal(
            "Receiving objects: 100% (4/4), done.\n",
            ProgressFreeText.Strip("Receiving objects:  25% (1/4)\nReceiving objects:  50% (2/4)\nReceiving objects: 100% (4/4), done.\n"));
    }

    [Theory]
    [InlineData(
        "To ../remote.git\n ! [rejected]        main -> main (non-fast-forward)\nerror: failed to push some refs to '../remote.git'\nhint: Updates were rejected because the tip of your current branch is behind\n")]
    [InlineData("Fetching origin\nFrom ../remote\n - [deleted]         (none)     -> origin/gone\nFetching second\n")]
    [InlineData("error: cannot lock ref 'refs/remotes/origin/main': Unable to create 'C:/r/.git/refs/remotes/origin/main.lock': File exists.\n ! b57d43b..d528a0d  main -> origin/main  (unable to update local ref)\n")]
    [InlineData("")]
    public void Text_without_progress_is_unchanged(string stderr) =>
        Assert.Equal(stderr, ProgressFreeText.Strip(stderr));

    [Fact]
    public void The_log_lists_finished_phases_then_the_current_one()
    {
        var log = new GitProgressLog();
        Assert.Equal(string.Empty, log.Summary());

        log.Record(new GitProgress("Counting objects", 50) { Remote = true });
        log.Record(new GitProgress("Counting objects", 100) { Remote = true });
        log.Record(new GitProgress("Compressing objects", 100) { Remote = true });
        log.Record(new GitProgress("Receiving objects", 42) { Done = 254, Total = 606 });

        Assert.Equal("Counting objects: done · Compressing objects: done · Receiving objects 42%", log.Summary());
        Assert.Equal(new GitProgress("Receiving objects", 42) { Done = 254, Total = 606 }, log.Current);
    }

    [Fact]
    public void The_log_keeps_only_the_most_recent_finished_phases()
    {
        var log = new GitProgressLog();
        for (var i = 0; i <= GitProgressLog.KeptPhases + 1; i++)
        {
            log.Record(new GitProgress($"Phase {i}", null));
        }

        var parts = log.Summary().Split(" · ");
        Assert.Equal(GitProgressLog.KeptPhases + 1, parts.Length);
        Assert.Equal("Phase 1: done", parts[0]);
        Assert.Equal($"Phase {GitProgressLog.KeptPhases + 1}", parts[^1]);
    }

    [Fact]
    public void The_log_knows_when_writing_objects_reached_100_percent()
    {
        var log = new GitProgressLog();
        log.Record(new GitProgress("Writing objects", 25) { Done = 1, Total = 4 });
        Assert.False(log.SentEverything);

        log.Record(new GitProgress("Writing objects", 100) { Done = 4, Total = 4 });
        log.Record(new GitProgress("Resolving deltas", 66) { Remote = true });

        Assert.True(log.SentEverything);
    }

    [Fact]
    public void A_servers_writing_phase_is_not_the_push_sending_everything()
    {
        var log = new GitProgressLog();
        log.Record(new GitProgress("Writing objects", 100) { Remote = true });

        Assert.False(log.SentEverything);
    }
}
