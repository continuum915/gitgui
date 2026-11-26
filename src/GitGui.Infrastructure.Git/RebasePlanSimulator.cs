using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// Simulates an interactive rebase plan without moving any ref: each kept row's change is
/// replayed with <c>merge-tree --merge-base=&lt;c&gt;^</c> onto the previous step's result, chained through dangling
/// <c>commit-tree</c> commits; a folded row replaces its group's commit. Edit stops are assumed to change nothing.
/// </summary>
internal static class RebasePlanSimulator
{
    public static async Task<RebasePlanPreview> ReadAsync(RebaseGit git, RebasePlan plan)
    {
        var original = await OriginalOrderAsync(git, plan);
        var (rewritten, pushed) = await RewrittenAsync(git, plan, original);
        var preview = await SimulateAsync(git, plan);
        return preview with { Rewritten = rewritten, Pushed = pushed };
    }

    /// <summary>The commits after the start, oldest first, as the branch has them now.</summary>
    public static async Task<IReadOnlyList<string>> OriginalOrderAsync(RebaseGit git, RebasePlan plan)
    {
        var result = await git.RunAsync(["rev-list", "--reverse", "--first-parent", $"{plan.StartId}..{plan.HeadId}", "--"]);
        result.EnsureSuccess("Git could not list the commits to edit.");
        return result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    /// <summary>How many commits get new ids, and how many of those are already on the upstream.</summary>
    public static async Task<(int Rewritten, int Pushed)> RewrittenAsync(RebaseGit git, RebasePlan plan, IReadOnlyList<string> original)
    {
        var first = RebaseRangeRules.FirstChanged(plan, original);
        if (first < 0)
        {
            return (0, 0);
        }

        var rewritten = original.Count - first;
        if (rewritten <= 0 || await git.UpstreamAsync(string.Empty) is not { } upstream)
        {
            return (Math.Max(rewritten, 0), 0);
        }

        var parent = first == 0 ? plan.StartId : original[first - 1];
        var notPushed = await git.CountAsync(plan.HeadId, "^" + parent, "^" + upstream);
        return (rewritten, rewritten - notPushed);
    }

    private static async Task<RebasePlanPreview> SimulateAsync(RebaseGit git, RebasePlan plan)
    {
        if (!GitRebaseSupport.CanPreviewConflicts(git.Executable.Version))
        {
            return new RebasePlanPreview(null, $"No conflict preview with Git {git.Executable.Version} (needs 2.40)");
        }

        if (plan.Steps.Count(step => step.IsKept) > GitRebaseSupport.ConflictPreviewLimit)
        {
            return new RebasePlanPreview(null, $"No conflict preview for more than {GitRebaseSupport.ConflictPreviewLimit} commits");
        }

        var groupBase = plan.StartId;
        var current = plan.StartId;
        for (var index = 0; index < plan.Steps.Count; index++)
        {
            var step = plan.Steps[index];
            if (!step.IsKept)
            {
                continue;
            }

            if (!step.Folds)
            {
                groupBase = current;
            }

            var tree = await git.RunAsync(
                ["merge-tree", "--write-tree", "--name-only", "--no-messages", "-z", $"--merge-base={step.CommitId}^", current, step.CommitId]);
            if (tree.ExitCode == 1)
            {
                var stop = new RebaseStop(index + 1, new RebaseCommit(step.CommitId, await SubjectAsync(git, step.CommitId)), MergeText.ConflictPaths(tree.StandardOutput));
                return new RebasePlanPreview(stop, null);
            }

            var next = tree.ExitCode == 0 ? await RebasePreviewReader.CommitTreeAsync(git, tree.StandardOutput.Split('\0')[0].Trim(), groupBase) : null;
            if (next is null)
            {
                return new RebasePlanPreview(null, "No conflict preview: Git could not simulate the plan");
            }

            current = next;
        }

        return new RebasePlanPreview(null, null);
    }

    private static async Task<string> SubjectAsync(RebaseGit git, string id)
    {
        var shown = await git.RunAsync(["log", "-1", "--no-color", "--format=%s", id, "--"]);
        return shown.ExitCode == 0 ? shown.StandardOutput.Trim() : string.Empty;
    }
}
