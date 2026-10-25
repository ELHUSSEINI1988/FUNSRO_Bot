using System;
using System.Globalization;
using System.Text;

namespace TNBot.Update;

/// <summary>
///     The update manifest (<c>latest.json</c>) published by the update server.
///     The manifest is signed with ECDSA P-256 / SHA-256; see <see cref="BuildSigningPayload" />.
/// </summary>
public sealed class UpdateManifest
{
    /// <summary>
    ///     Gets or sets the manifest schema version. Only <c>1</c> is supported.
    /// </summary>
    public int SchemaVersion { get; set; }

    /// <summary>
    ///     Gets or sets the build id that the package installs.
    /// </summary>
    public string TargetBuildId { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the human readable version that is shown in the prompt.
    /// </summary>
    public string DisplayVersion { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the package URL. May be relative to the manifest URL.
    /// </summary>
    public string PackageUrl { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the SHA-256 of the package (64 hex characters, case insensitive).
    /// </summary>
    public string PackageSha256 { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the exact package size in bytes.
    /// </summary>
    public long PackageSize { get; set; }

    /// <summary>
    ///     Gets or sets the build ids that are allowed to install this package.
    /// </summary>
    public string[] EligibleBuildIds { get; set; } = Array.Empty<string>();

    /// <summary>
    ///     Gets or sets the release notes that are shown in the prompt.
    /// </summary>
    public string[] Notes { get; set; } = Array.Empty<string>();

    /// <summary>
    ///     Gets or sets the Base64 encoded ECDSA signature (IEEE P1363 fixed field concatenation).
    /// </summary>
    public string Signature { get; set; } = string.Empty;

    /// <summary>
    ///     Builds the exact payload that the server has to sign with its ECDSA P-256 private key.
    ///     The payload is LF separated and has 8 lines:
    ///     <c>schemaVersion</c>, Base64(targetBuildId), Base64(displayVersion), Base64(packageUrl),
    ///     SHA-256 (upper invariant), packageSize, Base64(join("\n", eligibleBuildIds)),
    ///     Base64(join("\n", notes)).
    /// </summary>
    public string BuildSigningPayload()
    {
        return string.Join(
            "\n",
            SchemaVersion.ToString(CultureInfo.InvariantCulture),
            Encode(TargetBuildId),
            Encode(DisplayVersion),
            Encode(PackageUrl),
            (PackageSha256 ?? string.Empty).ToUpperInvariant(),
            PackageSize.ToString(CultureInfo.InvariantCulture),
            Encode(string.Join("\n", EligibleBuildIds ?? Array.Empty<string>())),
            Encode(string.Join("\n", Notes ?? Array.Empty<string>()))
        );

        static string Encode(string value) =>
            Convert.ToBase64String(Encoding.UTF8.GetBytes(value ?? string.Empty));
    }
}
