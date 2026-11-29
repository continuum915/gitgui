using System.Net;
using System.Text;
using GitGui.Application.Abstractions;
using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;
using GitGui.Infrastructure.Hosting;

namespace GitGui.UnitTests;

/// <summary>The adapters behind remote repository browsing: <c>git credential</c> and GitHub's REST API.</summary>
public sealed class HostingAdapterTests
{
    private static readonly GitExecutableInfo Git = new(@"C:\Program Files\Git\cmd\git.exe", "2.47.0", GitExecutableSourceKind.SystemDiscovered);

    private static readonly HostingCredential Credential = new("github.com", "continuum915", "gho_test");

    [Fact]
    public async Task Fill_sends_the_request_on_stdin_and_reads_the_secret_from_stdout()
    {
        var runner = new CredentialRunner("protocol=https\nhost=github.com\nusername=continuum915\npassword=gho_test\n");
        var store = new GitCredentialStore(runner);

        var credential = await store.FillAsync("github.com", "continuum915", Git);

        Assert.Equal(new HostingCredential("github.com", "continuum915", "gho_test"), credential);
        Assert.Equal(["credential", "fill"], runner.Arguments);
        Assert.Equal("protocol=https\nhost=github.com\nusername=continuum915\n\n", runner.Input);
    }

    [Theory]
    [InlineData(128, "")]
    [InlineData(0, "protocol=https\nhost=github.com\nusername=continuum915\n")]
    public async Task No_secret_or_a_failed_fill_is_no_sign_in(int exitCode, string output) =>
        Assert.Null(await new GitCredentialStore(new CredentialRunner(output, exitCode)).FillAsync("github.com", "continuum915", Git));

    [Fact]
    public async Task Approve_and_reject_hand_the_whole_credential_back_and_a_line_break_is_refused()
    {
        var runner = new CredentialRunner("");
        var store = new GitCredentialStore(runner);

        await store.RejectAsync(Credential, Git);

        Assert.Equal(["credential", "reject"], runner.Arguments);
        Assert.Equal("protocol=https\nhost=github.com\nusername=continuum915\npassword=gho_test\n\n", runner.Input);
        await Assert.ThrowsAsync<ArgumentException>(() => store.FillAsync("github.com", "a\nhost=evil.example", Git));
    }

    [Fact]
    public async Task The_api_names_the_login_and_follows_the_next_links_with_the_token_only_in_the_header()
    {
        var handler = new GitHubHandler();
        handler.Answers["/user"] = Json("""{"login":"continuum915"}""");
        handler.Answers["/user/repos?affiliation=owner&sort=updated&direction=desc&per_page=100"] = Json(
            """[{"owner":{"login":"continuum915"},"name":"gitapp-public","description":"A Git client","private":false,"fork":false,"archived":false,"updated_at":"2026-11-28T10:00:00Z"}]""",
            "<https://api.github.com/user/repos?page=2&per_page=100>; rel=\"next\", <https://api.github.com/user/repos?page=2&per_page=100>; rel=\"last\"");
        handler.Answers["/user/repos?page=2&per_page=100"] = Json(
            """[{"owner":{"login":"continuum915"},"name":"ledger","description":null,"private":true,"fork":true,"archived":true,"updated_at":"2026-10-01T08:30:00Z"}]""");
        using var api = new GitHubRepositoryApi(handler);

        var listing = await api.ListOwnedAsync(Credential);

        Assert.Null(listing.Problem);
        Assert.Equal("continuum915", listing.Login);
        Assert.Equal(["continuum915/gitapp-public", "continuum915/ledger"], listing.Repositories.Select(repository => repository.FullName));
        Assert.Equal((true, true, true, null), (listing.Repositories[1].IsPrivate, listing.Repositories[1].IsFork, listing.Repositories[1].IsArchived, listing.Repositories[1].Description));
        Assert.All(handler.Requests, request =>
        {
            Assert.Equal("api.github.com", request.RequestUri!.Host);
            Assert.Equal("Bearer gho_test", request.Headers.Authorization!.ToString());
            Assert.DoesNotContain("gho_test", request.RequestUri.ToString(), StringComparison.Ordinal);
            Assert.StartsWith("GitGui/", request.Headers.UserAgent.ToString(), StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task A_next_link_to_another_host_is_not_followed()
    {
        var handler = new GitHubHandler();
        handler.Answers["/user"] = Json("""{"login":"continuum915"}""");
        handler.Answers["/user/repos?affiliation=owner&sort=updated&direction=desc&per_page=100"] = Json("[]", "<https://evil.example/user/repos?page=2>; rel=\"next\"");
        using var api = new GitHubRepositoryApi(handler);

        var listing = await api.ListOwnedAsync(Credential);

        Assert.Empty(listing.Repositories);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task Unauthorized_is_a_refused_sign_in_and_an_empty_rate_limit_says_so()
    {
        var refused = new GitHubHandler();
        refused.Answers["/user"] = new HttpResponseMessage(HttpStatusCode.Unauthorized);
        using var refusedApi = new GitHubRepositoryApi(refused);
        var limited = new GitHubHandler();
        var forbidden = new HttpResponseMessage(HttpStatusCode.Forbidden);
        forbidden.Headers.Add("X-RateLimit-Remaining", "0");
        limited.Answers["/user"] = forbidden;
        using var limitedApi = new GitHubRepositoryApi(limited);

        var listing = await refusedApi.ListOwnedAsync(Credential);
        Assert.True(listing.Refused);
        Assert.StartsWith("GitHub's API limit", (await limitedApi.ListOwnedAsync(Credential)).Problem);
    }

    [Fact]
    public async Task An_unreachable_api_is_reported_not_thrown()
    {
        using var api = new GitHubRepositoryApi(new GitHubHandler { Failure = new HttpRequestException("No such host is known.") });

        var listing = await api.ListOwnedAsync(Credential);

        Assert.Equal("Could not reach api.github.com: No such host is known.", listing.Problem);
        Assert.False(listing.Refused);
    }

    private static HttpResponseMessage Json(string body, string? link = null)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        if (link is not null)
        {
            response.Headers.Add("Link", link);
        }

        return response;
    }

    private sealed class GitHubHandler : HttpMessageHandler
    {
        public Dictionary<string, HttpResponseMessage> Answers { get; } = new(StringComparer.Ordinal);

        public List<HttpRequestMessage> Requests { get; } = [];

        public Exception? Failure { get; init; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Failure is not null
                ? Task.FromException<HttpResponseMessage>(Failure)
                : Task.FromResult(Answers.TryGetValue(request.RequestUri!.PathAndQuery, out var answer) ? answer : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    // Records what git credential was asked; answers with fixed output.
    private sealed class CredentialRunner(string output, int exitCode = 0) : IGitProcessRunner
    {
        public IReadOnlyList<string> Arguments { get; private set; } = [];

        public string Input { get; private set; } = string.Empty;

        public Task<GitBytesResult> RunBytesAsync(string executablePath, string workingDirectory, IReadOnlyList<string> arguments, byte[]? input, CancellationToken cancellationToken = default)
        {
            (Arguments, Input) = (arguments, Encoding.UTF8.GetString(input ?? []));
            return Task.FromResult(new GitBytesResult(exitCode, Encoding.UTF8.GetBytes(output), string.Empty));
        }

        public Task<GitCommandResult> RunAsync(string executablePath, string workingDirectory, IReadOnlyList<string> arguments, CancellationToken cancellationToken = default, int? maxOutputChars = null) =>
            throw new NotSupportedException();

        public Task<GitCommandResult> RunStreamingAsync(string executablePath, string workingDirectory, IReadOnlyList<string> arguments, Action<string> onErrorLine, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<GitCommandResult> RunWithEnvironmentAsync(string executablePath, string workingDirectory, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
