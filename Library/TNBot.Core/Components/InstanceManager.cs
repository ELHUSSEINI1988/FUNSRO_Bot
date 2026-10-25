#nullable enable annotations

using System;
using System.IO;
using System.Text;

namespace TNBot.Core.Components;

/// <summary>
///     Resolves the directories of one bot instance and isolates them from the other instances.
/// </summary>
/// <remarks>
///     <para>
///         A normal installation keeps everything below <c>&lt;BasePath&gt;\User</c>. That is fine for
///         a single bot, but two bots that share the directory write the same files
///         (<c>Profiles.rs</c>, the environment log, the selected profile) and corrupt each other.
///     </para>
///     <para>
///         <c>--instance &lt;name&gt;</c> gives the process its own user directory at
///         <c>&lt;Home&gt;\Instances\&lt;name&gt;</c> and uses <c>&lt;name&gt;</c> as profile. The home
///         directory is the folder that contains the bootstrapper / <c>App</c> folder; it can be
///         overridden with <c>--home &lt;dir&gt;</c> or the <c>TNBOT_HOME</c> environment variable, which
///         the bootstrapper sets for the process it starts.
///     </para>
///     <para>
///         <c>--user-dir &lt;dir&gt;</c> points directly to a user directory (power users and tests).
///     </para>
/// </remarks>
public static class InstanceManager
{
    /// <summary>
    ///     Environment variable that carries the home directory of the installation.
    /// </summary>
    public const string HomeVariable = "TNBOT_HOME";

    /// <summary>
    ///     Name of the directory below <see cref="Home" /> that contains the instances.
    /// </summary>
    public const string InstancesDirectoryName = "Instances";

    /// <summary>
    ///     Name of the file that is locked while an instance is running.
    /// </summary>
    public const string LockFileName = ".instance.lock";

    private const int MaxInstanceNameLength = 64;

    private static FileStream _lockStream;

    /// <summary>
    ///     Gets the home directory of the installation, i.e. the folder that holds
    ///     <c>Instances</c> and, in a single instance installation, <c>User</c>.
    /// </summary>
    public static string Home { get; private set; } = Kernel.BasePath;

    /// <summary>
    ///     Gets the instance name passed with <c>--instance</c>, or <c>null</c> when the process runs
    ///     with the shared user directory.
    /// </summary>
    public static string InstanceName { get; private set; }

    /// <summary>
    ///     Gets the instance whose configuration is copied when a new instance directory is created.
    /// </summary>
    public static string CopyFrom { get; private set; }

    /// <summary>
    ///     Gets the effective user directory of this process.
    /// </summary>
    public static string UserPath => Kernel.UserPath;

    /// <summary>
    ///     Reads <c>--home</c>, <c>--instance</c>, <c>--user-dir</c> and <c>--copy-from</c> from the raw
    ///     command line and assigns <see cref="Kernel.UserPath" />.
    /// </summary>
    /// <remarks>
    ///     This runs before the command line parser because loading the profile already reads files
    ///     from the user directory.
    /// </remarks>
    /// <param name="args">The raw command line arguments.</param>
    public static void Resolve(string[] args)
    {
        args ??= Array.Empty<string>();

        var home = GetOption(args, "--home") ?? Environment.GetEnvironmentVariable(HomeVariable);
        Home = Path.GetFullPath(NormalizeDirectory(
            string.IsNullOrWhiteSpace(home) ? DeriveHome() : ExpandPath(home)));

        var instance = GetOption(args, "--instance") ?? GetOption(args, "-i");
        var userDirectory = GetOption(args, "--user-dir") ?? GetOption(args, "-u");
        CopyFrom = (GetOption(args, "--copy-from") ?? string.Empty).Trim();

        if (!string.IsNullOrWhiteSpace(instance))
        {
            instance = instance.Trim();
            ValidateInstanceName(instance);
            InstanceName = instance;
        }

        if (!string.IsNullOrWhiteSpace(userDirectory))
        {
            Kernel.UserPath = Path.GetFullPath(NormalizeDirectory(ExpandPath(userDirectory)));
        }
        else if (!string.IsNullOrEmpty(InstanceName))
        {
            Kernel.UserPath = Path.Combine(Home, InstancesDirectoryName, InstanceName);
        }
        else
        {
            Kernel.UserPath = Path.Combine(Home, "User");
        }
    }

    /// <summary>
    ///     Creates the user directory, locks it for this process and seeds a new instance.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    ///     Another running bot already uses the same user directory.
    /// </exception>
    public static void Prepare()
    {
        var existed = Directory.Exists(UserPath);

        Directory.CreateDirectory(UserPath);
        AcquireLock();

        if (string.IsNullOrEmpty(InstanceName))
            return;

        SeedInstance(!existed);
    }

    /// <summary>
    ///     Releases the lock file. The operating system does it on exit as well; this method exists
    ///     for hosts and tests that stop the instance in process.
    /// </summary>
    public static void Release()
    {
        try
        {
            _lockStream?.Dispose();
            _lockStream = null;
        }
        catch
        {
            /* the lock is released by the operating system anyway */
        }
    }

    /// <summary>
    ///     Returns the user directory of an instance below <paramref name="home" />.
    /// </summary>
    public static string GetInstanceDirectory(string home, string instanceName)
        => Path.Combine(home, InstancesDirectoryName, instanceName);

    /// <summary>
    ///     Derives the home directory from the application location.
    /// </summary>
    /// <remarks>
    ///     A bootstrapper extraction has the shape <c>&lt;Home&gt;\App\&lt;payload-id&gt;\TNBot.exe</c>,
    ///     so the home directory is the parent of the <c>App</c> folder. In a plain build
    ///     (<c>&lt;Home&gt;\TNBot.exe</c>) the application directory itself is the home directory.
    /// </remarks>
    private static string DeriveHome()
    {
        var basePath = NormalizeDirectory(Kernel.BasePath);
        var appDirectory = Path.GetDirectoryName(basePath);

        if (!string.IsNullOrEmpty(appDirectory) &&
            string.Equals(Path.GetFileName(appDirectory), "App", StringComparison.OrdinalIgnoreCase))
            return Path.GetDirectoryName(appDirectory) ?? basePath;

        return basePath;
    }

    /// <summary>
    ///     Opens the lock file of the user directory and keeps it open for the process lifetime.
    /// </summary>
    private static void AcquireLock()
    {
        var lockPath = Path.Combine(UserPath, LockFileName);

        try
        {
            _lockStream = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            throw new InvalidOperationException(
                "Thư mục cấu hình đang được một instance khác sử dụng:\n" + UserPath +
                "\n\nHãy dùng một tên --instance khác, hoặc đóng instance đang chạy trước.");
        }
        catch (UnauthorizedAccessException)
        {
            throw new InvalidOperationException(
                "Không ghi được thư mục cấu hình:\n" + UserPath +
                "\n\nHãy chọn thư mục khác bằng --user-dir.");
        }

        try
        {
            _lockStream.SetLength(0);
            var payload = Encoding.UTF8.GetBytes(
                (string.IsNullOrEmpty(InstanceName) ? "default" : InstanceName) +
                Environment.NewLine +
                "pid=" + Environment.ProcessId + Environment.NewLine +
                "started=" + DateTime.Now.ToString("s") + Environment.NewLine);
            _lockStream.Write(payload, 0, payload.Length);
            _lockStream.Flush();
        }
        catch
        {
            /* the lock itself is what matters, the note inside is informational */
        }
    }

    /// <summary>
    ///     Copies a template configuration into a fresh instance so that the first run does not start
    ///     with an empty profile.
    /// </summary>
    /// <param name="created">
    ///     <c>true</c> when the user directory of the instance did not exist before this run.
    /// </param>
    private static void SeedInstance(bool created)
    {
        var profileFile = Path.Combine(UserPath, InstanceName + ".rs");
        var profilesFile = Path.Combine(UserPath, "Profiles.rs");

        if (!File.Exists(profileFile))
        {
            string sourceDirectory;
            string sourceProfileName;

            if (TryFindSeedSource(out sourceDirectory, out sourceProfileName))
            {
                var sourceProfile = Path.Combine(sourceDirectory, sourceProfileName + ".rs");
                if (File.Exists(sourceProfile))
                    File.Copy(sourceProfile, profileFile, false);

                // The per-character configuration (autologin.data, <char>.rs, Configurations) lives in
                // the profile directory; copy it so a migrated or cloned instance keeps its settings.
                var sourceProfileDirectory = Path.Combine(sourceDirectory, sourceProfileName);
                var targetProfileDirectory = Path.Combine(UserPath, InstanceName);
                if (Directory.Exists(sourceProfileDirectory) && !Directory.Exists(targetProfileDirectory))
                    CopyDirectory(sourceProfileDirectory, targetProfileDirectory);
            }
        }

        if (!File.Exists(profilesFile))
        {
            var profiles = new Config(profilesFile);
            profiles.Set("TNBot.Profiles", InstanceName);
            profiles.Set("TNBot.SelectedProfile", InstanceName);
            profiles.Set("TNBot.ShowProfileDialog", false);
            profiles.Save();
        }

        if (created)
            WasCreated = true;
    }

    /// <summary>
    ///     Gets a value indicating whether this process created the user directory of its instance.
    /// </summary>
    public static bool WasCreated { get; private set; }

    /// <summary>
    ///     Locates the configuration that is copied into a new instance.
    /// </summary>
    /// <param name="directory">Directory that contains the source profile.</param>
    /// <param name="profileName">Name of the source profile.</param>
    /// <returns><c>true</c> when a source was found.</returns>
    private static bool TryFindSeedSource(out string directory, out string profileName)
    {
        directory = null;
        profileName = null;

        if (!string.IsNullOrEmpty(CopyFrom))
        {
            // Another instance of the same installation.
            var instanceSource = Path.Combine(Home, InstancesDirectoryName, CopyFrom);
            if (File.Exists(Path.Combine(instanceSource, CopyFrom + ".rs")))
            {
                directory = instanceSource;
                profileName = CopyFrom;
                return true;
            }

            // A profile of an installation that still keeps everything in User\.
            var legacySource = Path.Combine(Home, "User");
            if (File.Exists(Path.Combine(legacySource, CopyFrom + ".rs")))
            {
                directory = legacySource;
                profileName = CopyFrom;
                return true;
            }

            return false;
        }

        var legacyUserDirectory = Path.Combine(Home, "User");

        // A legacy single instance installation has a template next to the profiles.
        if (File.Exists(Path.Combine(legacyUserDirectory, "Default.rs")))
        {
            directory = legacyUserDirectory;
            profileName = "Default";
            return true;
        }

        // Otherwise reuse the profile that was selected before the upgrade.
        var legacyProfilesFile = Path.Combine(legacyUserDirectory, "Profiles.rs");
        if (File.Exists(legacyProfilesFile))
        {
            var selected = new Config(legacyProfilesFile).Get("TNBot.SelectedProfile", "Default");
            if (!string.IsNullOrWhiteSpace(selected) &&
                File.Exists(Path.Combine(legacyUserDirectory, selected + ".rs")))
            {
                directory = legacyUserDirectory;
                profileName = selected;
                return true;
            }
        }

        // Otherwise clone the first instance that already exists.
        var instancesRoot = Path.Combine(Home, InstancesDirectoryName);
        if (Directory.Exists(instancesRoot))
        {
            foreach (var candidate in Directory.GetDirectories(instancesRoot))
            {
                var name = Path.GetFileName(candidate);
                if (string.Equals(name, InstanceName, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (File.Exists(Path.Combine(candidate, name + ".rs")))
                {
                    directory = candidate;
                    profileName = name;
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    ///     Copies a directory tree (used for the per-character configuration of a seed profile).
    /// </summary>
    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);

        foreach (var file in Directory.GetFiles(source))
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), false);

        foreach (var directory in Directory.GetDirectories(source))
            CopyDirectory(directory, Path.Combine(destination, Path.GetFileName(directory)));
    }

    /// <summary>
    ///     Reads a <c>--name value</c> or <c>--name=value</c> option from the raw command line.
    /// </summary>
    private static string GetOption(string[] args, string name)
    {
        for (var index = 0; index < args.Length; index++)
        {
            var argument = args[index];

            if (string.Equals(argument, name, StringComparison.OrdinalIgnoreCase))
                return index + 1 < args.Length ? args[index + 1] : null;

            if (argument.Length > name.Length + 1 &&
                argument.StartsWith(name + "=", StringComparison.OrdinalIgnoreCase))
                return argument.Substring(name.Length + 1);
        }

        return null;
    }

    /// <summary>
    ///     Rejects instance names that cannot be used as file or directory names.
    /// </summary>
    private static void ValidateInstanceName(string name)
    {
        if (name.Length > MaxInstanceNameLength)
            throw new InvalidOperationException(
                $"Tên instance tối đa {MaxInstanceNameLength} ký tự: {name}");

        if (name is "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new InvalidOperationException($"Tên instance không hợp lệ: {name}");

        if (string.Equals(name, "Profiles", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Tên instance 'Profiles' được dành riêng cho tệp cấu hình.");
    }

    /// <summary>
    ///     Expands environment variables and trims quotes from a path given on the command line.
    /// </summary>
    private static string ExpandPath(string path)
    {
        var expanded = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
        return string.IsNullOrWhiteSpace(expanded) ? "User" : expanded;
    }

    /// <summary>
    ///     Removes trailing directory separators so <see cref="Path.GetFileName" /> works.
    /// </summary>
    private static string NormalizeDirectory(string path)
        => path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
}
