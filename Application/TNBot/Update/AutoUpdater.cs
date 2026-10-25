using System;
using TNBot.Core;

namespace TNBot.Update;

/// <summary>
///     Entry point of the signed manifest update channel. The channel is a no-op unless
///     <c>User/BotUpdate.json</c> sets <c>source</c> to <c>signedManifest</c> and provides a feed URL,
///     a public key and the current build id.
/// </summary>
public static class AutoUpdater
{
    private static bool _checked;

    /// <summary>
    ///     Runs the startup update check.
    /// </summary>
    /// <returns>
    ///     <c>true</c> when the application should continue starting; <c>false</c> when an update was
    ///     staged and the process has to exit so the apply script can replace the files.
    /// </returns>
    public static bool RunStartupCheck()
    {
        if (_checked)
            return true;

        _checked = true;

        try
        {
            return RunStartupCheckCore();
        }
        catch (Exception ex)
        {
            // An update problem must never prevent the bot from starting.
            Log.Warn($"[Updater] The update check failed: {ex.Message}");

            return true;
        }
    }

    private static bool RunStartupCheckCore()
    {
        BotUpdateSettings settings;

        try
        {
            settings = BotUpdateSettings.Current;
        }
        catch (Exception ex)
        {
            Log.Warn($"[Updater] Could not read the updater settings: {ex.Message}");

            return true;
        }

        if (settings.Source != UpdateSource.SignedManifest)
            return true;

        if (!settings.IsSignedManifestReady)
        {
            Log.Warn(
                "[Updater] The signed manifest channel is selected but 'feedUrl', 'publicKey', "
                    + "'currentBuildId' or 'packageFiles' is missing in User/BotUpdate.json."
            );

            return true;
        }

        using var client = new UpdateManifestClient(settings);

        if (!client.TryGetManifest(out var manifest, out var packageUri, out var error))
        {
            if (!string.IsNullOrWhiteSpace(error))
                Log.Warn($"[Updater] No update available: {error}");

            return true;
        }

        if (UpdatePreference.IsSkipped(manifest.TargetBuildId))
        {
            Log.Debug($"[Updater] Build {manifest.TargetBuildId} was skipped by the user.");

            return true;
        }

        Log.Notify($"[Updater] Build {manifest.DisplayVersion} ({manifest.TargetBuildId}) is available.");

        using var prompt = new UpdatePromptDialog(manifest);

        switch (prompt.Ask())
        {
            case UpdatePromptChoice.SkipBuild:
                UpdatePreference.Skip(manifest.TargetBuildId);
                Log.Notify($"[Updater] Build {manifest.TargetBuildId} will not be offered again.");

                return true;

            case UpdatePromptChoice.UpdateNow:
                break;

            default:
                return true;
        }

        using var progress = new UpdateProgressDialog(manifest, settings, packageUri);
        progress.ShowDialog();

        return !progress.Applied;
    }
}
