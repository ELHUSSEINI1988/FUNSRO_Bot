using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Update;

namespace FunSro.Update;

/// <summary>
///     Runs the update check and the update UI. The heavy lifting (manifest, download, verification and
///     apply) lives in <see cref="UpdateService" /> so it can be tested without a window.
/// </summary>
public static class UpdateCoordinator
{
    private static bool _startupChecked;
    private static readonly bool ForkUpdatesEnabled = false;

    /// <summary>
    ///     Checks for an update once per process after the main window is shown. Failures stay silent:
    ///     being offline must not disturb a normal start.
    /// </summary>
    public static async Task CheckOnStartupAsync(IWin32Window owner)
    {
        if (_startupChecked || !ForkUpdatesEnabled)
            return;

        _startupChecked = true;

        var settings = UpdateSettings.Load(InstanceManager.Home);

        if (!settings.CheckOnStartup)
            return;

        await CheckAsync(owner, true);
    }

    /// <summary>
    ///     Checks for an update and reports the result, including "you are up to date". Used by the
    ///     menu entry.
    /// </summary>
    public static async Task CheckNowAsync(IWin32Window owner) => await CheckAsync(owner, false);

    private static async Task CheckAsync(IWin32Window owner, bool silent)
    {
        // Upstream updates would overwrite fork changes; configure a fork feed before enabling.
        if (!ForkUpdatesEnabled)
        {
            Log.Notify("[FunSRO] Upstream automatic updates disabled for this local fork.");
            if (!silent) MessageBox.Show(owner, LanguageManager.GetLangBySpecificKey("FunSro", "UpdatesDisabled", "Online updates are disabled until a trusted FunSRO feed and signing key are configured."), "FunSRO Bot", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        try
        {
            using var service = UpdateService.Create(InstanceManager.Home, UpdateEnvironment.GetCurrentVersion());
            var manifest = await service.FindUpdateAsync();

            if (manifest is null)
            {
                if (!silent)
                {
                    MessageBox.Show(
                        owner,
                        "FunSRO Bot " + service.CurrentVersion + " is up to date.",
                        "FunSRO Bot update",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information
                    );
                }

                return;
            }

            var settings = UpdateSettings.Load(InstanceManager.Home);

            if (
                silent
                && string.Equals(settings.SkippedVersion, manifest.Version, StringComparison.OrdinalIgnoreCase)
            )
            {
                Log.Debug($"[Update] Version {manifest.Version} was skipped by the user.");

                return;
            }

            var asset = manifest.GetAsset(service.Mode);

            using var prompt = new UpdatePromptDialog(manifest.Version, manifest.Notes, asset?.Size ?? 0);

            switch (prompt.Ask())
            {
                case UpdatePromptChoice.SkipBuild:
                    settings.SkippedVersion = manifest.Version;
                    settings.Save(InstanceManager.Home);
                    Log.Notify($"[Update] Version {manifest.Version} will not be offered again.");

                    return;

                case UpdatePromptChoice.UpdateNow:
                    break;

                default:
                    return;
            }

            using var download = new UpdateDownloadDialog(service, manifest);
            download.ShowDialog(owner);

            if (!download.Applied)
                return;

            Log.Notify($"[Update] Version {manifest.Version} installed; restarting {download.LauncherPath}.");

            Restart(download.LauncherPath);
        }
        catch (Exception ex)
        {
            if (silent)
                Log.Warn("[Update] The update check failed: " + ex.Message);
            else
                MessageBox.Show(owner, ex.Message, "FunSRO Bot update", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static void Restart(string launcherPath)
    {
        try
        {
            Process.Start(
                new ProcessStartInfo(launcherPath)
                {
                    WorkingDirectory = Path.GetDirectoryName(launcherPath) ?? InstanceManager.Home,
                }
            );
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                "The update was installed but FunSRO Bot could not be restarted:\n\n" + ex.Message,
                "FunSRO Bot update",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning
            );
        }

        Application.Exit();
    }
}
