namespace GitGui.Domain.Git;

/// <summary>
/// The progress of one run so far: the phases Git has finished, in order, for the status bar's tooltip
/// ("Counting objects: done · Compressing objects: done · Receiving objects 42%"), and whether a push has sent everything.
/// Reports may arrive on any thread.
/// </summary>
public sealed class GitProgressLog
{
    /// <summary>How many finished phases the summary keeps (the most recent ones).</summary>
    public const int KeptPhases = 6;

    private const string WritingObjects = "Writing objects";

    private readonly Lock _gate = new();
    private readonly List<string> _finished = new();
    private GitProgress? _current;
    private bool _sentEverything;

    /// <summary>The latest report, or null before Git has reported anything.</summary>
    public GitProgress? Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    /// <summary>True once the client's "Writing objects" reached 100%: the server may have everything a push sends.</summary>
    public bool SentEverything
    {
        get
        {
            lock (_gate)
            {
                return _sentEverything;
            }
        }
    }

    public void Record(GitProgress progress)
    {
        ArgumentNullException.ThrowIfNull(progress);
        lock (_gate)
        {
            if (_current is { } previous && !SamePhase(previous, progress))
            {
                _finished.Add($"{previous.Phase}: done");
                if (_finished.Count > KeptPhases)
                {
                    _finished.RemoveAt(0);
                }
            }

            _current = progress;
            _sentEverything |= progress is { Remote: false, Phase: WritingObjects, Percent: 100 };
        }
    }

    /// <summary>The finished phases, then the current one: "Counting objects: done · Receiving objects 42%"; empty before any report.</summary>
    public string Summary()
    {
        lock (_gate)
        {
            if (_current is null)
            {
                return string.Empty;
            }

            var current = _current.Percent is { } percent ? $"{_current.Phase} {percent}%" : _current.Phase;
            return string.Join(" · ", _finished.Append(current));
        }
    }

    private static bool SamePhase(GitProgress left, GitProgress right) =>
        left.Remote == right.Remote && string.Equals(left.Phase, right.Phase, StringComparison.Ordinal);
}
