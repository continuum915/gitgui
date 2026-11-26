using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>Accumulates the "# branch.*" header lines of porcelain v2 status output.</summary>
internal sealed class BranchHeader
{
    private string _head = "(unknown)";
    private string? _upstream;
    private int _aheadBy;
    private int _behindBy;
    private bool _isUnborn;
    private string? _headId;

    /// <summary>Consumes the entry if it is a header line; returns false for file entries.</summary>
    public bool TryApply(string entry)
    {
        if (!entry.StartsWith("# ", StringComparison.Ordinal))
        {
            return false;
        }

        if (TryValue(entry, "# branch.oid ", out var oid))
        {
            _isUnborn = oid == "(initial)";
            _headId = _isUnborn ? null : oid;
        }
        else if (TryValue(entry, "# branch.head ", out var head))
        {
            _head = head;
        }
        else if (TryValue(entry, "# branch.upstream ", out var upstream))
        {
            _upstream = upstream;
        }
        else if (TryValue(entry, "# branch.ab ", out var counts))
        {
            ApplyAheadBehind(counts);
        }

        return true;
    }

    public GitRepositoryBranchStatus ToStatus() => new(_head, _upstream, _aheadBy, _behindBy, _isUnborn) { HeadId = _headId };

    private static bool TryValue(string entry, string prefix, out string value)
    {
        var matches = entry.StartsWith(prefix, StringComparison.Ordinal);
        value = matches ? entry[prefix.Length..] : string.Empty;
        return matches;
    }

    private void ApplyAheadBehind(string counts)
    {
        foreach (var part in counts.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part.StartsWith('+'))
            {
                _aheadBy = int.Parse(part[1..]);
            }
            else if (part.StartsWith('-'))
            {
                _behindBy = int.Parse(part[1..]);
            }
        }
    }
}
