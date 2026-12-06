namespace GitGui.App.ViewModels;

/// <summary>One recognised prefix in History's filter box, shown as a removable chip: author, path, since or until.</summary>
public sealed record HistoryFilterChip(string Key, string Value)
{
    public string Label => $"{Key}: {Value}";

    /// <summary>The chip written back as box text (quoted when the value has a space).</summary>
    public string Token => Value.Any(char.IsWhiteSpace) ? $"{Key}:\"{Value}\"" : $"{Key}:{Value}";
}
