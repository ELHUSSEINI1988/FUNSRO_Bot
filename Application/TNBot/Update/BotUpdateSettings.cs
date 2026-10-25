using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using TNBot.Core;

namespace TNBot.Update;

/// <summary>
///     The channel that is used to look for application updates.
/// </summary>
public enum UpdateSource
{
    /// <summary>
    ///     Updates are disabled. TNBot does not perform any network request on startup.
    /// </summary>
    Off,

    /// <summary>
    ///     The legacy GitHub release based updater (<see cref="TNBot.Views.Updater" />).
    /// </summary>
    GitHub,

    /// <summary>
    ///     The signed manifest updater (ECDSA P-256 signature + SHA-256 package hash),
    ///     ported from the upstream update client.
    /// </summary>
    SignedManifest,
}

/// <summary>
///     Settings of the application updater. They live in <c>User/BotUpdate.json</c>, outside of the
///     profile configuration, because the updater may run before a profile has been selected.
/// </summary>
public sealed class BotUpdateSettings
{
    private const string FileName = "BotUpdate.json";

    private const string Template = """
        {
          // "off" | "github" | "signedManifest"
          // Leave "off" until an update server (or release repository) exists for TNBot.
          "source": "off",

          // Signed manifest channel: absolute URL of latest.json (https only).
          "feedUrl": "",

          // Signed manifest channel: Base64 SubjectPublicKeyInfo (ECDSA P-256) used to verify latest.json.
          "publicKey": "",

          // Build id of this executable. A manifest is only offered when it lists this value in
          // "eligibleBuildIds".
          "currentBuildId": "",

          // Optional host allow-list for the package download. The feed host is always allowed.
          "allowedHosts": [],

          // Files an update package may contain. Anything else is rejected before extraction.
          "packageFiles": [ "TNBot.exe", "TNBot.Updater.exe" ],

          // Executable started again by the apply script after the files were replaced.
          "restartExecutable": "TNBot.exe",

          // HTTP timeout in seconds.
          "timeoutSeconds": 20,

          // GitHub channel only: release API endpoint. Empty means the built-in default.
          "gitHubReleaseApi": ""
        }
        """;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
    };

    private static BotUpdateSettings _current;

    /// <summary>
    ///     Gets or sets the raw value of the update source as it appears in the settings file.
    ///     The JSON name is "source"; without the explicit mapping the deserializer would look for
    ///     "sourceName" and the channel would always stay disabled.
    /// </summary>
    [JsonPropertyName("source")]
    public string SourceName { get; set; } = "off";

    /// <summary>
    ///     Gets the parsed update source. Unknown values fall back to <see cref="UpdateSource.Off" />.
    /// </summary>
    [JsonIgnore]
    public UpdateSource Source
    {
        get
        {
            if (string.Equals(SourceName, "signedManifest", StringComparison.OrdinalIgnoreCase))
                return UpdateSource.SignedManifest;

            return Enum.TryParse<UpdateSource>(SourceName, true, out var source)
                ? source
                : UpdateSource.Off;
        }
    }

    /// <summary>
    ///     Gets or sets the absolute URL of the signed manifest.
    /// </summary>
    public string FeedUrl { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the Base64 encoded ECDSA P-256 public key that signs the manifest.
    /// </summary>
    public string PublicKey { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the build id of the running executable.
    /// </summary>
    public string CurrentBuildId { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets additional hosts the package may be downloaded from.
    /// </summary>
    public string[] AllowedHosts { get; set; } = Array.Empty<string>();

    /// <summary>
    ///     Gets or sets the file allow-list of an update package.
    /// </summary>
    public string[] PackageFiles { get; set; } = { "TNBot.exe", "TNBot.Updater.exe" };

    /// <summary>
    ///     Gets or sets the executable that is restarted after the update has been applied.
    /// </summary>
    public string RestartExecutable { get; set; } = "TNBot.exe";

    /// <summary>
    ///     Gets or sets the HTTP timeout in seconds.
    /// </summary>
    public int TimeoutSeconds { get; set; } = 20;

    /// <summary>
    ///     Gets or sets the GitHub release API endpoint (GitHub channel only).
    /// </summary>
    public string GitHubReleaseApi { get; set; } = string.Empty;

    /// <summary>
    ///     Gets the path of the settings file.
    /// </summary>
    public static string FilePath => Path.Combine(Kernel.UserPath, FileName);

    /// <summary>
    ///     Gets the cached settings; the first access reads (or creates) <c>User/BotUpdate.json</c>.
    /// </summary>
    public static BotUpdateSettings Current => _current ??= Load();

    /// <summary>
    ///     Reloads the settings from disk.
    /// </summary>
    public static BotUpdateSettings Load()
    {
        try
        {
            var path = FilePath;

            if (!File.Exists(path))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, Template);

                Log.Notify($"[Updater] Created default settings at {path}");
            }

            var json = File.ReadAllText(path);
            _current = JsonSerializer.Deserialize<BotUpdateSettings>(json, SerializerOptions) ?? new BotUpdateSettings();

            return _current;
        }
        catch (Exception ex)
        {
            Log.Warn($"[Updater] Could not load {FileName}: {ex.Message}");

            _current = new BotUpdateSettings();

            return _current;
        }
    }

    /// <summary>
    ///     Saves the settings to disk.
    /// </summary>
    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, SerializerOptions));
        }
        catch (Exception ex)
        {
            Log.Warn($"[Updater] Could not save {FileName}: {ex.Message}");
        }
    }

    /// <summary>
    ///     Returns a value indicating whether the signed manifest channel is configured and should run.
    /// </summary>
    public bool IsSignedManifestReady =>
        Source == UpdateSource.SignedManifest
        && Uri.TryCreate(FeedUrl, UriKind.Absolute, out _)
        && !string.IsNullOrWhiteSpace(PublicKey)
        && !string.IsNullOrWhiteSpace(CurrentBuildId)
        && PackageFiles != null
        && PackageFiles.Length > 0;
}
