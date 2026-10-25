using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TNBot.Core;

namespace TNBot.Update;

/// <summary>
///     Downloads an update package, verifies it, stages it and starts the apply script.
/// </summary>
public static class UpdatePackageInstaller
{
    private const int CopyBufferSize = 81920;

    /// <summary>
    ///     Downloads and verifies the package, extracts it into a staging directory and launches
    ///     <c>powershell.exe</c> with <see cref="UpdateApplyScript" />. On success the caller is
    ///     expected to exit the application so the script can replace the files.
    /// </summary>
    /// <param name="manifest">The validated manifest.</param>
    /// <param name="settings">The updater settings.</param>
    /// <param name="packageUri">The absolute package URI.</param>
    /// <param name="progress">Optional progress in percent (0-100).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public static async Task ApplyAsync(
        UpdateManifest manifest,
        BotUpdateSettings settings,
        Uri packageUri,
        IProgress<int> progress = null,
        CancellationToken cancellationToken = default
    )
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "TNBot-update-" + Guid.NewGuid().ToString("N"));
        var stageDirectory = Path.Combine(tempRoot, "stage");
        var packagePath = Path.Combine(tempRoot, "update.zip");

        // The log lives in the user directory of this instance: the temporary directory is removed by
        // the apply script as soon as the update is applied.
        var logPath = Path.Combine(
            Kernel.UserPath,
            "Logs",
            "Update",
            "apply-update.log"
        );

        Directory.CreateDirectory(stageDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(logPath) ?? AppDomain.CurrentDomain.BaseDirectory);

        try
        {
            await DownloadAsync(manifest, packageUri, packagePath, progress, cancellationToken)
                .ConfigureAwait(false);

            await VerifyHashAsync(manifest, packagePath, cancellationToken).ConfigureAwait(false);

            UpdatePackageExtractor.Extract(packagePath, stageDirectory, settings.PackageFiles);
            var scriptPath = Path.Combine(tempRoot, "apply-update.ps1");
            File.WriteAllText(scriptPath, UpdateApplyScript.Build(settings, manifest), new UTF8Encoding(true));

            StartApplyScript(scriptPath, stageDirectory, manifest, logPath);

            Log.Notify($"[Updater] Update {manifest.DisplayVersion} staged, waiting for the apply script.");
        }
        catch
        {
            TryDeleteDirectory(tempRoot);

            throw;
        }
    }

    private static async Task DownloadAsync(
        UpdateManifest manifest,
        Uri packageUri,
        string packagePath,
        IProgress<int> progress,
        CancellationToken cancellationToken
    )
    {
        using var handler = new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(30) };
        using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("TNBot-Updater");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(30));

        using var response = await client
            .GetAsync(packageUri, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
            .ConfigureAwait(false);

        response.EnsureSuccessStatusCode();

        var contentLength = response.Content.Headers.ContentLength;

        if (contentLength.HasValue && contentLength.Value != manifest.PackageSize)
            throw new InvalidDataException("The update package size does not match the manifest.");

        await using (var network = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false))
        await using (var file = new FileStream(packagePath, FileMode.CreateNew, FileAccess.Write, FileShare.None, CopyBufferSize, true))
        {
            var buffer = new byte[CopyBufferSize];
            long received = 0;
            int read;

            while ((read = await network.ReadAsync(buffer, timeout.Token).ConfigureAwait(false)) > 0)
            {
                await file.WriteAsync(buffer.AsMemory(0, read), timeout.Token).ConfigureAwait(false);

                received += read;
                progress?.Report((int)Math.Min(100L, received * 100L / manifest.PackageSize));
            }
        }

        if (new FileInfo(packagePath).Length != manifest.PackageSize)
            throw new InvalidDataException("The downloaded update package is incomplete.");
    }

    private static async Task VerifyHashAsync(
        UpdateManifest manifest,
        string packagePath,
        CancellationToken cancellationToken
    )
    {
        string hash;

        await using (var stream = File.OpenRead(packagePath))
            hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));

        if (!hash.Equals(manifest.PackageSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The SHA-256 of the update package is invalid.");
    }

    private static void StartApplyScript(string scriptPath, string stageDirectory, UpdateManifest manifest, string logPath)
    {
        var installPath = AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);

        var startInfo = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
        };

        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-ExecutionPolicy");
        startInfo.ArgumentList.Add("Bypass");
        startInfo.ArgumentList.Add("-File");
        startInfo.ArgumentList.Add(scriptPath);
        startInfo.ArgumentList.Add("-ProcessId");
        startInfo.ArgumentList.Add(Environment.ProcessId.ToString());
        startInfo.ArgumentList.Add("-InstallPath");
        startInfo.ArgumentList.Add(installPath);
        startInfo.ArgumentList.Add("-StagePath");
        startInfo.ArgumentList.Add(stageDirectory);
        startInfo.ArgumentList.Add("-TargetBuildId");
        startInfo.ArgumentList.Add(manifest.TargetBuildId);
        startInfo.ArgumentList.Add("-LogPath");
        startInfo.ArgumentList.Add(logPath);

        Process.Start(startInfo);
    }

    /// <summary>
    ///     Deletes a directory tree, ignoring every failure (the apply script and the startup
    ///     housekeeping both retry later).
    /// </summary>
    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, true);
        }
        catch
        {
            // Best effort only.
        }
    }
}
