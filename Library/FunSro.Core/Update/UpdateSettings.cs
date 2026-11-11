#nullable enable annotations

using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FunSro.Core.Update;

/// <summary>
///     Per-installation update preferences, stored in <c>&lt;home&gt;\update\settings.json</c> so they
///     are shared by every character instance.
/// </summary>
public sealed class UpdateSettings
{
    /// <summary>
    ///     Name of the directory that holds the settings, the downloaded packages and the backup of
    ///     the replaced launcher.
    /// </summary>
    public const string DirectoryName = "update";

    private const string FileName = "settings.json";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    /// <summary>
    ///     Gets or sets an explicit manifest URL. Empty means "use the channel of this build".
    /// </summary>
    public string FeedUrl { get; set; } = string.Empty;
    public bool NetworkChecksEnabled { get; set; } = false;
    public string TrustedManifestPublicKeyPem { get; set; } = string.Empty;
    public string ReleaseChannel { get; set; } = "Stable";

    /// <summary>
    ///     Gets or sets a value indicating whether the bot checks for updates after start-up.
    /// </summary>
    public bool CheckOnStartup { get; set; } = false;

    /// <summary>
    ///     Gets or sets the version the user asked not to be offered again.
    /// </summary>
    public string SkippedVersion { get; set; } = string.Empty;

    /// <summary>
    ///     Builds the absolute path of the settings file of an installation.
    /// </summary>
    public static string GetPath(string home) => Path.Combine(home, DirectoryName, FileName);

    /// <summary>
    ///     Loads the settings of an installation, creating the default file when it is missing.
    /// </summary>
    public static UpdateSettings Load(string home)
    {
        var path = GetPath(home);

        try
        {
            if (!File.Exists(path))
            {
                var defaults = new UpdateSettings();
                defaults.Save(home);

                return defaults;
            }

            var json = File.ReadAllText(path);

            return JsonSerializer.Deserialize<UpdateSettings>(json, SerializerOptions) ?? new UpdateSettings();
        }
        catch (Exception ex)
        {
            Log.Warn("[Update] Could not read update/settings.json: " + ex.Message);

            return new UpdateSettings();
        }
    }

    /// <summary>
    ///     Saves the settings of an installation.
    /// </summary>
    public void Save(string home)
    {
        try
        {
            var path = GetPath(home);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(this, SerializerOptions));
        }
        catch (Exception ex)
        {
            Log.Warn("[Update] Could not save update/settings.json: " + ex.Message);
        }
    }

    /// <summary>
    ///     Returns the manifest URL: the explicit override when set, otherwise the channel of this build.
    /// </summary>
    public string ResolveFeedUrl() =>
        string.IsNullOrWhiteSpace(FeedUrl) ? UpdateChannel.DefaultFeedUrl : FeedUrl.Trim();
}
