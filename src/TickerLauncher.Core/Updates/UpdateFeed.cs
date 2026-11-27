namespace TickerLauncher.Core.Updates;

/// <summary>
/// Where the installed app looks for Velopack releases. The default is this
/// private repository. A token is never part of the feed URL and is not logged.
/// </summary>
public static class UpdateFeed
{
    public const string DefaultRepoUrl = "https://github.com/rkhakov/ticker-launcher";

    public static readonly TimeSpan CheckInterval = TimeSpan.FromHours(4);

    public static string Resolve(string? configured, string? environmentOverride)
    {
        // Velopack applies whatever the feed serves, unsigned. An override is honoured only
        // for a local folder (CI lab feed) or https without credentials, never plain http.
        if (!string.IsNullOrWhiteSpace(environmentOverride) && IsAcceptableOverride(environmentOverride))
            return environmentOverride.Trim();

        if (string.IsNullOrWhiteSpace(configured) || !IsAcceptableFeed(configured))
            return DefaultRepoUrl;

        return configured.Trim().TrimEnd('/');
    }

    public static bool IsAcceptableFeed(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return true;
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
            return false;
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            return false;
        return string.IsNullOrEmpty(uri.UserInfo);
    }

    /// <summary>
    /// TICKERLAUNCHER_UPDATE_URL may point at a local folder or file:// path, or at an
    /// https URL that passes <see cref="IsAcceptableFeed"/>. Anything else is ignored.
    /// </summary>
    public static bool IsAcceptableOverride(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;
        var trimmed = value.Trim();

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            if (uri.IsFile)
                return uri.IsUnc || Path.IsPathFullyQualified(uri.LocalPath);
            return IsAcceptableFeed(trimmed);
        }

        return Path.IsPathFullyQualified(trimmed);
    }

    public static bool IsGitHubRepository(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return false;
        if (!string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase))
            return false;
        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2;
    }

    public static string? NormalizeToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
            return null;
        var trimmed = token.Trim();
        if (trimmed.Length is < 8 or > 400 || trimmed.Any(char.IsWhiteSpace))
            return null;
        return trimmed;
    }

    public static string NormalizeProtected(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored))
            return "";
        var trimmed = stored.Trim();
        if (trimmed.Length is < 16 or > 8000)
            return "";
        try
        {
            _ = Convert.FromBase64String(trimmed);
            return trimmed;
        }
        catch (FormatException)
        {
            return "";
        }
    }

    public static string RestartPrompt(string version) => $"Доступна версия {version} — перезапустить?";

    public static bool ShouldNotify(bool popupOpen) => !popupOpen;

    public static string Redact(string? text, string? secret)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        if (string.IsNullOrEmpty(secret))
            return text;
        return text.Replace(secret, "***", StringComparison.Ordinal);
    }
}
