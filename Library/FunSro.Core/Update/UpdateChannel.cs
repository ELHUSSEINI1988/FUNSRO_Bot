#nullable enable annotations

using System;

namespace FunSro.Core.Update;

/// <summary>
///     Describes the release channel of this build: the GitHub repository, the edition and the
///     default URL of the update manifest.
/// </summary>
/// <remarks>
///     Both editions are published in the same GitHub release; the manifest of an edition is always
///     called <c>latest-&lt;edition&gt;.json</c> and is available below
///     <c>releases/latest/download/</c> without using the GitHub API (no rate limit).
/// </remarks>
public static class UpdateChannel
{
    /// <summary>
    ///     GitHub account that owns the repository.
    /// </summary>
    public const string Owner = "ncthi33";

    /// <summary>
    ///     Repository that hosts the releases.
    /// </summary>
    public const string Repository = "FunSro";

    /// <summary>
    ///     Gets the edition of this build (<c>full</c> or <c>lite</c>).
    /// </summary>
    public static string Edition
    {
        get
        {
#if LITE
            return "lite";
#else
            return "full";
#endif
        }
    }

    /// <summary>
    ///     Gets the default manifest URL for this edition.
    /// </summary>
    public static string DefaultFeedUrl => string.Empty;

    /// <summary>
    ///     Gets the URL that a user can open to see the latest release.
    /// </summary>
    public static string ReleasePageUrl => string.Empty;

    /// <summary>
    ///     Returns <c>true</c> when the URI is either HTTPS or HTTP on the loopback interface (the
    ///     loopback exception exists so the updater can be tested with a local feed).
    /// </summary>
    public static bool IsAllowedScheme(Uri uri)
    {
        if (uri is null)
            return false;

        if (uri.Scheme == Uri.UriSchemeHttps)
            return true;

        return uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback;
    }
}
