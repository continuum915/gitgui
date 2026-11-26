namespace GitGui.Domain.App;

public sealed record CommitDraft(string Summary, string Body)
{
    public static CommitDraft Empty { get; } = new(string.Empty, string.Empty);

    public bool IsEmpty => string.IsNullOrWhiteSpace(Summary) && string.IsNullOrWhiteSpace(Body);
}
