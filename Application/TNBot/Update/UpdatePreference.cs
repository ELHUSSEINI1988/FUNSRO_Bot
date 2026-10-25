using System;
using System.IO;
using System.Text.Json;
using TNBot.Core;

namespace TNBot.Update;

/// <summary>
///     Persists the build id the user chose to skip, so the prompt is not shown again
///     until another build is published. Stored in <c>User/BotUpdatePreference.json</c>,
///     the same file name the upstream client used.
/// </summary>
public static class UpdatePreference
{
    private sealed class Preference
    {
        public string SkippedBuildId { get; set; }
    }

    private static readonly JsonSerializerOptions SerializerOptions = new() { WriteIndented = true };

    private static string FilePath => Path.Combine(Kernel.UserPath, "BotUpdatePreference.json");

    /// <summary>
    ///     Returns <c>true</c> when the given build id was skipped by the user.
    /// </summary>
    public static bool IsSkipped(string buildId)
    {
        if (string.IsNullOrWhiteSpace(buildId))
            return false;

        try
        {
            if (!File.Exists(FilePath))
                return false;

            var preference = JsonSerializer.Deserialize<Preference>(
                File.ReadAllText(FilePath),
                SerializerOptions
            );

            return string.Equals(preference?.SkippedBuildId, buildId, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    ///     Remembers that the given build id must not be offered again.
    /// </summary>
    public static void Skip(string buildId)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            File.WriteAllText(
                FilePath,
                JsonSerializer.Serialize(new Preference { SkippedBuildId = buildId }, SerializerOptions)
            );
        }
        catch (Exception ex)
        {
            Log.Warn($"[Updater] Could not save the skipped build id: {ex.Message}");
        }
    }
}
