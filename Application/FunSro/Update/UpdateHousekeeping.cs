using System;
using System.IO;
using FunSro.Core;

namespace FunSro.Update;

/// <summary>
///     Removes leftovers of earlier updates: the temporary staging directories and the backups of
///     files replaced by an update.
/// </summary>
/// <remarks>
///     Only directories older than the retention windows are removed, so a running update and a
///     freshly applied one are never disturbed. The retention windows are intentionally generous:
///     the backup is the only way to roll an update back manually.
/// </remarks>
public static class UpdateHousekeeping
{
    /// <summary>
    ///     Age after which a <c>%TEMP%\FunSro-update-*</c> directory is considered abandoned.
    /// </summary>
    public static readonly TimeSpan TemporaryRetention = TimeSpan.FromDays(1);

    /// <summary>
    ///     Age after which a <c>.funsro-update-backup-*</c> directory is removed.
    /// </summary>
    public static readonly TimeSpan BackupRetention = TimeSpan.FromDays(7);

    /// <summary>
    ///     Deletes stale update leftovers. Never throws: a cleanup problem must not prevent the
    ///     application from starting.
    /// </summary>
    public static void Cleanup()
    {
        var now = DateTime.UtcNow;

        DeleteStaleDirectories(Path.GetTempPath(), "FunSro-update-*", now - TemporaryRetention);
        DeleteStaleDirectories(
            AppDomain.CurrentDomain.BaseDirectory,
            ".funsro-update-backup-*",
            now - BackupRetention
        );
    }

    private static void DeleteStaleDirectories(string root, string pattern, DateTime cutoffUtc)
    {
        try
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
                return;

            foreach (var directory in Directory.EnumerateDirectories(root, pattern))
            {
                try
                {
                    if (Directory.GetLastWriteTimeUtc(directory) >= cutoffUtc)
                        continue;

                    Directory.Delete(directory, true);
                    Log.Debug($"[Updater] Removed stale update directory {directory}.");
                }
                catch (Exception ex)
                {
                    Log.Debug($"[Updater] Could not remove {directory}: {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            Log.Debug($"[Updater] Update housekeeping failed for {root}: {ex.Message}");
        }
    }
}
