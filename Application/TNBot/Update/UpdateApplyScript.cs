using System;
using System.Text;

namespace TNBot.Update;

/// <summary>
///     Builds the PowerShell script that replaces the running application with the staged files.
///     The script waits for the bot process to exit, backs up the replaced files, copies the staged
///     files, restarts the application and restores the backup when anything fails. The staging
///     directory is removed afterwards and the backup is kept for manual rollback (the startup
///     housekeeping removes it after <see cref="UpdateHousekeeping.BackupRetention" />).
/// </summary>
public static class UpdateApplyScript
{
    private const string Body = """
        param(
            [Parameter(Mandatory=$true)][int]$ProcessId,
            [Parameter(Mandatory=$true)][string]$InstallPath,
            [Parameter(Mandatory=$true)][string]$StagePath,
            [Parameter(Mandatory=$true)][string]$TargetBuildId,
            [Parameter(Mandatory=$true)][string]$LogPath
        )
        $ErrorActionPreference = 'Stop'
        $exe = Join-Path $InstallPath '__EXE__'
        $backup = Join-Path $InstallPath ('.tnbot-update-backup-' + $TargetBuildId)
        $files = @(__FILES__)
        # The staging directory is the child of the per-update temp root; both are removed below.
        $tempRoot = Split-Path -Parent $StagePath
        try {
            New-Item -ItemType Directory -Path (Split-Path -Parent $LogPath) -Force | Out-Null
            for ($i = 0; $i -lt 120; $i++) {
                if (-not (Get-Process -Id $ProcessId -ErrorAction SilentlyContinue)) { break }
                Start-Sleep -Milliseconds 500
            }
            if (Get-Process -Id $ProcessId -ErrorAction SilentlyContinue) { throw 'TNBot did not exit within 60 seconds.' }
            if (Test-Path -LiteralPath $backup) { Remove-Item -LiteralPath $backup -Recurse -Force }
            New-Item -ItemType Directory -Path $backup | Out-Null
            foreach ($relative in $files) {
                $current = Join-Path $InstallPath $relative
                if (Test-Path -LiteralPath $current) {
                    $backupFile = Join-Path $backup $relative
                    New-Item -ItemType Directory -Path (Split-Path -Parent $backupFile) -Force | Out-Null
                    Copy-Item -LiteralPath $current -Destination $backupFile -Force
                }
            }
            foreach ($relative in $files) {
                $source = Join-Path $StagePath $relative
                $target = Join-Path $InstallPath $relative
                New-Item -ItemType Directory -Path (Split-Path -Parent $target) -Force | Out-Null
                Copy-Item -LiteralPath $source -Destination $target -Force
            }
            Add-Content -LiteralPath $LogPath -Value ("Update to $TargetBuildId applied at " + (Get-Date).ToString('o'))
            Start-Process -FilePath $exe -WorkingDirectory $InstallPath
        }
        catch {
            try {
                foreach ($relative in $files) {
                    $backupFile = Join-Path $backup $relative
                    if (Test-Path -LiteralPath $backupFile) {
                        $target = Join-Path $InstallPath $relative
                        New-Item -ItemType Directory -Path (Split-Path -Parent $target) -Force | Out-Null
                        Copy-Item -LiteralPath $backupFile -Destination $target -Force
                    }
                }
                if (Test-Path -LiteralPath $exe) { Start-Process -FilePath $exe -WorkingDirectory $InstallPath }
            } catch { }
            try { Add-Content -LiteralPath $LogPath -Value ('Update failed: ' + $_.Exception.Message) } catch { }
            Add-Type -AssemblyName PresentationFramework
            [System.Windows.MessageBox]::Show(('TNBot update failed and the previous files were restored.`n`n' + $_.Exception.Message), 'TNBot update') | Out-Null
        }
        finally {
            try { if (Test-Path -LiteralPath $StagePath) { Remove-Item -LiteralPath $StagePath -Recurse -Force } } catch { }
            # Remove the whole temp root (package zip, script and this file). Best effort: the file
            # may still be locked by PowerShell, in which case the startup housekeeping removes the
            # leftover after a day.
            try { if ($tempRoot -and (Test-Path -LiteralPath $tempRoot)) { Remove-Item -LiteralPath $tempRoot -Recurse -Force -ErrorAction SilentlyContinue } } catch { }
        }
        """;

    /// <summary>
    ///     Builds the apply script for the given settings and manifest.
    /// </summary>
    public static string Build(BotUpdateSettings settings, UpdateManifest manifest)
    {
        var files = new StringBuilder();

        foreach (var file in settings.PackageFiles)
        {
            if (files.Length > 0)
                files.Append(", ");

            files.Append('\'').Append(Escape(file)).Append('\'');
        }

        return Body
            .Replace("__EXE__", Escape(settings.RestartExecutable))
            .Replace("__FILES__", files.ToString());
    }

    private static string Escape(string value) => (value ?? string.Empty).Replace("'", "''");
}
