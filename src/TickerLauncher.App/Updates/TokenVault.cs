using System.Security.Cryptography;
using System.Text;
using TickerLauncher.Core.Settings;
using TickerLauncher.Core.Updates;

namespace TickerLauncher.App.Updates;

/// <summary>
/// Encrypts the GitHub token with Windows DPAPI for the current user.
/// The plaintext is not written to settings and is not logged.
/// </summary>
internal static class TokenVault
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("TickerLauncher.UpdateToken.v1");

    public static string Protect(string token)
    {
        var bytes = Encoding.UTF8.GetBytes(token);
        try
        {
            var blob = ProtectedData.Protect(bytes, Entropy, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(blob);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    public static string? Unprotect(string? stored)
    {
        var normalized = UpdateFeed.NormalizeProtected(stored);
        if (normalized.Length == 0)
            return null;
        try
        {
            var blob = Convert.FromBase64String(normalized);
            var bytes = ProtectedData.Unprotect(blob, Entropy, DataProtectionScope.CurrentUser);
            try
            {
                return UpdateFeed.NormalizeToken(Encoding.UTF8.GetString(bytes));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(bytes);
            }
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// Moves a leftover plaintext token into the DPAPI field. Returns true when
    /// the settings should be saved again so the plaintext leaves the file. If DPAPI
    /// fails, the plaintext still leaves and the user enters the token again.
    /// </summary>
    public static bool AbsorbLegacy(AppSettings settings, Func<string, string>? protect = null, Action<Exception>? failed = null)
    {
        var legacy = UpdateFeed.NormalizeToken(settings.UpdateToken);
        var hadPlaintext = !string.IsNullOrWhiteSpace(settings.UpdateToken);
        settings.UpdateToken = null;
        if (!hadPlaintext)
            return false;
        if (legacy != null && string.IsNullOrEmpty(settings.UpdateTokenProtected))
        {
            try
            {
                settings.UpdateTokenProtected = (protect ?? Protect)(legacy);
            }
            catch (CryptographicException ex)
            {
                // The Windows profile is not loaded or its keys are damaged.
                failed?.Invoke(ex);
            }
        }

        return true;
    }
}
