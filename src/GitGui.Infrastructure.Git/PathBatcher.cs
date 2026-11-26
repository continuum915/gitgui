namespace GitGui.Infrastructure.Git;

/// <summary>Splits path lists so a command line stays below platform length limits.</summary>
internal static class PathBatcher
{
    private const int MaxCharactersPerBatch = 24_000;

    public static IEnumerable<IReadOnlyList<string>> Batch(IReadOnlyList<string> paths)
    {
        var batch = new List<string>();
        var length = 0;

        foreach (var path in paths)
        {
            if (batch.Count > 0 && length + path.Length + 1 > MaxCharactersPerBatch)
            {
                yield return batch;
                batch = new List<string>();
                length = 0;
            }

            batch.Add(path);
            length += path.Length + 1;
        }

        if (batch.Count > 0)
        {
            yield return batch;
        }
    }
}
