using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using GitGui.Application.Changes;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>One "what to ignore" choice: its label and the lines it writes (none for Custom, which takes the typed lines).</summary>
public sealed partial class IgnorePatternChoice(string label, IReadOnlyList<string> lines, bool isCustom = false) : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    public string Label { get; } = label;

    public IReadOnlyList<string> Lines { get; } = lines;

    public bool IsCustom { get; } = isCustom;
}

/// <summary>One "where" choice: the file's plain-words label and where it is on disk (empty when Git could not say).</summary>
public sealed partial class IgnoreDestinationChoice(IgnoreDestination destination, string label, string? path) : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    public IgnoreDestination Destination { get; } = destination;

    public string Label { get; } = label;

    public string Path { get; } = path ?? string.Empty;

    public bool HasPath => Path.Length > 0;
}

/// <summary>
/// Body of the "Ignore files" dialog: what to ignore (the files themselves, their folder, their extension, or typed
/// patterns), where to write it, and the exact lines that will be added.
/// </summary>
public sealed partial class IgnoreForm : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Lines), nameof(HasLines))]
    private string _customText;

    /// <param name="paths">The selected untracked files.</param>
    /// <param name="folder">The folder row selected alone, if that is what was chosen: "Its folder" is then the default.</param>
    /// <param name="locations">Each destination's file on disk, or null when Git could not say.</param>
    public IgnoreForm(IReadOnlyList<string> paths, string? folder, IgnoreDestination destination, IReadOnlyDictionary<IgnoreDestination, string?> locations)
    {
        Paths = paths;
        Patterns = Choices(paths, folder);
        Patterns[folder is null ? 0 : 1].IsSelected = true; // a folder row's choice comes second
        _customText = string.Join(Environment.NewLine, Patterns[0].Lines);
        Destinations =
        [
            new(IgnoreDestination.Repository, ".gitignore (shared with everyone who uses this repository)", locations.GetValueOrDefault(IgnoreDestination.Repository)),
            new(IgnoreDestination.Clone, "Only this clone (not shared)", locations.GetValueOrDefault(IgnoreDestination.Clone)),
            new(IgnoreDestination.Global, "All my repositories", locations.GetValueOrDefault(IgnoreDestination.Global))
        ];
        Destinations.Single(choice => choice.Destination == destination).IsSelected = true;
        foreach (var choice in Patterns)
        {
            choice.PropertyChanged += (_, _) => OnChosen(choice, choice.IsSelected, Patterns);
        }

        foreach (var choice in Destinations)
        {
            choice.PropertyChanged += (_, _) => OnChosen(choice, choice.IsSelected, Destinations);
        }
    }

    public IReadOnlyList<string> Paths { get; }

    public IReadOnlyList<IgnorePatternChoice> Patterns { get; }

    public IReadOnlyList<IgnoreDestinationChoice> Destinations { get; }

    public bool IsCustom => Patterns.Any(choice => choice is { IsSelected: true, IsCustom: true });

    /// <summary>The lines that will be written: the chosen pattern's, or the typed ones (blank lines dropped).</summary>
    public IReadOnlyList<string> Lines => IsCustom
        ? [.. CustomText.Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Trim().Length > 0)]
        : Patterns.FirstOrDefault(choice => choice.IsSelected)?.Lines ?? [];

    public bool HasLines => Lines.Count > 0;

    public IgnoreDestination Destination => Destinations.FirstOrDefault(choice => choice.IsSelected)?.Destination ?? IgnoreDestination.Repository;

    /// <summary>Shown while .gitignore is chosen: writing it changes a file that is itself listed in Changes.</summary>
    public bool ShowsShareNote => Destination == IgnoreDestination.Repository;

    public string ShareNote => ".gitignore will show up in Changes; commit it to share the rule.";

    /// <summary>The dialog's title: "Ignore a.log" or "Ignore 3 files".</summary>
    public string Title => Paths.Count == 1 ? $"Ignore {Paths[0][(Paths[0].LastIndexOf('/') + 1)..]}" : string.Create(CultureInfo.InvariantCulture, $"Ignore {Paths.Count} files");

    /// <summary>The request the confirmed dialog sends, bound to the snapshot it was opened for.</summary>
    public IgnoreRequest Request(Guid sessionId, int revision) => new(sessionId, revision, Paths, Lines, Destination);

    // One choice per group, like the radio buttons that show them (choosing in code unchooses the rest too).
    private void OnChosen<T>(T chosen, bool isSelected, IReadOnlyList<T> group) where T : ObservableObject
    {
        if (isSelected)
        {
            foreach (var other in group.Where(other => !ReferenceEquals(other, chosen)))
            {
                switch (other)
                {
                    case IgnorePatternChoice pattern: pattern.IsSelected = false; break;
                    case IgnoreDestinationChoice destination: destination.IsSelected = false; break;
                }
            }
        }

        OnPropertyChanged(string.Empty);
    }

    // The files themselves; their shared folder (not the root); their shared extension; typed patterns.
    private static List<IgnorePatternChoice> Choices(IReadOnlyList<string> paths, string? folder)
    {
        var choices = new List<IgnorePatternChoice>
        {
            new(paths.Count == 1 ? "This file" : $"These {paths.Count} files", [.. paths.Select(IgnorePattern.ForFile)])
        };
        var shared = folder ?? (paths.Select(IgnorePattern.FolderOf).Distinct().ToArray() is [{ } only] ? only : null);
        if (shared is not null)
        {
            choices.Add(new($"The folder {shared}/", [IgnorePattern.ForFolder(shared)]));
        }

        if (paths.Select(IgnorePattern.ForExtension).Distinct().ToArray() is [{ } extension])
        {
            choices.Add(new($"Every {extension[1..]} file", [extension]));
        }

        choices.Add(new("Custom", [], isCustom: true));
        return choices;
    }
}
