#nullable enable annotations

using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FunSro.Core.Update;

/// <summary>
///     Progress of a package download.
/// </summary>
public readonly struct UpdateProgress
{
    /// <summary>Initializes a new instance of the <see cref="UpdateProgress" /> struct.</summary>
    public UpdateProgress(long received, long total)
    {
        Received = received;
        Total = total;
    }

    /// <summary>Gets the number of bytes received.</summary>
    public long Received { get; }

    /// <summary>Gets the total number of bytes (0 when the server did not send a length).</summary>
    public long Total { get; }

    /// <summary>Gets the fraction between 0 and 1.</summary>
    public double Fraction => Total > 0 ? Math.Clamp((double)Received / Total, 0d, 1d) : 0d;
}

/// <summary>
///     Result of a successful installation.
/// </summary>
public sealed class UpdateApplyResult
{
    /// <summary>Gets the version that was installed.</summary>
    public string Version { get; init; } = string.Empty;

    /// <summary>Gets the absolute path of the launcher that has to be started again.</summary>
    public string LauncherPath { get; init; } = string.Empty;

    /// <summary>Gets the distribution mode that was updated.</summary>
    public string Mode { get; init; } = string.Empty;
}

/// <summary>
///     An update failure with a message that can be shown to the user.
/// </summary>
public sealed class UpdateException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="UpdateException" /> class.</summary>
    public UpdateException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="UpdateException" /> class.</summary>
    public UpdateException(string message, Exception inner)
        : base(message, inner)
    {
    }
}

/// <summary>
///     Checks the release channel, downloads the package and applies it.
/// </summary>
/// <remarks>
///     The updater never touches the user configuration: the single file distribution replaces the
///     launcher (which carries the application payload) and the folder distribution extracts a new
///     <c>App\&lt;id&gt;</c>; <c>Instances\</c> is not modified.
/// </remarks>
public sealed class UpdateService : IDisposable
{
    private const string UserAgent = "FunSro-Updater";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly HttpClient _client;

    /// <summary>
    ///     Initializes a new instance of the <see cref="UpdateService" /> class.
    /// </summary>
    /// <param name="home">Installation root (contains <c>App\</c>, <c>Instances\</c> and the launcher).</param>
    /// <param name="edition">Edition of the running build (<c>full</c> or <c>lite</c>).</param>
    /// <param name="mode">Distribution mode (<c>single</c> or <c>portable</c>).</param>
    /// <param name="launcherPath">Absolute path of the launcher executable.</param>
    /// <param name="currentVersion">Version of the running build.</param>
    /// <param name="feedUrl">Absolute URL of <c>latest-&lt;edition&gt;.json</c>.</param>
    /// <param name="timeoutSeconds">HTTP timeout used for the manifest request.</param>
    public UpdateService(
        string home,
        string edition,
        string mode,
        string launcherPath,
        string currentVersion,
        string feedUrl,
        int timeoutSeconds = 20
    )
    {
        Home = Path.GetFullPath(home);
        Edition = edition;
        Mode = mode;
        LauncherPath = Path.GetFullPath(launcherPath);
        CurrentVersion = currentVersion;
        FeedUrl = feedUrl;

        _client = new HttpClient { Timeout = TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 5, 120)) };
        _client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
    }

    /// <summary>Gets the installation root.</summary>
    public string Home { get; }

    /// <summary>Gets the edition of this build.</summary>
    public string Edition { get; }

    /// <summary>Gets the distribution mode.</summary>
    public string Mode { get; }

    /// <summary>Gets the absolute path of the launcher.</summary>
    public string LauncherPath { get; }

    /// <summary>Gets the version of the running build.</summary>
    public string CurrentVersion { get; }

    /// <summary>Gets the manifest URL.</summary>
    public string FeedUrl { get; }

    /// <summary>
    ///     Creates a service for an installation, using the settings stored in
    ///     <c>&lt;home&gt;\update\settings.json</c>.
    /// </summary>
    public static UpdateService Create(string home, string currentVersion)
    {
        var settings = UpdateSettings.Load(home);

        return new UpdateService(
            home,
            UpdateChannel.Edition,
            UpdateEnvironment.ResolveMode(home),
            UpdateEnvironment.ResolveLauncher(home),
            currentVersion,
            settings.ResolveFeedUrl()
        );
    }

    /// <summary>
    ///     Downloads and validates the manifest.
    /// </summary>
    /// <returns>The manifest, or <c>null</c> when the running build is up to date.</returns>
    /// <exception cref="UpdateException">The manifest is unreachable or invalid.</exception>
    public async Task<ReleaseManifest?> FindUpdateAsync(CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(FeedUrl, UriKind.Absolute, out var feedUri) || !UpdateChannel.IsAllowedScheme(feedUri))
            throw new UpdateException(
                "The update feed URL is missing or not secure. Set update/settings.json \"feedUrl\" to the "
                + "https URL of latest-" + Edition + ".json."
            );

        string json;

        try
        {
            json = await _client.GetStringAsync(feedUri, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new UpdateException("Could not read the update manifest: " + ex.Message, ex);
        }

        ReleaseManifest manifest;

        try
        {
            manifest = JsonSerializer.Deserialize<ReleaseManifest>(json, SerializerOptions)
                       ?? throw new UpdateException("The update manifest is empty.");
        }
        catch (UpdateException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new UpdateException("The update manifest is not valid JSON: " + ex.Message, ex);
        }

        if (!manifest.TryResolve(feedUri, Edition, Mode, out var error))
            throw new UpdateException(error ?? "The update manifest was rejected.");

        if (!TryParseCurrentVersion(out var current))
            throw new UpdateException("The version of this build is not valid: " + CurrentVersion);

        if (manifest.ParsedVersion <= current)
            return null;

        return manifest;
    }

    /// <summary>
    ///     Downloads the package of the manifest, verifies its size and SHA-256 and applies it.
    /// </summary>
    /// <param name="manifest">The manifest returned by <see cref="FindUpdateAsync" />.</param>
    /// <param name="progress">Optional download progress.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The launcher that has to be started again.</returns>
    public async Task<UpdateApplyResult> InstallAsync(
        ReleaseManifest manifest,
        IProgress<UpdateProgress>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        var asset = manifest.GetAsset(Mode)
                    ?? throw new UpdateException($"The release does not contain a '{Mode}' package.");

        if (asset.AbsoluteUrl is null)
            throw new UpdateException("The package URL was not resolved.");

        var updateDirectory = Path.Combine(Home, UpdateSettings.DirectoryName);
        Directory.CreateDirectory(updateDirectory);

        var fileName = GetSafeFileName(asset.AbsoluteUrl);
        var partialPath = Path.Combine(updateDirectory, fileName + ".part");
        var packagePath = Path.Combine(updateDirectory, fileName);

        TryDelete(partialPath);
        TryDelete(packagePath);

        try
        {
            await DownloadAsync(asset, partialPath, progress, cancellationToken).ConfigureAwait(false);
            await VerifyAsync(partialPath, asset, cancellationToken).ConfigureAwait(false);

            File.Move(partialPath, packagePath, true);

            if (string.Equals(Mode, "portable", StringComparison.OrdinalIgnoreCase))
                ExtractApplication(packagePath, asset.Sha256);
            else
                ReplaceLauncher(packagePath);

            TryDelete(packagePath);

            return new UpdateApplyResult
            {
                Version = manifest.Version,
                LauncherPath = LauncherPath,
                Mode = Mode,
            };
        }
        catch
        {
            TryDelete(partialPath);

            throw;
        }
    }

    /// <summary>
    ///     Parses the version of the running build.
    /// </summary>
    public bool TryParseCurrentVersion(out Version version)
    {
        var parsed = ReleaseManifest.ParseVersion(CurrentVersion);
        version = parsed ?? new Version(0, 0, 0);

        return parsed is not null;
    }

    /// <inheritdoc />
    public void Dispose() => _client.Dispose();

    private async Task DownloadAsync(
        ReleaseAsset asset,
        string destination,
        IProgress<UpdateProgress>? progress,
        CancellationToken cancellationToken
    )
    {
        using var response = await _client
            .GetAsync(asset.AbsoluteUrl!, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
            throw new UpdateException(
                $"The update server returned {(int)response.StatusCode} {response.ReasonPhrase}."
            );

        var total = response.Content.Headers.ContentLength ?? asset.Size;

        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var target = new FileStream(
            destination,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            81920,
            true
        );

        var buffer = new byte[81920];
        long received = 0;
        int read;

        while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            received += read;
            progress?.Report(new UpdateProgress(received, total));
        }
    }

    private static async Task VerifyAsync(string path, ReleaseAsset asset, CancellationToken cancellationToken)
    {
        var size = new FileInfo(path).Length;

        if (asset.Size > 0 && size != asset.Size)
            throw new UpdateException($"The downloaded package has {size} bytes, expected {asset.Size}.");

        await using var stream = File.OpenRead(path);
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));

        if (!string.Equals(hash, asset.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new UpdateException("The downloaded package failed the SHA-256 check.");
    }

    /// <summary>
    ///     Replaces the launcher with the downloaded executable. The old launcher is copied to
    ///     <c>update\backup\</c> first so a failed copy can be rolled back.
    /// </summary>
    private void ReplaceLauncher(string packagePath)
    {
        if (!File.Exists(LauncherPath))
            throw new UpdateException("The launcher was not found: " + LauncherPath);

        var backupDirectory = Path.Combine(Home, UpdateSettings.DirectoryName, "backup");
        Directory.CreateDirectory(backupDirectory);

        var backupPath = Path.Combine(backupDirectory, "FunSro-" + CurrentVersion + ".exe");

        if (!File.Exists(backupPath))
            File.Copy(LauncherPath, backupPath, false);

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                File.Copy(packagePath, LauncherPath, true);

                return;
            }
            catch (IOException) when (attempt < 5)
            {
                Thread.Sleep(200);
            }
            catch (UnauthorizedAccessException) when (attempt < 5)
            {
                Thread.Sleep(200);
            }
            catch (Exception ex)
            {
                TryRestore(backupPath);

                throw new UpdateException("Could not replace " + LauncherPath + ": " + ex.Message, ex);
            }
        }
    }

    private void TryRestore(string backupPath)
    {
        try
        {
            if (File.Exists(backupPath))
                File.Copy(backupPath, LauncherPath, true);
        }
        catch
        {
            // The user still has the backup in update\backup.
        }
    }

    /// <summary>
    ///     Extracts the portable payload into <c>App\&lt;id&gt;</c>. The running application lives in the
    ///     current <c>App\</c> folder, so a new folder is added instead of modifying anything in use.
    /// </summary>
    private void ExtractApplication(string packagePath, string sha256)
    {
        var id = sha256.Substring(0, 8).ToLowerInvariant();
        var appRoot = Path.Combine(Home, "App");
        var target = Path.Combine(appRoot, id);

        if (File.Exists(Path.Combine(target, ".payload")))
            return;

        Directory.CreateDirectory(appRoot);

        var staging = target + ".staging-" + Environment.ProcessId;
        TryDeleteDirectory(staging);
        Directory.CreateDirectory(staging);

        try
        {
            ZipFile.ExtractToDirectory(packagePath, staging, true);
            File.WriteAllText(Path.Combine(staging, ".payload"), id);

            if (Directory.Exists(target))
                Directory.Delete(target, true);

            Directory.Move(staging, target);
        }
        catch (Exception ex)
        {
            TryDeleteDirectory(staging);

            throw new UpdateException("Could not extract the portable package: " + ex.Message, ex);
        }
    }

    private static string GetSafeFileName(Uri uri)
    {
        var name = Path.GetFileName(uri.LocalPath);

        if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            name = "FunSro-update.bin";

        return name;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Best effort cleanup.
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, true);
        }
        catch
        {
            // Best effort cleanup.
        }
    }
}
