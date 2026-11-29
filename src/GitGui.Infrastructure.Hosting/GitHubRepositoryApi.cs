using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using GitGui.Application.Abstractions;
using GitGui.Domain.Hosting;

namespace GitGui.Infrastructure.Hosting;

/// <summary>
/// GitHub's REST API: <c>GET /user</c> (whose sign-in this is), then <c>GET /user/repos?affiliation=owner</c>, page by page.
/// The token goes only to api.github.com, in the Authorization header; it is never logged or put in a message.
/// </summary>
public sealed class GitHubRepositoryApi : IHostedRepositoryApi, IDisposable
{
    public static readonly Uri BaseAddress = new("https://api.github.com/");

    // 20 pages of 100: far more than one account owns in practice, and a bound on a runaway Link chain.
    private const int MaxPages = 20;

    private readonly HttpClient _http;

    /// <param name="handler">Tests answer requests here; null uses the system's network stack.</param>
    public GitHubRepositoryApi(HttpMessageHandler? handler = null)
    {
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.BaseAddress = BaseAddress;
        _http.Timeout = TimeSpan.FromSeconds(30);
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("GitGui", "1.0"));
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        _http.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
    }

    public async Task<HostedRepositoryListing> ListOwnedAsync(HostingCredential credential, CancellationToken cancellationToken = default)
    {
        try
        {
            using var user = await GetAsync("user", credential, cancellationToken);
            if (Failure(user) is { } refused)
            {
                return refused;
            }

            string? login;
            using (var profile = JsonDocument.Parse(await user.Content.ReadAsStringAsync(cancellationToken)))
            {
                login = profile.RootElement.GetProperty("login").GetString();
            }

            var repositories = new List<HostedRepository>();
            var next = "user/repos?affiliation=owner&sort=updated&direction=desc&per_page=100";
            for (var page = 0; next is not null && page < MaxPages; page++)
            {
                using var response = await GetAsync(next, credential, cancellationToken);
                if (Failure(response) is { } failed)
                {
                    return failed;
                }

                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
                repositories.AddRange(json.RootElement.EnumerateArray().Select(Repository));
                next = NextPage(response);
            }

            return new HostedRepositoryListing(login, repositories);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return HostedRepositoryListing.Failed("GitHub did not answer in time.");
        }
        catch (HttpRequestException exception)
        {
            return HostedRepositoryListing.Failed($"Could not reach {BaseAddress.Host}: {exception.Message}");
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return HostedRepositoryListing.Failed("GitHub answered with something the app could not read.");
        }
    }

    public void Dispose() => _http.Dispose();

    /// <summary>The <c>rel="next"</c> address of a <c>Link</c> header, relative to the API; null on the last page.</summary>
    public static string? NextPage(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Link", out var values))
        {
            return null;
        }

        foreach (var part in string.Join(",", values).Split(','))
        {
            var pieces = part.Split(';', StringSplitOptions.TrimEntries);
            if (pieces.Length > 1 && pieces.Skip(1).Any(piece => piece == "rel=\"next\"") && pieces[0].StartsWith('<') && pieces[0].EndsWith('>')
                && Uri.TryCreate(pieces[0][1..^1], UriKind.Absolute, out var uri) && uri.Host == BaseAddress.Host)
            {
                return uri.PathAndQuery.TrimStart('/');
            }
        }

        return null;
    }

    private Task<HttpResponseMessage> GetAsync(string path, HostingCredential credential, CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential.Secret);
        return _http.SendAsync(request, cancellationToken);
    }

    // 401 is a refused sign-in; 403 with no requests left is the rate limit; anything else is reported by its status.
    private static HostedRepositoryListing? Failure(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode)
        {
            return null;
        }

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            return HostedRepositoryListing.Failed("GitHub refused the sign-in.", refused: true);
        }

        return response.StatusCode == HttpStatusCode.Forbidden && response.Headers.TryGetValues("X-RateLimit-Remaining", out var remaining) && remaining.FirstOrDefault() == "0"
            ? HostedRepositoryListing.Failed("GitHub's API limit for this account is used up for now. Try again in a while.")
            : HostedRepositoryListing.Failed(string.Create(CultureInfo.InvariantCulture, $"GitHub answered {(int)response.StatusCode} {response.ReasonPhrase}."));
    }

    private static HostedRepository Repository(JsonElement item) =>
        new(item.GetProperty("owner").GetProperty("login").GetString()!, item.GetProperty("name").GetString()!)
        {
            Description = item.TryGetProperty("description", out var description) && description.ValueKind == JsonValueKind.String ? description.GetString() : null,
            IsPrivate = item.GetProperty("private").GetBoolean(),
            IsFork = item.GetProperty("fork").GetBoolean(),
            IsArchived = item.TryGetProperty("archived", out var archived) && archived.GetBoolean(),
            UpdatedAt = item.GetProperty("updated_at").GetDateTimeOffset(),
        };
}
