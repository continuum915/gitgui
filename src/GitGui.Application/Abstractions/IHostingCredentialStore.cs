using GitGui.Domain.Git;

namespace GitGui.Application.Abstractions;

/// <summary>
/// A sign-in the credential helper gave for an HTTPS host. The secret is only ever held in memory, sent to the service's
/// API, and handed back to the helper; it never appears in <see cref="ToString"/>, logs or saved state.
/// </summary>
public sealed record HostingCredential(string Host, string UserName, string Secret)
{
    public override string ToString() => $"{UserName}@{Host}";
}

/// <summary>
/// Git's credential helper (Git Credential Manager on Windows) through <c>git credential</c>. Filling may show the
/// helper's own sign-in window; the app never asks for or stores a password itself.
/// </summary>
public interface IHostingCredentialStore
{
    /// <summary>The helper's sign-in for <c>https://host</c> as <paramref name="userName"/>; null when it gave none (cancelled, no helper).</summary>
    Task<HostingCredential?> FillAsync(string host, string? userName, GitExecutableInfo executable, CancellationToken cancellationToken = default);

    /// <summary>Tells the helper the sign-in worked, so it keeps it.</summary>
    Task ApproveAsync(HostingCredential credential, GitExecutableInfo executable, CancellationToken cancellationToken = default);

    /// <summary>Tells the helper the service refused the sign-in, so it asks again next time.</summary>
    Task RejectAsync(HostingCredential credential, GitExecutableInfo executable, CancellationToken cancellationToken = default);
}
