#nullable enable annotations

using System;
using System.Linq;
using System.Text.Json.Serialization;

namespace FunSro.Core.Update;

/// <summary>
///     One downloadable file of a release (<c>single</c> or <c>portable</c>).
/// </summary>
public sealed class ReleaseAsset
{
    /// <summary>
    ///     Gets or sets the URL of the asset. It may be relative to the manifest URL.
    /// </summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the SHA-256 of the file (64 hex characters).
    /// </summary>
    public string Sha256 { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the exact size in bytes.
    /// </summary>
    public long Size { get; set; }

    /// <summary>
    ///     Gets the absolute download URL that was resolved against the manifest URL.
    /// </summary>
    [JsonIgnore]
    public Uri? AbsoluteUrl { get; internal set; }

    /// <summary>
    ///     Returns <c>true</c> when the asset has everything the downloader needs.
    /// </summary>
    public bool IsUsable =>
        AbsoluteUrl is not null &&
        Size > 0 &&
        Sha256 is { Length: 64 } &&
        Sha256.All(Uri.IsHexDigit);
}

/// <summary>
///     The update manifest published as <c>latest-&lt;edition&gt;.json</c> in a GitHub release.
/// </summary>
public sealed class ReleaseManifest
{
    /// <summary>
    ///     Gets or sets the schema version. Only <c>1</c> is supported.
    /// </summary>
    public int Schema { get; set; }

    /// <summary>
    ///     Gets or sets the version that the assets install (for example <c>2.11.0</c>).
    /// </summary>
    public string Version { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the edition that the manifest belongs to (<c>full</c> or <c>lite</c>).
    /// </summary>
    public string Edition { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the publication time (informational).
    /// </summary>
    public string PublishedAt { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the release notes shown in the prompt.
    /// </summary>
    public string[] Notes { get; set; } = Array.Empty<string>();

    /// <summary>
    ///     Gets or sets the asset for the single file distribution.
    /// </summary>
    public ReleaseAsset? Single { get; set; }

    /// <summary>
    ///     Gets or sets the asset for the folder (portable) distribution.
    /// </summary>
    public ReleaseAsset? Portable { get; set; }

    /// <summary>
    ///     Gets the parsed version, or <c>null</c> when the manifest is malformed.
    /// </summary>
    [JsonIgnore]
    public System.Version? ParsedVersion { get; internal set; }

    /// <summary>
    ///     Returns the asset that belongs to <paramref name="mode" /> (<c>single</c> or <c>portable</c>).
    /// </summary>
    public ReleaseAsset? GetAsset(string mode) =>
        string.Equals(mode, "portable", StringComparison.OrdinalIgnoreCase) ? Portable : Single;

    /// <summary>
    ///     Resolves the relative asset URLs against the manifest URL and validates the manifest.
    /// </summary>
    /// <param name="manifestUri">Absolute URL the manifest was downloaded from.</param>
    /// <param name="edition">Edition of the running build.</param>
    /// <param name="mode">Distribution mode of the running build.</param>
    /// <param name="error">Reason when the manifest is rejected.</param>
    /// <returns><c>true</c> when the manifest is usable.</returns>
    public bool TryResolve(Uri manifestUri, string edition, string mode, out string? error)
    {
        error = null;

        if (Schema != 1)
        {
            error = "The update manifest has an unsupported schema.";
            return false;
        }

        if (!string.Equals(Edition, edition, StringComparison.OrdinalIgnoreCase))
        {
            error = $"The manifest is for the '{Edition}' edition, this build is '{edition}'.";
            return false;
        }

        ParsedVersion = ParseVersion(Version);
        if (ParsedVersion is null)
        {
            error = $"The update manifest version '{Version}' is not valid.";
            return false;
        }

        var asset = GetAsset(mode);
        if (asset is null || string.IsNullOrWhiteSpace(asset.Url))
        {
            error = $"The release does not contain a '{mode}' package.";
            return false;
        }

        if (!Uri.TryCreate(manifestUri, asset.Url, out var assetUri) || !UpdateChannel.IsAllowedScheme(assetUri))
        {
            error = "The package URL is not a valid HTTPS URL.";
            return false;
        }

        asset.AbsoluteUrl = assetUri;

        if (!asset.IsUsable)
        {
            error = "The package checksum or size is missing in the manifest.";
            return false;
        }

        return true;
    }

    /// <summary>
    ///     Parses a numeric version such as <c>2.11.0</c>. A leading <c>v</c> and a
    ///     <c>+build</c> suffix are ignored.
    /// </summary>
    public static System.Version? ParseVersion(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var text = value.Trim();

        if (text.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            text = text.Substring(1);

        var plus = text.IndexOf('+');
        if (plus >= 0)
            text = text.Substring(0, plus);

        var dash = text.IndexOf('-');
        if (dash >= 0)
            text = text.Substring(0, dash);

        return System.Version.TryParse(text, out var version) ? version : null;
    }
}
