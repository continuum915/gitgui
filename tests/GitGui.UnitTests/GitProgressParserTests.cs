using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;

namespace GitGui.UnitTests;

/// <summary>Git's progress lines as recorded by the probe (Git 2.56, local bare remotes; spec Comments).</summary>
public sealed class GitProgressParserTests
{
    private const string Pad = "        "; // server lines end with 8 spaces

    private const string Fetch =
        "remote: Enumerating objects: 607, done." + Pad + "\n" +
        "remote: Counting objects:   0% (1/607)" + Pad + "\rremote: Counting objects:  50% (304/607)" + Pad + "\rremote: Counting objects: 100% (607/607)" + Pad + "\rremote: Counting objects: 100% (607/607), done." + Pad + "\n" +
        "remote: Compressing objects:   0% (0/5)" + Pad + "\rremote: Compressing objects:  40% (2/5)" + Pad + "\rremote: Compressing objects: 100% (5/5), done." + Pad + "\n" +
        "remote: Total 606 (delta 2), reused 606 (delta 2), pack-reused 0 (from 0)" + Pad + "\n" +
        "Receiving objects:   0% (1/606)\rReceiving objects:  15% (91/606), 7.31 MiB | 14.47 MiB/s\rReceiving objects:  42% (254/606), 7.31 MiB | 14.47 MiB/s\rReceiving objects: 100% (606/606), 47.80 MiB | 14.47 MiB/s, done.\n" +
        "Resolving deltas:   0% (0/3)\rResolving deltas:  66% (2/3)\rResolving deltas: 100% (3/3), done.\n" +
        "From ../remote\n" +
        "   b57d43b..d528a0d  main       -> origin/main\n";

    private const string Push =
        "Enumerating objects: 1\rEnumerating objects: 910, done.\n" +
        "Counting objects:   1% (10/910)\rCounting objects: 100% (910/910), done.\n" +
        "Delta compression using up to 32 threads\n" +
        "Compressing objects:  50% (3/6)\rCompressing objects: 100% (6/6), done.\n" +
        "Writing objects:  33% (300/909), 8.60 MiB | 35.50 MiB/s\rWriting objects: 100% (909/909), 22.94 MiB | 30.54 MiB/s, done.\n" +
        "Total 909 (delta 3), reused 0 (delta 0), pack-reused 0 (from 0)\n" +
        "remote: Resolving deltas:   0% (0/3)" + Pad + "\rremote: Resolving deltas:  66% (2/3)" + Pad + "\rremote: Resolving deltas: 100% (3/3), completed with 1 local object." + Pad + "\n" +
        "To ../remote.git\n" +
        "   db7dd71..db6ae1d  main -> main\n";

    private const string BigBlobPush =
        "Enumerating objects: 4, done.\n" +
        "Counting objects: 100% (4/4), done.\n" +
        "Writing objects:  25% (1/4)\rWriting objects:  50% (2/4), 286.10 MiB | 31.20 MiB/s\rWriting objects: 100% (4/4), 286.10 MiB | 31.20 MiB/s, done.\n";

    private const string Merge =
        "Updating files:  18% (1081/6004)\rUpdating files:  36% (2162/6004)\rUpdating files: 100% (6004/6004), done.\n";

    private const string RejectedPush =
        "To ../remote.git\n" +
        " ! [rejected]        main -> main (non-fast-forward)\n" +
        "error: failed to push some refs to '../remote.git'\n" +
        "hint: Updates were rejected because the tip of your current branch is behind\n" +
        "hint: its remote counterpart. If you want to integrate the remote changes,\n" +
        "hint: use 'git pull' before pushing again.\n";

    private const string FetchAllPrune =
        "Fetching origin\n" +
        "From ../remote\n" +
        " - [deleted]         (none)     -> origin/gone\n" +
        "Fetching second\n";

    private static List<GitProgress> Reports(string stderr, string? remote = "origin") =>
        stderr.Split('\r', '\n').Select(line => GitProgressParser.Parse(line, remote)).OfType<GitProgress>().ToList();

    [Fact]
    public void A_fetch_reports_server_and_client_phases_in_order()
    {
        var texts = Reports(Fetch).Select(report => report.ToString()).ToList();

        Assert.Equal(
        [
            "origin: Enumerating objects",
            "origin: Counting objects 0% (1/607)",
            "origin: Counting objects 50% (304/607)",
            "origin: Counting objects 100% (607/607)",
            "origin: Counting objects 100% (607/607)",
            "origin: Compressing objects 0% (0/5)",
            "origin: Compressing objects 40% (2/5)",
            "origin: Compressing objects 100% (5/5)",
            "Receiving objects 0% (1/606)",
            "Receiving objects 15% (91/606) · 7.3 MiB at 14.5 MiB/s",
            "Receiving objects 42% (254/606) · 7.3 MiB at 14.5 MiB/s",
            "Receiving objects 100% (606/606) · 47.8 MiB at 14.5 MiB/s",
            "Resolving deltas 0% (0/3)",
            "Resolving deltas 66% (2/3)",
            "Resolving deltas 100% (3/3)",
        ], texts);
    }

    [Fact]
    public void A_receiving_line_keeps_every_field()
    {
        var report = GitProgressParser.Parse("Receiving objects:  42% (254/606), 7.31 MiB | 14.47 MiB/s");

        Assert.Equal(
            new GitProgress("Receiving objects", 42) { Done = 254, Total = 606, Transferred = "7.31 MiB", Rate = "14.47 MiB/s" },
            report);
    }

    [Fact]
    public void A_server_line_loses_its_prefix_and_padding_and_is_flagged_remote()
    {
        var report = GitProgressParser.Parse("remote: Compressing objects:  40% (2/5)" + Pad, "origin");

        Assert.Equal(new GitProgress("Compressing objects", 40) { Done = 2, Total = 5, Remote = true, RemoteName = "origin" }, report);
        Assert.Equal("origin: Compressing objects 40% (2/5)", report!.ToString());
        Assert.Equal("remote: Compressing objects 40% (2/5)", GitProgressParser.Parse("remote: Compressing objects:  40% (2/5)")!.ToString());
    }

    [Fact]
    public void A_push_reports_writing_with_size_and_rate_then_the_servers_deltas()
    {
        var reports = Reports(Push);

        Assert.Contains("Writing objects 33% (300/909) · 8.6 MiB at 35.5 MiB/s", reports.Select(report => report.ToString()));
        Assert.Equal("origin: Resolving deltas 100% (3/3)", reports[^1].ToString());
        Assert.True(reports[^1].Remote);
        Assert.Equal("Enumerating objects", reports[0].Phase);
        Assert.DoesNotContain(reports, report => report.Phase.StartsWith("Delta", StringComparison.Ordinal) || report.Phase.StartsWith("Total", StringComparison.Ordinal));
    }

    [Fact]
    public void A_single_large_object_shows_its_count_with_the_bytes_that_keep_moving()
    {
        var texts = Reports(BigBlobPush).Select(report => report.ToString()).ToList();

        Assert.Contains("Writing objects 25% (1/4)", texts);
        Assert.Contains("Writing objects 50% (2/4) · 286.1 MiB at 31.2 MiB/s", texts);
    }

    [Fact]
    public void Updating_files_becomes_updating_your_files_and_changes_files()
    {
        var reports = Reports(Merge);

        Assert.Equal(3, reports.Count);
        Assert.All(reports, report => Assert.True(report.ChangesFiles));
        Assert.Equal("Updating your files 18% (1081/6004)", reports[0].ToString());
        Assert.False(GitProgressParser.Parse("Receiving objects:  42% (254/606)")!.ChangesFiles);
    }

    [Fact]
    public void Refusals_and_fetch_all_headers_are_not_progress()
    {
        Assert.Empty(Reports(RejectedPush));
        Assert.Empty(Reports(FetchAllPrune));
    }

    [Theory]
    [InlineData("remote: Analyzing objects... (3/3) (5 ms)", "origin: Analyzing objects…")]
    [InlineData("remote: Analyzing objects… (1/3)", "origin: Analyzing objects…")]
    [InlineData("remote: Storing packfile... done (48 ms)", "origin: Storing packfile…")]
    public void A_server_status_line_without_a_percent_is_phase_only(string line, string text)
    {
        var report = GitProgressParser.Parse(line, "origin");

        Assert.NotNull(report);
        Assert.Null(report.Percent);
        Assert.True(report.Remote);
        Assert.Equal(text, report.ToString());
    }

    [Theory]
    [InlineData("remote: ")]
    [InlineData("remote: Create a pull request for 'feature' on GitHub by visiting:")]
    [InlineData("remote:      https://github.com/acme/ledger/pull/new/feature")]
    [InlineData("remote: To create a merge request for feature, visit:")]
    [InlineData("remote: hint: The '.git/hooks/post-receive' hook was ignored because it's not set as executable.")]
    [InlineData("remote: We noticed you're using an older version of Git. For the best experience, upgrade to a newer version.")]
    [InlineData("remote: Total 606 (delta 2), reused 606 (delta 2), pack-reused 0 (from 0)")]
    [InlineData("Analyzing objects... (3/3)")] // only the server's own lines are read this way
    [InlineData("Fetching origin")]
    [InlineData("   db7dd71..db6ae1d  main -> main")]
    [InlineData("error: cannot lock ref 'refs/remotes/origin/main': Unable to create 'C:/r/.git/refs/remotes/origin/main.lock': File exists.")]
    public void Hints_urls_banners_and_ref_lines_are_not_progress(string line) =>
        Assert.Null(GitProgressParser.Parse(line, "origin"));

    [Fact]
    public void Clone_still_shows_todays_text_for_a_bare_phase_and_percent() =>
        Assert.Equal("Receiving objects 42%", new GitProgress("Receiving objects", 42).ToString());

    [Theory]
    [InlineData("512 bytes", "1.00 KiB/s", " · 512 bytes at 1.0 KiB/s")]
    [InlineData("1.50 GiB", null, " · 1.5 GiB")]
    [InlineData(null, null, "")]
    public void Size_and_rate_are_shortened_to_one_decimal(string? size, string? rate, string suffix) =>
        Assert.Equal("Receiving objects 1%" + suffix, new GitProgress("Receiving objects", 1) { Transferred = size, Rate = rate }.ToString());
}
