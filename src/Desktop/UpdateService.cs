using System.IO;
using System.Windows;
using FlightStudio.Core;
using FlightStudio.Core.Diagnostics;
using Velopack;
using Velopack.Sources;

namespace FlightStudio.Desktop;

/// <summary>
/// One-click updates via Velopack. The update feed URL is read from
/// %APPDATA%\FLYmate Studio\update-source.txt (one line), falling back to
/// <see cref="DefaultUpdateUrl"/>. Supports GitHub Releases
/// ("https://github.com/owner/repo") or any plain HTTP folder hosting the
/// Velopack release files.
/// </summary>
public static class UpdateService
{
    /// <summary>Public releases repository: hosts installers and the update feed.</summary>
    public const string DefaultUpdateUrl = "https://github.com/streaker159/FLYmate-Studio-Releases";

    public static string CurrentVersion =>
        typeof(UpdateService).Assembly.GetName().Version?.ToString(3) ?? "dev";

    private static string UrlFilePath => Path.Combine(AppPaths.DataDirectory, "update-source.txt");

    public static string? GetUpdateUrl()
    {
        try
        {
            if (File.Exists(UrlFilePath))
            {
                var url = File.ReadAllText(UrlFilePath).Trim();
                if (url.Length > 0)
                {
                    return url;
                }
            }
        }
        catch (Exception)
        {
            // fall through to default
        }

        return string.IsNullOrEmpty(DefaultUpdateUrl) ? null : DefaultUpdateUrl;
    }

    private static UpdateManager? CreateManager()
    {
        var url = GetUpdateUrl();
        if (url is null)
        {
            return null;
        }

        try
        {
            IUpdateSource source = url.StartsWith("https://github.com", StringComparison.OrdinalIgnoreCase)
                ? new GithubSource(url, accessToken: null, prerelease: true)
                : new SimpleWebSource(url);

            var manager = new UpdateManager(source);
            return manager.IsInstalled ? manager : null;
        }
        catch (Exception ex)
        {
            Log.Warn("Updates", $"Update manager unavailable: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Checks for an update; prompts and applies it when found.
    /// Returns a short status string for the UI.
    /// </summary>
    public static async Task<string> CheckAndUpdateAsync(Window owner, bool interactive)
    {
        var manager = CreateManager();
        if (manager is null)
        {
            if (GetUpdateUrl() is null)
            {
                return "Updates not configured";
            }

            return "Updates work in the installed version only";
        }

        try
        {
            var update = await manager.CheckForUpdatesAsync();
            if (update is null)
            {
                return $"Up to date (v{CurrentVersion})";
            }

            var version = update.TargetFullRelease.Version;
            var answer = MessageBox.Show(owner,
                $"FLYmate Studio v{version} is available (you have v{CurrentVersion}).\n\n" +
                "Download and install it now? The app will restart.",
                "FLYmate Studio update", MessageBoxButton.YesNo, MessageBoxImage.Information);

            if (answer != MessageBoxResult.Yes)
            {
                return $"Update v{version} available";
            }

            await manager.DownloadUpdatesAsync(update);
            manager.ApplyUpdatesAndRestart(update);
            return "Updating…";
        }
        catch (Exception ex)
        {
            Log.Warn("Updates", $"Update check failed: {ex.Message}");
            return interactive ? $"Update check failed: {ex.Message}" : string.Empty;
        }
    }
}
