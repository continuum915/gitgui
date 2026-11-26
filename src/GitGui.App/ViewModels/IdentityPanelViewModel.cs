using GitGui.Domain.Identity;

namespace GitGui.App.ViewModels;

/// <summary>One line of the Identity panel: a label, the value, and where it comes from or what it means.</summary>
public sealed record IdentityRow(string Label, string Value, string? Detail = null)
{
    public bool IsMono { get; init; }

    /// <summary>Something is missing or could not be read.</summary>
    public bool IsWarning { get; init; }

    public bool HasDetail => !string.IsNullOrEmpty(Detail);
}

/// <summary>A remote in the panel: its name, kind ("GitHub SSH"), the URL without any password, and its credential rows.</summary>
public sealed record IdentityRemoteSection(string Name, string Kind, string Url, IReadOnlyList<IdentityRow> Rows)
{
    /// <summary>"Check connection"; null for a remote with nothing to sign in to (a folder).</summary>
    public RemoteCheckViewModel? Check { get; init; }

    public bool CanCheck => Check is not null;
}

/// <summary>How the panel runs a connection check, and where a check's mismatch sentence goes (the dialog's callouts).</summary>
public sealed record IdentityChecks(Func<RemoteIdentity, Task<ConnectionCheck>> Run, Action<string> Warn, Action<Exception> Report);

/// <summary>
/// The Identity panel's body : the author
/// with where each half comes from, then each remote with how it signs in. Nothing secret is shown.
/// </summary>
public sealed class IdentityPanelViewModel
{
    public IdentityPanelViewModel(RepositoryIdentity identity, IdentityMatch match, IdentityChecks? checks = null)
    {
        Author = [AuthorRow("Name", identity.Author.Name), AuthorRow("Email", identity.Author.Email), .. SavedRow(match.Author, "commits")];
        Remotes = [.. identity.Remotes.Select(remote => Section(remote, identity.Ssh, match.For(remote)) with { Check = CheckFor(remote, match, checks) })];
    }

    public IReadOnlyList<IdentityRow> Author { get; }

    public IReadOnlyList<IdentityRemoteSection> Remotes { get; }

    public bool HasRemotes => Remotes.Count > 0;

    public static string NoRemoteText => "No remote yet. Only the author applies until one is added.";

    private static RemoteCheckViewModel? CheckFor(RemoteIdentity remote, IdentityMatch match, IdentityChecks? checks) =>
        checks is null || remote.Url.Transport is not (RemoteTransport.Ssh or RemoteTransport.Https)
            ? null
            : new RemoteCheckViewModel(
                () => checks.Run(remote),
                check =>
                {
                    if (match.CheckMismatchText(remote, check) is { } mismatch)
                    {
                        checks.Warn(mismatch);
                    }
                },
                remote.Url.Transport == RemoteTransport.Https,
                checks.Report);

    // "Saved identity: hubot (commits as it)"; nothing when the half matches no saved identity.
    private static IdentityRow[] SavedRow(SavedIdentity? saved, string verb) =>
        saved is null ? [] : [new IdentityRow("Saved identity", saved.Label, $"This {(verb == "commits" ? "author" : "remote")} {verb} as {saved.Label}.")];

    private static IdentityRow AuthorRow(string label, ConfigValue? value) => value is null
        ? new IdentityRow(label, "Not set", "Git refuses to commit until both name and email are set.") { IsWarning = true }
        : new IdentityRow(label, value.Value, IdentityText.Origin(value));

    private static IdentityRemoteSection Section(RemoteIdentity remote, SshProgram? ssh, SavedIdentity? saved) =>
        new(remote.Name, IdentityText.Kind(remote), remote.Url.Text, [.. remote.Url.Transport switch
        {
            RemoteTransport.Ssh => SshRows(remote, ssh),
            RemoteTransport.Https => HttpsRows(remote.Https),
            RemoteTransport.Local => [new IdentityRow("Credentials", "None needed", "A folder on this computer.")],
            _ => [new IdentityRow("Credentials", "Unknown", "The app cannot tell how this remote signs in.")],
        }, .. SavedRow(saved, "pushes")]);

    private static IReadOnlyList<IdentityRow> SshRows(RemoteIdentity remote, SshProgram? ssh)
    {
        var program = ssh is null ? [] : new[] { new IdentityRow("ssh", ssh.Program, IdentityText.SshSourceText(ssh.Source)) { IsMono = true } };
        if (remote.Ssh is not { } resolved)
        {
            return [new IdentityRow("Host", $"Couldn't resolve this host: {remote.SshProblem ?? "no reason given"}") { IsWarning = true }, .. program];
        }

        var alias = string.Equals(resolved.HostAlias, resolved.HostName, StringComparison.OrdinalIgnoreCase) ? null : $"through the host alias {resolved.HostAlias}";
        var keys = resolved.IdentityFiles.Count == 0 ? "ssh's default keys" : string.Join("\n", resolved.IdentityFiles);
        var offered = resolved.IdentitiesOnly ? "Only this key is offered." : "Keys loaded in an ssh agent may be offered first.";
        return
        [
            new IdentityRow("Connects to", $"{resolved.User}@{resolved.HostName}:{resolved.Port}", alias) { IsMono = true },
            new IdentityRow(resolved.IdentityFiles.Count > 1 ? "Key files" : "Key file", keys, offered) { IsMono = true },
            .. program,
        ];
    }

    private static IReadOnlyList<IdentityRow> HttpsRows(HttpsLogin? https)
    {
        if (https?.CredentialHelper is not { } helper)
        {
            return [new IdentityRow("Credential helper", "None", "Git would ask for a password, which the app cannot answer.") { IsWarning = true }];
        }

        var path = https.UseHttpPath ? "Logins are kept per repository path (credential.useHttpPath)." : null;
        var login = https.StoredUserNames.Count == 0
            ? new IdentityRow("Stored login", "None found for this URL", "The helper may still ask you to sign in.")
            : new IdentityRow("Stored login", string.Join(", ", https.StoredUserNames), StoreDetail(helper));
        return [new IdentityRow("Credential helper", helper, path) { IsMono = true }, login];
    }

    private static string? StoreDetail(string helper) =>
        helper.Contains("manager", StringComparison.OrdinalIgnoreCase) && OperatingSystem.IsWindows() ? "In Windows Credential Manager (user name only)." : null;
}
