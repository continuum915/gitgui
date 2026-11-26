namespace GitGui.Domain.Identity;

/// <summary>What a saved identity needs before it is kept (a label and an email; each route one way in).</summary>
public static class SavedIdentityRules
{
    /// <summary>Trims every field and drops routes left completely empty (an unused row in the form).</summary>
    public static SavedIdentity Normalize(SavedIdentity identity) => new(
        identity.Label.Trim(),
        identity.AuthorName.Trim(),
        identity.AuthorEmail.Trim(),
        [.. identity.Routes
            .Select(route => new IdentityRoute(route.Service.Trim(), Blank(route.SshHostAlias), Blank(route.HttpsUserName)))
            .Where(route => route.Service.Length > 0 || route.SshHostAlias is not null || route.HttpsUserName is not null)]);

    /// <summary>Why <paramref name="identity"/> (normalized) cannot be saved next to <paramref name="others"/>, or null.</summary>
    public static string? Problem(SavedIdentity identity, IReadOnlyList<SavedIdentity> others)
    {
        if (identity.Label.Length == 0)
        {
            return "Give the identity a label.";
        }

        if (others.Any(other => other.Label.Equals(identity.Label, StringComparison.OrdinalIgnoreCase)))
        {
            return $"There is already an identity called {identity.Label}.";
        }

        if (identity.AuthorEmail.Length == 0)
        {
            return "Enter the email this identity commits with.";
        }

        return identity.AuthorEmail.Contains('@', StringComparison.Ordinal) && !identity.AuthorEmail.Any(char.IsWhiteSpace)
            ? identity.Routes.Select(RouteProblem).FirstOrDefault(problem => problem is not null)
            : $"{identity.AuthorEmail} is not an email address.";
    }

    private static string? RouteProblem(IdentityRoute route)
    {
        if (route.Service.Length == 0)
        {
            return "Name the service each connection is for (GitHub, Azure DevOps, or a host name).";
        }

        if ((route.SshHostAlias is null) == (route.HttpsUserName is null))
        {
            return $"For {route.Service}, enter either an SSH host alias or an HTTPS user name.";
        }

        return route.SshHostAlias is { } alias && (alias.Any(char.IsWhiteSpace) || alias.StartsWith('-'))
            ? $"{alias} is not a host alias."
            : null;
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
