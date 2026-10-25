using System;
using System.Net.Http;
using System.Text.Json;
using TNBot.Core;

namespace TNBot.Update;

/// <summary>
///     Loads and validates the signed update manifest.
/// </summary>
public sealed class UpdateManifestClient : IDisposable
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly HttpClient _client;

    /// <summary>
    ///     Initializes a new instance of the <see cref="UpdateManifestClient" /> class.
    /// </summary>
    public UpdateManifestClient(BotUpdateSettings settings)
    {
        Settings = settings;

        _client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(Math.Clamp(settings.TimeoutSeconds, 5, 120)),
        };
        _client.DefaultRequestHeaders.UserAgent.ParseAdd("TNBot-Updater");
    }

    /// <summary>
    ///     Gets the settings the client was created with.
    /// </summary>
    public BotUpdateSettings Settings { get; }

    /// <summary>
    ///     Gets the absolute URI of the manifest.
    /// </summary>
    public Uri FeedUri { get; private set; }

    /// <summary>
    ///     Downloads, deserializes and validates the manifest.
    /// </summary>
    /// <param name="manifest">The validated manifest.</param>
    /// <param name="packageUri">The resolved absolute package URI.</param>
    /// <param name="error">The failure reason.</param>
    /// <returns><c>true</c> when a usable manifest was received.</returns>
    public bool TryGetManifest(out UpdateManifest manifest, out Uri packageUri, out string error)
    {
        manifest = null;
        packageUri = null;
        error = null;

        if (!Uri.TryCreate(Settings.FeedUrl, UriKind.Absolute, out var feedUri) || !UpdateManifestValidator.IsSecureScheme(feedUri))
        {
            error = "The update feed URL is missing or not secure (https is required).";

            return false;
        }

        FeedUri = feedUri;

        try
        {
            var json = _client.GetStringAsync(feedUri).GetAwaiter().GetResult();
            var parsed = JsonSerializer.Deserialize<UpdateManifest>(json, SerializerOptions);

            if (!UpdateManifestValidator.TryValidate(parsed, Settings, feedUri, out packageUri, out error))
                return false;

            manifest = parsed;

            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            Log.Warn($"[Updater] Could not read the update manifest: {ex.Message}");

            return false;
        }
    }

    /// <inheritdoc />
    public void Dispose() => _client.Dispose();
}
