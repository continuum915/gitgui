using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// Body of the "Clone repository" dialog: URL, then the Location and Folder name of <see cref="CreateTargetForm"/>. The
/// folder name follows the URL until the user edits it (clearing it lets it follow again).
/// </summary>
public sealed partial class CloneForm : CreateTargetForm
{
    private bool _nameEdited;

    [ObservableProperty]
    private string _url = string.Empty;

    [ObservableProperty]
    private bool _isBrowsing;

    public CloneForm(string location, Func<string, string, CreateTarget> inspect, Action submit, Action<Exception> report)
        : base(location, inspect, submit, report)
    {
        UseHintCommand = new RelayCommand(() => Url = Hint?.Suggested ?? Url);
    }

    /// <summary>The Browse panel: an account's repositories to pick from instead of typing a URL. Null where it is not offered.</summary>
    public RemoteRepositoryPickerViewModel? Browser { get; init; }

    public bool CanBrowse => Browser is not null;

    /// <summary>Set when the URL is an Azure DevOps browser page: what it is and the clone URL to use. Clone stays enabled.</summary>
    public CloneUrlHint? Hint { get; private set; }

    public bool HasHint => Hint is not null;

    public string HintText => Hint is null ? string.Empty : $"{Hint.Reason}. Its clone URL is usually:";

    /// <summary>Replaces the URL with the suggested one.</summary>
    public IRelayCommand UseHintCommand { get; }

    public override bool CanSubmit => Url.Trim().Length > 0 && Target.IsUsable;

    /// <summary>Why Clone is disabled, once there is a URL to clone.</summary>
    public override string? Problem => Url.Trim().Length > 0 ? Target.Problem : null;

    public override string Command => $"git clone -- {Url.Trim()} {Target.Path}";

    /// <summary>Fills an empty URL box from the clipboard when it holds something that looks like a Git URL.</summary>
    public void OfferClipboard(string? text)
    {
        if (Url.Length == 0 && LooksLikeGitUrl(text))
        {
            Url = text!.Trim();
        }
    }

    public static bool LooksLikeGitUrl(string? text)
    {
        var value = text?.Trim() ?? string.Empty;
        if (value.Length == 0 || value.Any(char.IsWhiteSpace))
        {
            return false;
        }

        return value.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || value.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("ssh://", StringComparison.OrdinalIgnoreCase) || value.StartsWith("git://", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("git@", StringComparison.Ordinal) || value.EndsWith(".git", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>"ledger" for https://github.com/acme/ledger.git, git@host:acme/ledger.git or C:\src\ledger.</summary>
    public static string NameFromUrl(string url)
    {
        var trimmed = url.Trim().TrimEnd('/', '\\');
        var name = trimmed[(trimmed.LastIndexOfAny(['/', '\\', ':']) + 1)..];
        return name.EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    // Opening the panel is what reads the first account's repositories; the dialog alone never touches the network.
    partial void OnIsBrowsingChanged(bool value)
    {
        if (value)
        {
            Browser?.Open();
        }
    }

    protected override void OnFolderNameTyped(string value) => _nameEdited = value.Trim().Length > 0;

    partial void OnUrlChanged(string value)
    {
        if (!_nameEdited)
        {
            IsFillingName = true;
            FolderName = NameFromUrl(value);
            IsFillingName = false;
        }

        Hint = CloneUrlHints.For(value);
        OnPropertyChanged(nameof(Hint));
        OnPropertyChanged(nameof(HasHint));
        OnPropertyChanged(nameof(HintText));
        Update();
    }
}
