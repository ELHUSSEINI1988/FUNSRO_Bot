#nullable enable annotations

using System;
using System.IO;
using System.Reflection;

namespace TNBot.Core.Update;

/// <summary>
///     Resolves the values the updater needs from the environment the bootstrapper creates.
/// </summary>
public static class UpdateEnvironment
{
    /// <summary>Environment variable with the installation root (set by the bootstrapper).</summary>
    public const string HomeVariable = "TNBOT_HOME";

    /// <summary>Environment variable with the distribution mode (<c>single</c> or <c>portable</c>).</summary>
    public const string ModeVariable = "TNBOT_MODE";

    /// <summary>Environment variable with the absolute path of the running launcher.</summary>
    public const string LauncherVariable = "TNBOT_LAUNCHER";

    /// <summary>
    ///     Resolves the distribution mode. The environment wins; without it a launcher larger than
    ///     5 MB is treated as the single file distribution (it carries the embedded payload).
    /// </summary>
    public static string ResolveMode(string home)
    {
        var configured = Environment.GetEnvironmentVariable(ModeVariable);

        if (!string.IsNullOrWhiteSpace(configured))
        {
            configured = configured.Trim().ToLowerInvariant();

            if (configured is "single" or "portable")
                return configured;
        }

        try
        {
            var launcher = Path.Combine(home, "TNBot.exe");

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
        var configured = Environment.GetEnvironmentVariable(LauncherVariable);

        if (!string.IsNullOrWhiteSpace(configured))
            return Path.GetFullPath(configured.Trim());

        return Path.Combine(home, "TNBot.exe");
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
