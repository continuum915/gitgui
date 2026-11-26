using GitGui.Domain.Identity;

namespace GitGui.App.ViewModels;

/// <summary>
/// The "Repository identity" dialog around the panel: the mismatch callout (from saved identities, and from a connection check
/// that named another account), a read failure, and Switch identity… / Close. Choosing Switch closes it with "switch".
/// </summary>
public static class IdentityPanelDialog
{
    public const string SwitchResult = "switch";

    public static DialogViewModel Create(string? root, RepositoryIdentity? identity, string? failure, IdentityMatch match, Func<RemoteIdentity, Task<ConnectionCheck>> check, Action<Exception> report)
    {
        DialogViewModel? dialog = null;
        var checks = new IdentityChecks(check, text => Warn(dialog, text), report);
        dialog = new DialogViewModel("Repository identity")
        {
            Subtitle = root,
            Body = identity is null ? null : new IdentityPanelViewModel(identity, match, checks),
            Width = 620,
            // The panel scrolls at 470; this leaves room for the callouts under it.
            MaxHeight = 720,
        };
        Warn(dialog, match.MismatchText);
        if (failure is not null)
        {
            dialog.Callouts.Add(new Callout(CalloutKind.Danger, $"Couldn't read this repository's identity: {failure}"));
        }

        if (identity is not null)
        {
            dialog.AddButton("Switch identity…", SwitchResult);
        }

        dialog.AddButton("Close", "close", DialogButtonKind.Primary);
        return dialog;
    }

    // Once per sentence: checking twice must not stack the same warning.
    private static void Warn(DialogViewModel? dialog, string? text)
    {
        if (dialog is not null && text is not null && !dialog.Callouts.Any(callout => callout.Text == text))
        {
            dialog.Callouts.Add(new Callout(CalloutKind.Warn, text));
        }
    }
}
