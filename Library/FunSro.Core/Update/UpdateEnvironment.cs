#nullable enable annotations

using System;
using System.IO;
using System.Reflection;

namespace FunSro.Core.Update;

/// <summary>
///     Resolves the values the updater needs from the environment the bootstrapper creates.
/// </summary>
public static class UpdateEnvironment
{
    /// <summary>Environment variable with the installation root (set by the bootstrapper).</summary>
    public const string HomeVariable = "FUNSRO_HOME";

    /// <summary>Environment variable with the distribution mode (<c>single</c> or <c>portable</c>).</summary>
    public const string ModeVariable = "FUNSRO_MODE";

    /// <summary>Environment variable with the absolute path of the running launcher.</summary>
    public const string LauncherVariable = "FUNSRO_LAUNCHER";

    /// <summary>Environment variable the pre-rename bootstrapper used for the installation root.</summary>
    public const string LegacyHomeVariable = "TNBOT_HOME";

    /// <summary>Environment variable the pre-rename bootstrapper used for the distribution mode.</summary>
    public const string LegacyModeVariable = "TNBOT_MODE";

    /// <summary>Environment variable the pre-rename bootstrapper used for the launcher path.</summary>
    public const string LegacyLauncherVariable = "TNBOT_LAUNCHER";

    /// <summary>
    ///     Reads an environment variable, falling back to the name the pre-rename builds used, so a
    ///     launcher from an older installation can still start this build.
    /// </summary>
    private static string GetVariable(string name, string legacyName)
    {
        var value = Environment.GetEnvironmentVariable(name);

        return string.IsNullOrWhiteSpace(value)
            ? Environment.GetEnvironmentVariable(legacyName)
            : value;
    }

    /// <summary>
    ///     Resolves the distribution mode. The environment wins; without it a launcher larger than
    ///     5 MB is treated as the single file distribution (it carries the embedded payload).
    /// </summary>
    public static string ResolveMode(string home)
    {
        var configured = GetVariable(ModeVariable, LegacyModeVariable);

        if (!string.IsNullOrWhiteSpace(configured))
        {
            configured = configured.Trim().ToLowerInvariant();

            if (configured is "single" or "portable")
                return configured;
        }

        try
        {
            var launcher = Path.Combine(home, "FunSro.exe");

            if (File.Exists(launcher) && new FileInfo(launcher).Length > 5 * 1024 * 1024)
                return "single";
        }
        catch
        {
            // Fall through to the portable layout.
        }

        return "portable";
    }

    /// <summary>
    ///     Resolves the absolute path of the launcher that has to be replaced by an update.
    /// </summary>
    public static string ResolveLauncher(string home)
    {
        var configured = GetVariable(LauncherVariable, LegacyLauncherVariable);

        if (!string.IsNullOrWhiteSpace(configured))
            return Path.GetFullPath(configured.Trim());

        return Path.Combine(home, "FunSro.exe");
    }

    /// <summary>
    ///     Gets the informational version of the entry assembly without the source revision suffix.
    /// </summary>
    public static string GetCurrentVersion()
    {
        var assembly = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

        if (string.IsNullOrWhiteSpace(informational))
            informational = assembly.GetName().Version?.ToString() ?? "0.0.0";

        var plus = informational.IndexOf('+');

        return plus >= 0 ? informational.Substring(0, plus) : informational.Trim();
    }
}
