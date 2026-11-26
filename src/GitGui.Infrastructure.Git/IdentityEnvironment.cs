namespace GitGui.Infrastructure.Git;

/// <summary>
/// The environment identity reads see: the app's own, with overrides passed to every Git and ssh process they start.
/// Tests point <c>HOME</c> and Git's global config at a temporary folder this way, never at the real ones. An empty
/// override hides an inherited variable.
/// </summary>
public sealed class IdentityEnvironment
{
    public IdentityEnvironment(IReadOnlyDictionary<string, string> overrides)
    {
        Overrides = overrides;
    }

    /// <summary>The app's environment as it is.</summary>
    public static IdentityEnvironment Inherited { get; } = new(new Dictionary<string, string>());

    public IReadOnlyDictionary<string, string> Overrides { get; }

    /// <summary>A variable's value, or null when it is unset or empty.</summary>
    public string? Get(string name)
    {
        var value = Overrides.TryGetValue(name, out var overridden) ? overridden : Environment.GetEnvironmentVariable(name);
        return string.IsNullOrEmpty(value) ? null : value;
    }
}
