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
        // for a folder on a local disk (CI lab feed) or https without credentials, never plain http.
        if (TryOverride(environmentOverride, out var overridden))
            return overridden;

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
    /// TICKERLAUNCHER_UPDATE_URL may point at a folder on a local disk, as a path or a file:// URL,
    /// or at an https URL that passes <see cref="IsAcceptableFeed"/>. Anything else is ignored,
    /// a network share included: what it serves would be installed unsigned as well.
    /// </summary>
    public static bool IsAcceptableOverride(string? value) => TryOverride(value, out _);

    /// <summary>The feed an acceptable override names: the https URL, or the folder path (Velopack reads a path, not a file:// URL).</summary>
    private static bool TryOverride(string? value, out string feed)
    {
        feed = "";
        if (string.IsNullOrWhiteSpace(value))
            return false;
        var trimmed = value.Trim();

        var parsed = Uri.TryCreate(trimmed, UriKind.Absolute, out var uri);
        if (parsed && !uri!.IsFile)
        {
            if (!IsAcceptableFeed(trimmed))
                return false;
            feed = trimmed;
            return true;
        }

        if (parsed && (uri!.IsUnc || !string.IsNullOrEmpty(uri.Host)))
            return false;
        var path = parsed && trimmed.StartsWith("file:", StringComparison.OrdinalIgnoreCase) ? uri!.LocalPath : trimmed;
        if (!Path.IsPathFullyQualified(path))
            return false;
        if (OperatingSystem.IsWindows() ? !IsOnLocalDrive(path) : path.StartsWith("//", StringComparison.Ordinal))
            return false;
        feed = path;
        return true;
    }

    /// <summary>
    /// Only the X:\ form on a drive of this computer. Windows has other spellings of a share
    /// (\\server, \\?\UNC, \??\UNC), and a mapped drive letter can be one too.
    /// </summary>
    private static bool IsOnLocalDrive(string path)
    {
        if (path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] is not ('\\' or '/'))
            return false;
        try
        {
            return new DriveInfo(path[..1]).DriveType is DriveType.Fixed or DriveType.Removable or DriveType.CDRom or DriveType.Ram;
        }
        catch (ArgumentException)
        {
            return false;
        }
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
