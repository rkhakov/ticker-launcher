using System.Net.Http.Headers;
using System.Text.Json;

namespace TickerLauncher.Core.Updates;

public enum FeedAccess
{
    NoToken,
    Ready,
    NoReleases,
    BadToken,
    NoAccess,
    Unreachable
}

/// <summary>
/// Asks GitHub whether a token can see this repository's releases.
/// Velopack's GithubSource uses the same Bearer token, and for a private
/// repository downloads each asset from its API url with Accept: application/octet-stream.
/// </summary>
public static class GitHubFeed
{
    public const string PrivateAssetAccept = "application/octet-stream";

    public static string Describe(FeedAccess access) => access switch
    {
        FeedAccess.NoToken => "Токен не задан. Вставьте fine-grained токен с правом Contents: Read и сохраните его.",
        FeedAccess.Ready => "Доступ к релизам есть.",
        FeedAccess.NoReleases => "Доступ есть, релизов пока нет.",
        FeedAccess.BadToken => "Токен не принят GitHub. Создайте новый и вставьте его ещё раз.",
        FeedAccess.NoAccess => "Нет доступа к репозиторию. Токену нужно Contents: Read только для rkhakov/ticker-launcher.",
        _ => "Не удалось связаться с GitHub."
    };

    public static FeedAccess Classify(int statusCode, int releaseCount) => statusCode switch
    {
        401 => FeedAccess.BadToken,
        403 or 404 => FeedAccess.NoAccess,
        >= 200 and < 300 when releaseCount == 0 => FeedAccess.NoReleases,
        >= 200 and < 300 => FeedAccess.Ready,
        _ => FeedAccess.Unreachable
    };

    public static Uri ReleasesApi(string repoUrl)
    {
        var uri = new Uri(repoUrl.Trim());
        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
            throw new ArgumentException("repo");
        return new Uri($"https://api.github.com/repos/{parts[0]}/{parts[1]}/releases?per_page=5");
    }

    public static async Task<FeedAccess> ProbeAsync(string repoUrl, string? token, HttpMessageHandler? handler = null, CancellationToken cancellationToken = default)
    {
        var normalized = UpdateFeed.NormalizeToken(token);
        if (normalized == null)
            return FeedAccess.NoToken;

        using var client = handler == null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        client.Timeout = TimeSpan.FromSeconds(20);
        using var request = new HttpRequestMessage(HttpMethod.Get, ReleasesApi(repoUrl));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", normalized);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.UserAgent.ParseAdd("TickerLauncher");
        try
        {
            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return Classify((int)response.StatusCode, 0);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return Classify((int)response.StatusCode, CountReleases(body));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return FeedAccess.Unreachable;
        }
    }

    public static int CountReleases(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return 0;
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Array ? document.RootElement.GetArrayLength() : 0;
        }
        catch (JsonException)
        {
            return 0;
        }
    }
}
