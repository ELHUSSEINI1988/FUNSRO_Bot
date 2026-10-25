using System;
using System.Linq;

namespace TNBot.Update;

/// <summary>
///     Validates update manifests before anything is downloaded or executed.
/// </summary>
public static class UpdateManifestValidator
{
    /// <summary>
    ///     Validates the manifest against the current settings.
    /// </summary>
    /// <param name="manifest">The manifest to validate.</param>
    /// <param name="settings">The updater settings.</param>
    /// <param name="feedUri">The absolute URI the manifest was loaded from.</param>
    /// <param name="packageUri">The resolved absolute package URI when validation succeeds.</param>
    /// <param name="error">The rejection reason when validation fails.</param>
    /// <returns><c>true</c> when the manifest may be used.</returns>
    public static bool TryValidate(
        UpdateManifest manifest,
        BotUpdateSettings settings,
        Uri feedUri,
        out Uri packageUri,
        out string error
    )
    {
        packageUri = null;
        error = null;

        if (manifest == null)
        {
            error = "The update manifest is empty.";

            return false;
        }

        if (manifest.SchemaVersion != 1)
        {
            error = $"Unsupported manifest schema version {manifest.SchemaVersion}.";

            return false;
        }

        if (string.IsNullOrWhiteSpace(manifest.TargetBuildId))
        {
            error = "The manifest has no target build id.";

            return false;
        }

        if (string.IsNullOrWhiteSpace(manifest.PackageUrl))
        {
            error = "The manifest has no package URL.";

            return false;
        }

        if (string.IsNullOrWhiteSpace(manifest.PackageSha256) || manifest.PackageSha256.Length != 64)
        {
            error = "The manifest has no valid SHA-256 package hash.";

            return false;
        }

        if (!manifest.PackageSha256.All(Uri.IsHexDigit))
        {
            error = "The manifest SHA-256 package hash is not hexadecimal.";

            return false;
        }

        if (manifest.PackageSize <= 0)
        {
            error = "The manifest has no valid package size.";

            return false;
        }

        if (string.Equals(manifest.TargetBuildId, settings.CurrentBuildId, StringComparison.OrdinalIgnoreCase))
        {
            error = "The manifest already targets the running build.";

            return false;
        }

        var eligible = manifest.EligibleBuildIds ?? Array.Empty<string>();

        if (!eligible.Contains(settings.CurrentBuildId, StringComparer.OrdinalIgnoreCase))
        {
            error = $"The package is not offered for build '{settings.CurrentBuildId}'.";

            return false;
        }

        if (!TryResolvePackageUri(manifest, settings, feedUri, out packageUri, out error))
            return false;

        if (!UpdateSignatureVerifier.TryVerify(manifest, settings.PublicKey, out var signatureError))
        {
            error = signatureError;

            return false;
        }

        return true;
    }

    private static bool TryResolvePackageUri(
        UpdateManifest manifest,
        BotUpdateSettings settings,
        Uri feedUri,
        out Uri packageUri,
        out string error
    )
    {
        packageUri = null;
        error = null;

        if (!Uri.TryCreate(feedUri, manifest.PackageUrl, out packageUri))
        {
            error = "The package URL is not a valid URI.";

            return false;
        }

        if (!IsSecureScheme(packageUri))
        {
            error = "The package URL is not secure (https is required).";

            return false;
        }

        var resolved = packageUri;
        var allowedHosts = (settings.AllowedHosts ?? Array.Empty<string>())
            .Where(host => !string.IsNullOrWhiteSpace(host))
            .Select(host => host.Trim())
            .Append(feedUri.Host);

        if (!allowedHosts.Any(host => string.Equals(host, resolved.Host, StringComparison.OrdinalIgnoreCase)))
        {
            error = $"The package host '{resolved.Host}' is not allowed.";

            return false;
        }

        return true;
    }

    /// <summary>
    ///     Returns <c>true</c> for https URIs and for http URIs that point to the local machine
    ///     (used for local update-server testing).
    /// </summary>
    internal static bool IsSecureScheme(Uri uri)
    {
        if (uri.Scheme == Uri.UriSchemeHttps)
            return true;

        return uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback;
    }
}
