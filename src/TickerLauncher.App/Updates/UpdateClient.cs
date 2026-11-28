using Velopack;

namespace TickerLauncher.App.Updates;

/// <summary>What <see cref="AppUpdate"/> needs from Velopack for one feed and token. Tests replace it.</summary>
internal interface IUpdateClient
{
    bool IsInstalled { get; }

    /// <summary>Checks the feed and downloads a newer release. Returns its version, or null when there is none.</summary>
    Task<string?> DownloadNewerAsync();

    /// <summary>
    /// The newest package downloaded and verified on disk: what a restart installs, and what Velopack
    /// installs on the next start by itself. The same for every feed and token. Null when there is none.
    /// </summary>
    string? PendingRestart { get; }

    /// <summary>Exits, installs <see cref="PendingRestart"/> and starts the app again. False when there is none.</summary>
    bool ApplyAndRestart();
}

internal sealed class VelopackClient(UpdateManager manager) : IUpdateClient
{
    public bool IsInstalled => manager.IsInstalled;

    public string? PendingRestart => manager.UpdatePendingRestart?.Version.ToString();

    public async Task<string?> DownloadNewerAsync()
    {
        var info = await manager.CheckForUpdatesAsync().ConfigureAwait(false);
        if (info == null)
            return null;

        await manager.DownloadUpdatesAsync(info).ConfigureAwait(false);
        return info.TargetFullRelease.Version.ToString();
    }

    public bool ApplyAndRestart()
    {
        var pending = manager.UpdatePendingRestart;
        if (pending == null)
            return false;
        manager.ApplyUpdatesAndRestart(pending);
        return true;
    }
}
